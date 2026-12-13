"""Exercise the Linux bridge guard with actual guests on a disposable GitHub runner."""
import contextlib
import io
import json
import os
from pathlib import Path
import runpy
import select
import socket
import subprocess
import sys
import tarfile
import tempfile
import time

HERE = Path(__file__).resolve().parent
net = runpy.run_path(str(HERE / "super_strict_netns.py"))
ip, command = net["ip"], net["command"]
VM_MAC = "52:54:00:12:34:56"


@contextlib.contextmanager
def container():
    # No registry or public network. Only the veth added by this test can carry traffic.
    archive = io.BytesIO()
    with tarfile.open(fileobj=archive, mode="w") as tar:
        tar.add(Path("/usr/bin/busybox").resolve(), arcname="busybox")
    image = subprocess.check_output(["docker", "import", "-"], input=archive.getvalue(),
                                    timeout=30).decode().strip()
    try:
        cid = subprocess.check_output(["docker", "run", "-d", "--network", "none", image,
                                       "/busybox", "sleep", "180"], text=True, timeout=30).strip()
        try:
            pid = command("docker", "inspect", "--format", "{{.State.Pid}}", cid).strip()
            assert int(pid) > 1
            net["attach"]("docker-guest", pid, "192.0.2.3/24", "br0")
            info = command(*net["inside"](pid, "ip", "-j", "link", "show", "eth0"))
            yield cid, pid, json.loads(info)[0]["address"]
        finally:
            command("docker", "rm", "-f", cid)
    finally:
        command("docker", "image", "rm", image)


def observe(guest, mac, protocol, args, allowed):
    # Check direction at both bridge ports. A missing reply alone would also
    # pass if only the return path were blocked or the guest never transmitted.
    with contextlib.ExitStack() as stack:
        sockets = {}
        for port in (guest, "uplink"):
            sock = stack.enter_context(socket.socket(socket.AF_PACKET, socket.SOCK_RAW, socket.htons(3)))
            sock.bind((port, 0))
            sockets[sock] = port
        process = stack.enter_context(subprocess.Popen(args))
        stack.callback(lambda: process.kill() if process.poll() is None else None)
        seen = set()
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            for sock in select.select(list(sockets), [], [], .1)[0]:
                packet = sock.recv(65535)
                if (len(packet) < 42 or packet[6:12].hex(":") != mac
                        or packet[12:14] != b"\x08\x00" or packet[23] != protocol):
                    continue
                if protocol == 17 and packet[34:38] != b"\x00D\x00C":  # DHCP discover
                    continue
                if protocol == 1 and packet[34] != 8:  # ICMP echo request
                    continue
                seen.add(sockets[sock])
                if guest in seen:
                    deadline = min(deadline, time.monotonic() + .6)
            if len(seen) == 2:
                break
        assert guest in seen, f"{guest} did not send a test packet"
        assert ("uplink" in seen) == allowed, (guest, allowed, seen)
        if guest == "docker-guest":
            assert process.wait(timeout=4) == (0 if allowed else 1)
        print(f"PASS {guest} transmitted, uplink received={allowed}", flush=True)


def exercise(tmp):
    guard = runpy.run_path(str(HERE.parent / "vpnrouter-super-strict"))["process"]
    guard.__globals__.update(OWNER=tmp / "owner", DIGEST=tmp / "digest")
    ip("link", "set", "lo", "up")
    ip("link", "add", "br0", "type", "bridge")
    ip("link", "set", "br0", "up")
    ip("tuntap", "add", "dev", "vm-tap", "mode", "tap")
    ip("link", "set", "vm-tap", "master", "br0")
    ip("link", "set", "vm-tap", "up")
    with net["peer"]() as wan, container() as (cid, pid, mac):
        net["attach"]("uplink", wan, "192.0.2.2/24", "br0")
        # Keep ICMP transmission independent of ARP timeout while the bridge is blocked.
        peer_info = command(*net["inside"](wan, "ip", "-j", "link", "show", "eth0"))
        command(*net["inside"](pid, "ip", "neigh", "replace", "192.0.2.2", "lladdr",
                               json.loads(peer_info)[0]["address"], "nud", "permanent", "dev", "eth0"))
        for operation in (None, "apply VPNRouter-TUN 0\ntcp 192.0.2.2 443 443", "release"):
            if operation:
                assert guard(operation, "1000") == ("released" if operation == "release" else "verified")
            allowed = operation in (None, "release")
            observe("docker-guest", mac, 1, ["docker", "exec", cid, "/busybox", "ping",
                                            "-c", "1", "-W", "1", "192.0.2.2"], allowed)
            # SeaBIOS boots iPXE from an emulated NIC. Its DHCP is permitted for
            # host link setup only, never as a guest bridge forwarding exemption.
            observe("vm-tap", VM_MAC, 17, [
                "qemu-system-x86_64", "-accel", "tcg", "-m", "128", "-display", "none",
                "-nodefaults", "-no-reboot", "-boot", "n",
                "-netdev", "tap,id=nic,ifname=vm-tap,script=no,downscript=no",
                "-device", f"e1000,netdev=nic,mac={VM_MAC}"], allowed)


if __name__ == "__main__":
    if not sys.flags.optimize and len(sys.argv) == 1 and os.environ.get("GITHUB_ACTIONS") == "true":
        fd = os.open("/proc/self/ns/net", os.O_RDONLY)
        subprocess.run(["unshare", "--net", sys.executable, "-I", __file__, str(fd)],
                       pass_fds=(fd,), check=True, timeout=150)
    elif (not sys.flags.optimize and len(sys.argv) == 2
          and os.environ.get("GITHUB_ACTIONS") == "true"
          and os.readlink(f"/proc/self/fd/{int(sys.argv[1])}").startswith("net:[")
          and not os.path.samefile(f"/proc/self/fd/{int(sys.argv[1])}", "/proc/self/ns/net")
          and socket.if_nameindex() == [(1, "lo")]):
        with tempfile.TemporaryDirectory() as folder:
            exercise(Path(folder))
    else:
        raise SystemExit("A fresh CI network namespace and assertions are required")
