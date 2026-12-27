"""Private macOS build transport and the release controller's expected manifest."""

from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import shlex
import shutil
import stat
import subprocess
from tempfile import TemporaryDirectory, mkdtemp
from time import monotonic
from zipfile import BadZipFile, ZipFile, ZIP_STORED

from stamp_release_version import validate_version

ROOT = Path(__file__).resolve().parents[2]
SSH = ("ssh", "-a", "-T", "-oBatchMode=yes", "-oStrictHostKeyChecking=yes", "-oConnectTimeout=8",
       "-oClearAllForwardings=yes", "-oServerAliveInterval=15", "-oServerAliveCountMax=4")
MAX_FILE = 256 * 1024 * 1024
WORKFLOW = "build-mac.yml"


def binaries(tag):
    return (f"VPNRouter-{tag}-mac.dmg", f"VPNRouter-{tag}-mac.zip")


def receipt(tag, sha, release_id, digests):
    """Bind the controller's four local hashes to a single immutable source and draft."""
    names = [name + suffix for name in binaries(tag) for suffix in ("", ".sha256")]
    files = {name: digests[name] for name in names}
    body = json.dumps([tag, sha, release_id, files], sort_keys=True).encode()
    return f"{release_id}:" + hashlib.sha256(body).hexdigest()


def inspect_bundle(directory, tag):
    with ZipFile(directory / binaries(tag)[1]) as archive:
        prefix = "VPNRouter.app/Contents/"
        for path in ("Info.plist", "MacOS/VPNRouter.App", "MacOS/vpnrouter-privileged", "MacOS/sing-box"):
            if archive.namelist().count(prefix + path) != 1:
                raise ValueError(f"Missing or duplicate macOS file: {path}")
            item = archive.getinfo(prefix + path)
            if not item.file_size or not stat.S_ISREG(item.external_attr >> 16):
                raise ValueError(f"Invalid macOS bundle entry: {path}")
        info = archive.getinfo(prefix + "Info.plist")
        if info.file_size > 65536:
            raise ValueError("Unexpected macOS property list size.")
        plist = plistlib.loads(archive.read(info))
        if (plist.get("CFBundleIdentifier") != "com.vpnrouter.app"
                or plist.get("CFBundleVersion") != tag[1:] or plist.get("CFBundleShortVersionString") != tag[1:]):
            raise ValueError("macOS bundle version or identifier mismatch.")


def receive(transfer, directory, tag):
    # Read only the four literal names. The transport never chooses a local path.
    expected = {name + suffix for name in binaries(tag) for suffix in ("", ".sha256")}
    with ZipFile(transfer) as archive:
        if sorted(archive.namelist()) != sorted(expected):
            raise ValueError("Unexpected Mac transfer inventory.")
        for item in archive.infolist():
            limit = 512 if item.filename.endswith(".sha256") else MAX_FILE
            if (not stat.S_ISREG(item.external_attr >> 16) or item.compress_type != ZIP_STORED
                    or not 0 < item.file_size <= limit):
                raise ValueError("Invalid Mac transfer entry.")
            with archive.open(item) as source, (directory / item.filename).open("xb") as output:
                shutil.copyfileobj(source, output, 1024 * 1024)


@contextmanager
def recovery_copy(directory, tag, sha, proof):
    """Keep the original packages and their checksums until a matching upload is confirmed."""
    state = Path(os.getenv("XDG_STATE_HOME") or Path.home() / ".local/state") / "vpnrouter-mac"
    state.mkdir(parents=True, mode=0o700, exist_ok=True)
    recovery = Path(mkdtemp(prefix=tag + "-", dir=state))
    try:
        saved = shutil.copytree(directory, recovery / "files")
        (recovery / "receipt.json").write_text(json.dumps(dict(tag=tag, sha=sha, receipt=proof)) + "\n")
    except BaseException:
        shutil.rmtree(recovery)
        raise
    try:
        yield saved
    except BaseException:
        print(f"Mac staging interrupted. Original packages and receipt retained in {recovery}", flush=True)
        raise
    else:
        shutil.rmtree(recovery)


def connection(command):
    # Neither hop accepts a user-provided host or command. No agent forwarding.
    return (*SSH, "t3-linux", shlex.join([*SSH, "mac-worker", shlex.join(command)]))


def reachable():
    try:
        probe = subprocess.run(connection(["/usr/bin/uname", "-sm"]), stdin=subprocess.DEVNULL,
                               capture_output=True, text=True, timeout=30)
    except subprocess.TimeoutExpired:
        return False
    if probe.returncode == 255 and re.search(
            r"^Connection timed out during banner exchange$|"
            r"^ssh: connect to host \S+ port \d+: (Connection (timed out|refused)|Operation timed out|"
            r"No route to host|Host is down|Network is unreachable)$", probe.stderr, re.M):
        return False
    if probe.returncode or probe.stdout.strip() != "Darwin arm64":
        raise ValueError("Mac SSH identity or platform check failed.")
    return True


def send_source(sha, target):
    # No working-tree files, history, remote credentials or local Git config.
    objects = subprocess.check_output(["git", "--no-replace-objects", "rev-list", "--objects",
                                       "--no-object-names", "--max-count=1", sha], cwd=ROOT, timeout=60)
    subprocess.run(["git", "--no-replace-objects", "pack-objects", "--stdout"], cwd=ROOT,
                   input=objects, stdout=target, check=True, timeout=90)
    target.seek(0)


@contextmanager
def build(tag, sha):
    """Yield a nonblocking poll function. Only a preflight can return False."""
    validate_version(tag.removeprefix("v"))
    if not tag.startswith("v") or not re.fullmatch("[a-f0-9]{40}", sha):
        raise ValueError("Invalid Mac build identity.")
    if not reachable():
        yield lambda: False
        return

    def read_source(path):
        return subprocess.check_output(["git", "--no-replace-objects", "show", f"{sha}:{path}"],
                                       cwd=ROOT, text=True, timeout=30)

    sdk = json.loads(read_source("global.json"))["sdk"]["version"]
    script = read_source(".github/scripts/mac_worker.py")
    with TemporaryDirectory(prefix="vpnrouter-mac-") as scratch:
        folder = Path(scratch)
        out = folder / "verified"
        out.mkdir()
        transfer = folder / "result.zip"
        with (folder / "source.pack").open("x+b") as source, transfer.open("xb") as result:
            send_source(sha, source)
            print(f"Mac mini: building {tag} at {sha}", flush=True)
            start = monotonic()
            length = str((folder / "source.pack").stat().st_size)
            command = connection(["/usr/bin/python3", "-I", "-c", script, tag, sha, sdk, length])
            with (subprocess.Popen(command, stdin=subprocess.PIPE, stdout=result) as worker,
                  ThreadPoolExecutor(max_workers=1) as sender):
                def transfer_source():
                    # Keep stdin open after the framed Git pack. Closing it
                    # tells the remote supervisor to cancel its process group.
                    try:
                        shutil.copyfileobj(source, worker.stdin, 1024 * 1024)
                        worker.stdin.flush()
                    except BrokenPipeError:
                        pass  # Inspect the worker's actual preflight or error status.
                    try:
                        return worker.wait(timeout=1300), monotonic() - start
                    except subprocess.TimeoutExpired:
                        worker.kill()
                        worker.wait()
                        raise

                completed = sender.submit(transfer_source)

                def poll():
                    if transfer.stat().st_size > 2 * MAX_FILE + 65536:
                        raise ValueError("Mac transfer exceeded its size budget.")
                    if not completed.done():
                        return None
                    status, elapsed = completed.result()
                    if status == 75 and transfer.stat().st_size == 12 and transfer.read_bytes() == b"UNAVAILABLE\n":
                        return False
                    if status:
                        raise ValueError(f"Mac build or transfer failed (exit {status}). Inspect before retrying.")
                    try:
                        receive(transfer, out, tag)
                        inspect_bundle(out, tag)
                    except (BadZipFile, plistlib.InvalidFileException) as error:
                        raise ValueError("Invalid Mac build archive.") from error
                    print(f"Mac mini: build and transfer took {elapsed:.1f}s", flush=True)
                    return out

                try:
                    yield poll
                finally:
                    if worker.poll() is None:
                        worker.kill()
                        worker.wait()
