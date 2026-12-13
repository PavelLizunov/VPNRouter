"""CI-only test. Two network namespaces, no Internet or host DNS access."""
import contextlib
import http.client
import json
import os
from pathlib import Path
import runpy
import socket
import ssl
import subprocess
import sys
import tempfile
import time

ORIGIN = "203.0.113.7"
PHYSICAL = "198.51.100.1"
HOP = "198.51.100.42"
DOMAIN = "store.epicgames.com"

# The response stays incomplete until the test explicitly lets the origin finish.
SERVER = """
import http.server, pathlib, ssl, time
class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        body = self.client_address[0].encode()
        self.send_response(200)
        self.send_header("Content-Length", str(len(body) + 1))
        self.end_headers()
        self.wfile.write(body)
        if self.path == "/slow":
            for _ in range(200):
                if pathlib.Path("finish").exists(): break
                time.sleep(.05)
        self.wfile.write(b"!")
server = http.server.ThreadingHTTPServer(("203.0.113.7", 443), Handler)
ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
ctx.load_cert_chain("cert.pem", "key.pem")
server.socket = ctx.wrap_socket(server.socket, server_side=True)
print("ready", flush=True)
server.serve_forever()
"""


@contextlib.contextmanager
def running(*args, **kwargs):
    with subprocess.Popen(args, **kwargs) as proc:
        try:
            yield proc
        finally:
            if proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=3)
                except subprocess.TimeoutExpired:
                    proc.kill()


@contextlib.contextmanager
def request(name=DOMAIN, path="/"):
    ctx = ssl.create_default_context(cafile="cert.pem")
    with socket.create_connection((ORIGIN, 443), timeout=2) as sock:
        with ctx.wrap_socket(sock, server_hostname=name) as tls:
            tls.sendall(f"GET {path} HTTP/1.0\r\nHost: {name}\r\n\r\n".encode())
            with http.client.HTTPResponse(tls) as response:
                response.begin()
                assert response.status == 200
                yield response


def expect_ip(address):
    with request() as response:
        seen = response.read().decode()
        assert seen == address + "!", seen


def blocked(name=DOMAIN):
    try:
        with request(name):
            raise AssertionError("unexpected HTTPS response")
    except (OSError, http.client.RemoteDisconnected):
        pass


def exercise(core, config, folder):
    helpers = Path(__file__).resolve().parent
    net = runpy.run_path(str(helpers / "super_strict_netns.py"))
    guard = runpy.run_path(str(helpers.parent / "vpnrouter-super-strict"))["process"]
    guard.__globals__.update(OWNER=folder / "owner", DIGEST=folder / "digest")
    ip, inside, command = net["ip"], net["inside"], net["command"]
    os.chdir(folder)
    command("openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
            "-keyout", "key.pem", "-out", "cert.pem", "-subj", "/CN=nl.example.test",
            "-addext", f"subjectAltName=DNS:nl.example.test,DNS:{DOMAIN},DNS:tracker.example")
    tun, = [i for i in config["inbounds"] if i["type"] == "tun"]
    tun["dns_mode"] = "disabled"  # Match Linux Headless and never edit resolv.conf.
    config["log"] = {"level": "info"}
    proxy, = [o for o in config["outbounds"] if o["type"] == "vless"]
    assert (proxy["server"], proxy["server_port"]) == (HOP, 443)
    peer = {"inbounds": [{"type": "vless", "listen": HOP, "listen_port": 443,
                          "users": [{"uuid": proxy["uuid"]}],
                          "tls": {"enabled": True, "certificate_path": "cert.pem", "key_path": "key.pem"}}],
            "outbounds": [{"type": "direct"}]}
    Path("peer.json").write_text(json.dumps(peer))
    Path("client.json").write_text(json.dumps(config))
    os.environ["SSL_CERT_FILE"] = str(folder / "cert.pem")
    with net["peer"]() as wan, contextlib.ExitStack() as servers:
        ip("link", "set", "lo", "up")
        net["attach"]("physical", wan, HOP + "/24")
        ip("addr", "add", PHYSICAL + "/24", "dev", "physical")
        ip("route", "add", "default", "via", HOP)
        command(*inside(wan, "ip", "link", "set", "lo", "up"))
        command(*inside(wan, "ip", "addr", "add", ORIGIN + "/32", "dev", "lo"))
        origin = servers.enter_context(running(*inside(wan, sys.executable, "-I", "-c", SERVER),
                                               stdout=subprocess.PIPE, text=True))
        assert origin.stdout.readline().strip() == "ready"
        servers.enter_context(running(*inside(wan, core, "run", "-c", "peer.json")))
        expect_ip(PHYSICAL)
        assert guard("apply VPNRouter-TUN 0", "1000") == "verified"
        blocked()
        assert guard(f"apply {tun['interface_name']} 0\ntcp {HOP} 443 443", "1000") == "verified"
        for cycle in range(2):
            with running(core, "run", "-c", "client.json") as client:
                for _ in range(100):
                    assert client.poll() is None, "client startup failed"
                    if tun["interface_name"] in command("ip", "route", "get", ORIGIN):
                        break
                    time.sleep(.05)
                else:
                    raise AssertionError("TUN route unavailable")
                expect_ip(ORIGIN)
                blocked("tracker.example")
                if cycle == 0:
                    with request(path="/slow") as response:
                        assert response.read(len(ORIGIN)) == ORIGIN.encode()
                        client.kill()
                        client.wait(timeout=3)
                        Path("finish").touch()
                        try:
                            assert not response.read(1), "response continued across tunnel loss"
                        except OSError:
                            pass
                    blocked()
                    assert guard("verify", "1000") == "verified"
        assert guard("release", "1000") == "released"
        expect_ip(PHYSICAL)
        print("PASS generated strict policy, HTTPS source, block, interrupted response, reconnect, release")


if __name__ == "__main__":
    if not sys.flags.optimize and len(sys.argv) == 3:
        fd = os.open("/proc/self/ns/net", os.O_RDONLY)
        subprocess.run(["unshare", "--net", sys.executable, "-I", *sys.argv, str(fd)],
                       pass_fds=(fd,), check=True, timeout=45)
    elif (not sys.flags.optimize and len(sys.argv) == 4
          and os.readlink(f"/proc/self/fd/{int(sys.argv[3])}").startswith("net:[")
          and not os.path.samefile(f"/proc/self/fd/{int(sys.argv[3])}", "/proc/self/ns/net")
          and socket.if_nameindex() == [(1, "lo")]):
        with tempfile.TemporaryDirectory() as tmp:
            exercise(Path(sys.argv[1]).resolve(), json.loads(Path(sys.argv[2]).read_text()), Path(tmp))
    else:
        raise SystemExit("A fresh network namespace and assertions are required")
