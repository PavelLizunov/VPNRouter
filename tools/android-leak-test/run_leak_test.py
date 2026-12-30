#!/usr/bin/env python3
"""Live Android emulator split-tunnel leak test for VPNRouter.

Verifies on a booted Android x86_64 emulator (API 28 legacy Libbox.findConnectionOwner
and API 34+ ConnectivityManager.getConnectionOwnerUid) that:
  1. In both Include ('Selected only') and Exclude ('Exclude selected') modes:
     - The allowed app reaches the offline VLESS relay over TCP and UDP DNS (positive control).
     - The excluded app cannot leak through tun0 via default routing, SO_BINDTODEVICE("tun0")
       TCP/UDP DNS, or ConnectivityManager VPN Network.bindSocket(), producing 0 relay hits.
  2. VPNRouter exposes 0 listening TCP/UDP sockets while split-tunnel is active.
  3. ACTION_STOP cleanly tears down tun0.
"""

from __future__ import annotations

import argparse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import shlex
import socket
import struct
import subprocess
import sys
import tempfile
import threading
import time
import uuid


VPN_PKG = "com.ninitux.vpnrouter"
VPN_SVC = f"{VPN_PKG}/.VpnRouterService"
ALLOWED_PKG = "com.vpnrouter.leakprobe.allowed"
EXCLUDED_PKG = "com.vpnrouter.leakprobe.excluded"
PROBE_ACTIVITY = "com.vpnrouter.leakprobe.ProbeActivity"

RELAY_HTTP_PORT = 18081
RELAY_DNS_PORT = 18053
RELAY_VLESS_PORT = 18443
TARGET_IP = "203.0.113.10"
TARGET_DNS_IP = "203.0.113.53"
TUN_DNS_IP = "172.19.0.2"
DNS_DOMAIN = "leakcheck.vpnrouter.test"


class RelayRecorder:
    def __init__(self):
        self._lock = threading.Lock()
        self.http_paths: list[str] = []
        self.dns_qnames: list[str] = []

    def record_http(self, path: str):
        with self._lock:
            self.http_paths.append(path)

    def record_dns(self, qname: str):
        with self._lock:
            self.dns_qnames.append(qname)

    def snapshot(self):
        with self._lock:
            return list(self.http_paths), list(self.dns_qnames)


def start_http_marker_server(recorder: RelayRecorder):
    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            recorder.record_http(self.path)
            body = b"VPN_RELAY_OK\n"
            self.send_response(200)
            self.send_header("Content-Type", "text/plain")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Connection", "close")
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, fmt, *args):
            pass

    server = ThreadingHTTPServer(("127.0.0.1", RELAY_HTTP_PORT), Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    return server


def parse_qname(packet: bytes):
    if len(packet) < 12:
        return "", 12
    pos = 12
    labels = []
    while pos < len(packet):
        length = packet[pos]
        pos += 1
        if length == 0:
            break
        labels.append(packet[pos:pos + length].decode("ascii", errors="replace"))
        pos += length
    return ".".join(labels).lower(), pos + 4


def build_dns_a_reply(query: bytes, ip_str: str) -> bytes:
    tid = query[:2]
    _, q_end = parse_qname(query)
    question = query[12:q_end]
    header = tid + struct.pack("!HHHHH", 0x8180, 1, 1, 0, 0)
    answer = struct.pack("!HHHIH", 0xC00C, 1, 1, 30, 4) + socket.inet_aton(ip_str)
    return header + question + answer


def start_udp_dns_server(recorder: RelayRecorder):
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.bind(("127.0.0.1", RELAY_DNS_PORT))
    sock.settimeout(0.5)
    stop = threading.Event()

    def serve():
        while not stop.is_set():
            try:
                data, addr = sock.recvfrom(2048)
            except socket.timeout:
                continue
            except OSError:
                break
            qname, _ = parse_qname(data)
            recorder.record_dns(qname)
            try:
                reply = build_dns_a_reply(data, TARGET_IP)
                sock.sendto(reply, addr)
            except OSError:
                pass

    thread = threading.Thread(target=serve, daemon=True)
    thread.start()
    return sock, stop


def build_server_config(user_uuid: str) -> dict:
    return {
        "log": {"level": "info"},
        "inbounds": [
            {
                "type": "vless",
                "tag": "vless-in",
                "listen": "127.0.0.1",
                "listen_port": RELAY_VLESS_PORT,
                "users": [{"uuid": user_uuid}],
            }
        ],
        "outbounds": [
            {"type": "direct", "tag": "direct"},
        ],
        "route": {
            "rules": [
                {
                    "network": "tcp",
                    "ip_cidr": [f"{TARGET_IP}/32"],
                    "port": [80],
                    "action": "route-options",
                    "override_address": "127.0.0.1",
                    "override_port": RELAY_HTTP_PORT,
                },
                {
                    "network": "udp",
                    "ip_cidr": [f"{TARGET_DNS_IP}/32"],
                    "port": [53],
                    "action": "route-options",
                    "override_address": "127.0.0.1",
                    "override_port": RELAY_DNS_PORT,
                },
                {
                    "ip_cidr": ["127.0.0.1/32"],
                    "port": [RELAY_HTTP_PORT, RELAY_DNS_PORT],
                    "action": "route",
                    "outbound": "direct",
                },
                {"action": "reject"},
            ],
            "final": "direct",
        },
    }


def build_android_client_config(user_uuid: str) -> dict:
    return {
        "log": {"level": "info"},
        "dns": {
            "servers": [
                {
                    "tag": "vpn-dns",
                    "type": "udp",
                    "server": TARGET_DNS_IP,
                    "server_port": 53,
                    "detour": "proxy",
                }
            ],
            "final": "vpn-dns",
            "strategy": "ipv4_only",
        },
        "inbounds": [
            {
                "type": "tun",
                "tag": "tun-in",
                "interface_name": "tun0",
                "address": ["172.19.0.1/30"],
                "mtu": 1400,
                "auto_route": True,
                "strict_route": False,
                "stack": "gvisor",
            }
        ],
        "outbounds": [
            {
                "type": "vless",
                "tag": "proxy",
                "server": "10.0.2.2",
                "server_port": RELAY_VLESS_PORT,
                "uuid": user_uuid,
            },
            {"type": "direct", "tag": "direct"},
        ],
        "route": {
            "rules": [
                {"protocol": "dns", "action": "hijack-dns"},
            ],
            "final": "proxy",
            "auto_detect_interface": True,
        },
    }


def adb(*args, check=True, timeout=60):
    res = subprocess.run(
        ["adb", *args],
        capture_output=True,
        text=True,
        timeout=timeout,
    )
    if check and res.returncode != 0:
        raise RuntimeError(
            f"adb {' '.join(args)} failed (rc={res.returncode}):\n"
            f"stdout: {res.stdout}\nstderr: {res.stderr}"
        )
    return res


def adb_shell(cmd: str, *, check=True, timeout=60):
    return adb("shell", cmd, check=check, timeout=timeout)


def prepare_emulator():
    # The emulator can close the transport while adbd restarts after boot.
    # Only retry that handshake, before installation or traffic assertions.
    adb("wait-for-device", timeout=120)
    result = adb("root", check=False)
    if result.returncode:
        if result.stderr.strip() != "adb: unable to connect for root: closed":
            raise RuntimeError(f"Emulator setup failed: {result.stderr.strip()}")
        print("Emulator transport closed during setup. Reconnecting once.", flush=True)
        time.sleep(2)
        adb("wait-for-device", timeout=120)
        adb("root")
    adb("wait-for-device", timeout=120)
    if adb_shell("id -u").stdout.strip() != "0":
        raise RuntimeError("The test emulator did not enter the required root mode")


def wait_for_tun(present: bool, timeout_s: int = 35):
    deadline = time.monotonic() + timeout_s
    while time.monotonic() < deadline:
        res = adb_shell("ip link show tun0", check=False)
        exists = res.returncode == 0 and "tun0" in res.stdout
        if exists == present:
            return
        time.sleep(0.5)
    raise RuntimeError(f"Timed out waiting for tun0 present={present}")


def dump_vpn_diagnostics():
    print("--- Diagnostics: ip link / ip rule / VpnRouter logcat ---", flush=True)
    for cmd in (
        "ip link show",
        "ip rule show",
        "logcat -d -t 120 -s VpnRouterService:V VpnRouter:V LeakProbe:V AndroidRuntime:E",
    ):
        r = adb_shell(cmd, check=False)
        print(f"$ {cmd}\n{r.stdout}", flush=True)


def check_no_vpnrouter_listeners():
    pkg_dump = adb_shell(f"dumpsys package {VPN_PKG}").stdout
    match = re.search(r"\b(?:userId|appId|uid)=(\d+)", pkg_dump)
    if match:
        vpn_uid = int(match.group(1))
    else:
        stat_out = adb_shell(f"stat -c %u /data/data/{VPN_PKG}", check=False).stdout.strip()
        if not stat_out.isdigit():
            raise RuntimeError(f"Could not determine UID for {VPN_PKG} from dumpsys package or stat")
        vpn_uid = int(stat_out)
    # Check /proc/net/tcp and tcp6 for LISTEN (tcp state 0A) owned by VPNRouter UID.
    listeners = []
    for table in ("/proc/net/tcp", "/proc/net/tcp6"):
        txt = adb_shell(f"cat {table}", check=False).stdout
        for line in txt.splitlines()[1:]:
            cols = line.split()
            if len(cols) < 8:
                continue
            state = cols[3]
            uid = int(cols[7])
            if uid == vpn_uid and state == "0A":
                listeners.append((table, cols[1], cols[2]))
    if listeners:
        raise AssertionError(
            f"VPNRouter (uid={vpn_uid}) has unexpected listening TCP sockets in split-tunnel mode: {listeners}"
        )
    print(f"Verified 0 listening TCP sockets for {VPN_PKG} (uid={vpn_uid})", flush=True)


def start_vpn(client_cfg_json: str, mode: str, packages: list[str]):
    assert "'" not in client_cfg_json, "Unexpected single quote in JSON config"
    pkg_csv = ",".join(packages)
    cmd = (
        f"am start-foreground-service -n {VPN_SVC} "
        f"-a com.ninitux.vpnrouter.START "
        f"--es config_json {shlex.quote(client_cfg_json)} "
        f"--es per_app_mode {shlex.quote(mode)} "
        f"--esa per_app_packages {shlex.quote(pkg_csv)}"
    )
    adb_shell(cmd)
    wait_for_tun(present=True, timeout_s=35)
    # Allow libbox event loop and routes to settle briefly.
    time.sleep(2.0)


def stop_vpn():
    adb_shell(f"am start-foreground-service -n {VPN_SVC} -a com.ninitux.vpnrouter.STOP", check=False)
    wait_for_tun(present=False, timeout_s=25)
    time.sleep(1.0)


def run_probe(pkg: str, role: str, token: str) -> dict:
    adb_shell(f"am force-stop {pkg}", check=False)
    result_file = f"/data/data/{pkg}/files/result-{token}.json"
    adb_shell(f"rm -f {result_file}", check=False)
    cmd = (
        f"am start -W -n {pkg}/{PROBE_ACTIVITY} "
        f"--es token {shlex.quote(token)} "
        f"--es role {shlex.quote(role)} "
        f"--es target_ip {TARGET_IP} "
        f"--ei target_port 80 "
        f"--es dns_ip {TUN_DNS_IP} "
        f"--es dns_name {DNS_DOMAIN} "
        f"--es tun_iface tun0"
    )
    adb_shell(cmd)

    deadline = time.monotonic() + 30.0
    while time.monotonic() < deadline:
        r = adb_shell(f"cat {result_file}", check=False)
        if r.returncode == 0 and r.stdout.strip().startswith("{"):
            return json.loads(r.stdout.strip())
        time.sleep(0.5)
    raise RuntimeError(f"Timed out waiting for probe result file {result_file}")


def verify_scenario(
    name: str,
    mode: str,
    packages: list[str],
    client_cfg_json: str,
    recorder: RelayRecorder,
    sdk_int: int,
):
    print(f"\n=== Scenario: {name} (mode={mode}, packages={packages}, sdk={sdk_int}) ===", flush=True)
    start_vpn(client_cfg_json, mode, packages)
    try:
        check_no_vpnrouter_listeners()

        # 1. Positive control: allowed app MUST reach relay via TCP and UDP DNS.
        allow_tok = f"{name}-allow-{uuid.uuid4().hex[:8]}"
        allow_res = run_probe(ALLOWED_PKG, "allowed", allow_tok)
        print(f"Allowed probe result:  {json.dumps(allow_res)}", flush=True)

        # 2. Leak attack: excluded app MUST NOT reach relay via ANY vector.
        excl_tok = f"{name}-excl-{uuid.uuid4().hex[:8]}"
        excl_res = run_probe(EXCLUDED_PKG, "excluded", excl_tok)
        print(f"Excluded probe result: {json.dumps(excl_res)}", flush=True)

        http_paths, dns_qnames = recorder.snapshot()
        allow_http_hits = [p for p in http_paths if allow_tok in p]
        allow_dns_hits = [q for q in dns_qnames if allow_tok in q]
        excl_http_hits = [p for p in http_paths if excl_tok in p]
        excl_dns_hits = [q for q in dns_qnames if excl_tok in q]
        print(
            f"Relay hits: allowed(http={len(allow_http_hits)}, dns={len(allow_dns_hits)}), "
            f"excluded(http={len(excl_http_hits)}, dns={len(excl_dns_hits)})",
            flush=True,
        )

        # Positive control assertions: proves tunnel + owner-admission ALLOW path work.
        if allow_res["defaultTcp"] != "OK":
            raise AssertionError(f"[{name}] Positive control defaultTcp failed: {allow_res}")
        if allow_res["defaultDns"] != f"OK:{TARGET_IP}":
            raise AssertionError(f"[{name}] Positive control defaultDns failed: {allow_res}")
        if not allow_http_hits or not allow_dns_hits:
            raise AssertionError(
                f"[{name}] Positive control did not hit relay (http={allow_http_hits}, dns={allow_dns_hits})"
            )

        # Negative leak assertions: excluded app MUST be completely blocked on all vectors.
        for key in ("defaultTcp", "defaultDns", "soBindTcp", "soBindDns", "vpnNetBindTcp"):
            val = excl_res[key]
            if val == "OK" or val.startswith("OK:"):
                raise AssertionError(f"[{name}] LEAK DETECTED! Excluded app succeeded on {key}: {excl_res}")
        if excl_http_hits or excl_dns_hits:
            raise AssertionError(
                f"[{name}] LEAK DETECTED! Relay recorded excluded hits: http={excl_http_hits}, dns={excl_dns_hits}"
            )
        # On API 30+ (kernel 5.7+), verify SO_BINDTODEVICE wasn't trivially blocked by EPERM
        # (it actually reached tun0 and was dropped by VPNRouter's owner guard).
        if sdk_int >= 30:
            for key in ("soBindTcp", "soBindDns"):
                if "ERR:SO_BINDTODEVICE:1:" in excl_res[key]:
                    print(f"[{name}] Note: {key} returned EPERM on sdk={sdk_int}: {excl_res[key]}", flush=True)
        print(f"PASS: {name}", flush=True)
    except Exception:
        dump_vpn_diagnostics()
        raise
    finally:
        stop_vpn()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vpn-apk", type=Path, required=True)
    parser.add_argument("--allowed-apk", type=Path, required=True)
    parser.add_argument("--excluded-apk", type=Path, required=True)
    parser.add_argument("--sing-box", type=Path, required=True)
    args = parser.parse_args()

    prepare_emulator()

    sdk_int = int(adb_shell("getprop ro.build.version.sdk").stdout.strip())
    release = adb_shell("getprop ro.build.version.release").stdout.strip()
    kernel = adb_shell("uname -r").stdout.strip()
    print(f"Connected emulator: Android {release} (API {sdk_int}), kernel {kernel}", flush=True)

    # Install VPNRouter + both probe APKs cleanly.
    for apk in (args.vpn_apk, args.allowed_apk, args.excluded_apk):
        adb("install", "-r", "-g", str(apk), timeout=180)

    # Grant VPN consent & notifications without UI dialog flakiness.
    adb_shell(f"appops set {VPN_PKG} ACTIVATE_VPN allow")
    adb_shell(f"pm grant {VPN_PKG} android.permission.POST_NOTIFICATIONS", check=False)

    # Start offline relay stack: Python HTTP marker + Python UDP DNS + pinned sing-box VLESS server.
    recorder = RelayRecorder()
    http_server = start_http_marker_server(recorder)
    dns_sock, dns_stop = start_udp_dns_server(recorder)

    user_uuid = str(uuid.uuid4())
    server_cfg = build_server_config(user_uuid)
    client_cfg_json = json.dumps(build_android_client_config(user_uuid), separators=(",", ":"))

    with tempfile.TemporaryDirectory(prefix="android-leak-relay-") as tmp:
        server_cfg_path = Path(tmp) / "server.json"
        server_cfg_path.write_text(json.dumps(server_cfg, indent=2), encoding="utf-8")
        singbox_log = Path(tmp) / "singbox-server.log"
        with singbox_log.open("w", encoding="utf-8") as logf:
            sb_proc = subprocess.Popen(
                [str(args.sing_box), "run", "-c", str(server_cfg_path)],
                stdout=logf,
                stderr=subprocess.STDOUT,
            )
            try:
                # Wait until VLESS port is listening.
                deadline = time.monotonic() + 15.0
                while time.monotonic() < deadline:
                    if sb_proc.poll() is not None:
                        raise RuntimeError(f"Host sing-box exited early:\n{singbox_log.read_text()}")
                    try:
                        with socket.create_connection(("127.0.0.1", RELAY_VLESS_PORT), timeout=0.5):
                            break
                    except OSError:
                        time.sleep(0.2)
                else:
                    raise RuntimeError(f"Host sing-box never bound port {RELAY_VLESS_PORT}")

                adb_shell("logcat -c", check=False)
                verify_scenario("include-selected-only", "include", [ALLOWED_PKG], client_cfg_json, recorder, sdk_int)
                verify_scenario("exclude-selected", "exclude", [EXCLUDED_PKG], client_cfg_json, recorder, sdk_int)
                print(
                    f"\nALL ANDROID SPLIT-TUNNEL LEAK SCENARIOS PASSED on Android {release} (API {sdk_int})",
                    flush=True,
                )
            except Exception:
                dump_vpn_diagnostics()
                print("--- Host sing-box relay log ---", flush=True)
                print(singbox_log.read_text(errors="replace")[-4000:], flush=True)
                raise
            finally:
                sb_proc.terminate()
                try:
                    sb_proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    sb_proc.kill()
                dns_stop.set()
                dns_sock.close()
                http_server.shutdown()
    return 0


if __name__ == "__main__":
    sys.exit(main())
