"""Run with python3. Only operate in a newly created, isolated Linux network namespace."""
import contextlib
import fcntl
import os
from pathlib import Path
import runpy
import select
import socket
import struct
import subprocess
import sys
import tempfile
import time


def command(*args):
    return subprocess.run(args, check=True, capture_output=True, text=True, timeout=5).stdout


def ip(*args):
    command("ip", *args)


@contextlib.contextmanager
def peer():
    with subprocess.Popen(["unshare", "--net", "sleep", "90"]) as child:
        try:
            for _ in range(200):
                if os.readlink(f"/proc/{child.pid}/ns/net") != os.readlink("/proc/self/ns/net"):
                    break
                time.sleep(0.01)
            else:
                raise RuntimeError("peer namespace unavailable")
            yield str(child.pid)
        finally:
            child.terminate()


def inside(pid, *args):
    return ("nsenter", "-t", pid, "-n", *args)


def attach(name, pid, address, bridge=None):
    ip("link", "add", name, "type", "veth", "peer", "name", "eth0", "netns", pid)
    if bridge:
        ip("link", "set", name, "master", bridge)
    ip("link", "set", name, "up")
    command(*inside(pid, "ip", "link", "set", "eth0", "up"))
    command(*inside(pid, "ip", "addr", "add", address, "dev", "eth0"))


def ping(pid, expected):
    args = ("ping", "-c1", "-W1", "192.0.2.2")
    result = subprocess.run(inside(pid, *args) if pid else args, capture_output=True, timeout=3)
    if result.returncode != (0 if expected else 1):
        raise AssertionError((pid, expected, result.stdout, result.stderr))


def udp(address, port, mark=0):
    with socket.socket(socket.AF_INET6 if ":" in address else socket.AF_INET, socket.SOCK_DGRAM) as sock:
        if mark:
            sock.setsockopt(socket.SOL_SOCKET, socket.SO_MARK, mark)
        sock.sendto(b"vpnrouter-probe", (address, port))


def probe(pid, address, port, expected, mark=0):
    receiver = """
import socket,sys
s=socket.socket(socket.AF_INET6 if ':' in sys.argv[1] else socket.AF_INET, socket.SOCK_DGRAM)
s.bind((sys.argv[1],int(sys.argv[2])))
s.settimeout(0.45)
print('ready',flush=True)
try: print(s.recv(100).decode())
except TimeoutError: print('blocked')
"""
    with subprocess.Popen(inside(pid, sys.executable, "-c", receiver, address, str(port)),
                          stdout=subprocess.PIPE, text=True) as listener:
        assert listener.stdout.readline().strip() == "ready"
        try:
            udp(address, port, mark)
        except PermissionError:
            if expected:
                raise
        received = listener.stdout.readline().strip()
        assert received == ("vpnrouter-probe" if expected else "blocked"), (address, port, received)


@contextlib.contextmanager
def tunnel():
    with open("/dev/net/tun", "r+b", buffering=0) as device:
        fcntl.ioctl(device, 0x400454ca, struct.pack("16sH", b"VPNRouter-TUN", 0x1001))
        ip("link", "set", "VPNRouter-TUN", "up")
        ip("addr", "add", "198.51.100.1/30", "dev", "VPNRouter-TUN")
        ip("route", "add", "192.0.2.2/32", "dev", "VPNRouter-TUN")
        yield device


def expect_tunnel_packet(tun, payload):
    deadline = time.monotonic() + 1
    while time.monotonic() < deadline and select.select([tun], [], [], 0.2)[0]:
        packet = tun.read(2048)
        if payload in packet:
            return
    raise AssertionError("Missing test packet on the TUN")


def interrupt_tcp(pid, activate):
    # Establish the connection before installing the block. A broad conntrack
    # established exemption would let the second segment reach the receiver.
    receiver = """
import socket
with socket.create_server(("192.0.2.2", 4443)) as server:
    server.settimeout(3)
    print("ready", flush=True)
    with server.accept()[0] as conn:
        conn.settimeout(2)
        assert conn.recv(5) == b"start"
        print("accepted", flush=True)
        try: print(conn.recv(32).decode())
        except TimeoutError: print("blocked")
"""
    with subprocess.Popen(inside(pid, sys.executable, "-c", receiver),
                          stdout=subprocess.PIPE, text=True) as listener:
        assert listener.stdout.readline().strip() == "ready"
        with socket.create_connection(("192.0.2.2", 4443), timeout=2) as client:
            client.sendall(b"start")
            assert listener.stdout.readline().strip() == "accepted"
            assert activate() == "verified"
            try:
                client.sendall(b"must-not-arrive")
            except PermissionError:
                pass
            assert listener.stdout.readline().strip() == "blocked"
    print("PASS pre-existing TCP flow blocked")


def exercise(tmp):
    guard = runpy.run_path(str(Path(__file__).resolve().parents[1] / "vpnrouter-super-strict"))
    process = guard["process"]
    process.__globals__.update(OWNER=Path(tmp) / "owner", DIGEST=Path(tmp) / "digest")
    with peer() as wan, peer() as guest, peer() as vm:
        ip("link", "set", "lo", "up")
        ip("link", "add", "br0", "type", "bridge")
        ip("link", "set", "br0", "up")
        ip("addr", "add", "192.0.2.1/24", "dev", "br0")
        ip("-6", "addr", "add", "2001:db8::1/64", "dev", "br0", "nodad")
        attach("physical", wan, "192.0.2.2/24", "br0")
        command(*inside(wan, "ip", "-6", "addr", "add", "2001:db8::2/64", "dev", "eth0", "nodad"))
        attach("vm", vm, "192.0.2.3/24", "br0")
        attach("guest", guest, "10.20.0.2/24")
        ip("addr", "add", "10.20.0.1/24", "dev", "guest")
        command(*inside(guest, "ip", "route", "add", "default", "via", "10.20.0.1"))
        Path("/proc/sys/net/ipv4/ip_forward").write_text("1\n")
        guard["nft"]("-f", "-", batch="""add table ip guest_nat
add chain ip guest_nat post { type nat hook postrouting priority 100; }
add rule ip guest_nat post oifname "br0" ip saddr 10.20.0.0/24 masquerade
""")
        for pid in (None, guest, vm):
            ping(pid, True)
        probe(wan, "192.0.2.2", 53, True)
        probe(wan, "2001:db8::2", 53, True)
        request = "apply VPNRouter-TUN 0\nudp 192.0.2.2 8443 8443"
        interrupt_tcp(wan, lambda: process(request, "1000"))
        for pid in (None, guest, vm):
            ping(pid, False)
        probe(wan, "192.0.2.2", 53, False)
        probe(wan, "2001:db8::2", 53, False)
        probe(wan, "192.0.2.2", 8443, False)
        probe(wan, "192.0.2.2", 8443, True, guard["MARK"])
        probe(wan, "192.0.2.2", 8444, False, guard["MARK"])
        print("PASS host, NAT guest, bridged VM link, IPv4/IPv6 DNS and endpoint scoping")
        for _ in range(2):
            with tunnel() as tun:
                udp("192.0.2.2", 53)
                expect_tunnel_packet(tun, b"vpnrouter-probe")
                command(*inside(guest, sys.executable, "-c",
                                "import socket; socket.socket(2,2).sendto(b'guest-tun', ('192.0.2.2', 443))"))
                expect_tunnel_packet(tun, b"guest-tun")
            probe(wan, "192.0.2.2", 53, False)
        print("PASS TUN capture, removal with physical fallback, recreation")
        assert process("boot", "0") == "verified"
        probe(wan, "192.0.2.2", 8443, False, guard["MARK"])
        guard["nft"]("delete", "table", "bridge", "vpnrouter_ss_br")
        try:
            process("verify", "1000")
        except subprocess.CalledProcessError:
            pass
        else:
            raise AssertionError("missing bridge was accepted")
        assert process(request, "1000") == "verified"
        assert process("release", "1000") == "released"
        for pid in (None, guest, vm):
            ping(pid, True)
        assert "guest_nat" in guard["nft"]("list", "tables")
        print("PASS boot, bridge loss detection, repair and release")


if __name__ == "__main__":
    if not sys.flags.optimize and len(sys.argv) == 1:
        args = ["unshare", "--net"]
        if os.geteuid() != 0:
            args += ["--user", "--map-root-user"]
        fd = os.open("/proc/self/ns/net", os.O_RDONLY)
        subprocess.run([*args, sys.executable, __file__, str(fd)], pass_fds=(fd,), check=True, timeout=60)
    elif (not sys.flags.optimize and len(sys.argv) == 2
          and os.readlink(f"/proc/self/fd/{int(sys.argv[1])}").startswith("net:[")
          and not os.path.samefile(f"/proc/self/fd/{int(sys.argv[1])}", "/proc/self/ns/net")
          and socket.if_nameindex() == [(1, "lo")]):
        with tempfile.TemporaryDirectory() as tmp:
            exercise(tmp)
    else:
        raise SystemExit("A fresh isolated network namespace and assertions are required")
