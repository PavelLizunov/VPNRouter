"""Run once on the private ARM Mac. Input is one Git snapshot, output is a ZIP."""

import fcntl
import os
from pathlib import Path
import platform
import re
import select
import shutil
import signal
import subprocess
import sys
import tempfile


ROOT = Path.home() / ".local/share/vpnrouter-mac"
SDK = ROOT / "dotnet"
CACHE = ROOT / "runtime"
FEED = ROOT / "feed"
MIB = 1024 * 1024
# Keep the user profile and removable disks out of the build. Only the
# private SDK, pinned runtime and pre-populated NuGet source are readable there.
PROFILE = """
(version 1)
(allow default)
(deny file-read* file-write* (subpath "/Users") (subpath "/Volumes"))
(allow file-read-metadata (subpath "/Users"))
(allow file-read* (subpath (param "SDK")) (subpath (param "FEED")) (subpath (param "CACHE")))
(deny file-write* (subpath "/opt/homebrew") (subpath "/usr/local"))
"""


def unavailable(reason):
    print("Mac preflight:", reason, file=sys.stderr)
    print("UNAVAILABLE", flush=True)
    raise SystemExit(75)


def preflight(required):
    def read(*args):
        return subprocess.check_output(args, text=True).strip()

    if platform.system() != "Darwin" or platform.machine() != "arm64" or os.getuid() == 0:
        raise SystemExit("Unexpected worker identity.")
    if not ROOT.is_dir():
        unavailable("private toolchain not configured")
    if ROOT.is_symlink() or ROOT.stat().st_uid != os.getuid() or ROOT.stat().st_mode & 0o077:
        raise SystemExit("Expected a private worker root.")
    cpus, load = os.cpu_count(), os.getloadavg()
    pressure = int(re.search(r"(\d+)%", read("memory_pressure", "-Q"))[1])
    swap = read("sysctl", "-n", "vm.swapusage")
    disk = shutil.disk_usage("/private/tmp").free // MIB
    processes = {Path(name).name for name in read("ps", "-A", "-o", "comm=").splitlines()}
    busy = sorted(processes & {"dotnet", "VBCSCompiler", "msbuild", "xcodebuild", "java",
                               "clang", "hdiutil", "Runner.Worker"})
    apple = read("xcrun", "--sdk", "macosx", "--show-sdk-version")
    versions = read(SDK / "dotnet", "--list-sdks") if (SDK / "dotnet").is_file() else ""
    installed = [line.split()[0] for line in versions.splitlines()]
    print(f"Mac preflight: {cpus} CPUs, load {load}, memory free {pressure}%, swap {swap}, "
          f"{disk} MiB free, jobs {busy}, macOS SDK {apple}, .NET {installed}", file=sys.stderr)
    if busy or load[0] >= cpus * 0.8 or pressure < 25 or disk < 6144:
        unavailable("worker busy or short of resources")
    if required not in installed or not Path("/usr/bin/sandbox-exec").is_file():
        unavailable("required SDK or sandbox absent")


def build(job, tag, sha, sdk, source):
    env = dict(PATH=f"{SDK}:/usr/bin:/bin:/usr/sbin:/sbin", HOME=str(job), CFFIXED_USER_HOME=str(job),
               VPNROUTER_MAC_CACHE=str(CACHE), TMPDIR=f"{job}/", DOTNET_ROOT=str(SDK), DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_GENERATE_ASPNET_CERTIFICATE="false", DOTNET_NOLOGO="1",
               GIT_CONFIG_NOSYSTEM="1", GIT_TERMINAL_PROMPT="0")
    if FEED.is_dir():
        env["RestoreAdditionalProjectSources"] = str(FEED)
    command = ["/usr/bin/sandbox-exec", "-D", f"SDK={SDK}", "-D", f"FEED={FEED}",
               "-D", f"CACHE={CACHE}", "-p", PROFILE,
               "/bin/bash", "-euo", "pipefail", "-c", r"""
        tag=$1 sha=$2 sdk=$3
        umask 022
        mkdir src out
        cd src
        git init -q
        git index-pack --stdin >&2
        exec </dev/null
        {
            echo "$sha" > .git/shallow
            git checkout -q --detach "$sha"
            test "$(git rev-parse HEAD)" = "$sha"
            test "$(dotnet --version)" = "$sdk"
            python3 -B -c 'import sys; sys.path.insert(0, ".github/scripts")
from stamp_release_version import stamp_checkout
stamp_checkout(sys.argv[1], sys.argv[2])' "${tag#v}" "$sha"
            bash packaging/macos/tests/run-tests.sh
            bash build-mac.sh "${tag#v}" "$HOME/out"
            cd "$HOME/out"
            for f in "VPNRouter-$tag-mac.dmg" "VPNRouter-$tag-mac.zip"; do
                test -s "$f" && test ! -L "$f" || exit 1
                shasum -a 256 "$f" > "$f.sha256"
            done
        } >&2
        exec /usr/bin/zip -0 -q - "VPNRouter-$tag-mac."{dmg,zip}{,.sha256}
    """, "mac-build", tag, sha, sdk]
    child = subprocess.Popen(command, env=env, cwd=job, stdin=source, start_new_session=True)
    try:
        while child.poll() is None:
            if select.select([sys.stdin], [], [], 1)[0]:
                raise SystemExit("The controller disconnected or sent unexpected data.")
        if child.returncode != 0:
            raise SystemExit("Mac build failed.")
    finally:
        if child.poll() is None:
            os.killpg(child.pid, signal.SIGKILL)
            child.wait()


def main(tag, sha, sdk, size):
    os.umask(0o077)
    signal.alarm(1200)
    preflight(sdk)
    with (ROOT / "build.lock").open("a") as lock:
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            unavailable("another build holds the lock")
        with tempfile.TemporaryDirectory(prefix="vpnrouter-", dir="/private/tmp") as scratch:
            job = Path(scratch)
            (job / "Library").mkdir()  # Avoid macOS creating it with a deny-delete ACL.
            remaining = int(size)
            if not 0 < remaining <= 128 * MIB:
                raise SystemExit("Unexpected Git snapshot size.")
            with tempfile.TemporaryFile(dir=job) as source:
                while remaining:
                    block = os.read(sys.stdin.fileno(), min(MIB, remaining))
                    if not block:
                        raise SystemExit("Incomplete Git snapshot.")
                    source.write(block)
                    remaining -= len(block)
                source.seek(0)
                build(job, tag, sha, sdk, source)


if __name__ == "__main__":
    signal.signal(signal.SIGALRM, lambda *_: sys.exit("Mac build timed out."))
    signal.signal(signal.SIGHUP, lambda *_: sys.exit(1))
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(1))
    main(*sys.argv[1:])
