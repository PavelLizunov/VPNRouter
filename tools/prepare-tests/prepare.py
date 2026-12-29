"""Populate NuGet on a reserved worker for one Git checkpoint.

Use the usual build, installer checks and test commands on the final SHA.
Neither assemblies nor project.assets.json from this run are inputs to them.
"""

import argparse
from contextlib import contextmanager
import os
from pathlib import Path
import re
import signal
import subprocess
import sys
import tempfile
import time

ROOT = Path(__file__).resolve().parents[2]
TESTS = "VPNRouter.Tests/VPNRouter.Tests.csproj"


cancelled = False


def interrupted(*_):
    global cancelled
    cancelled = True


def check_cancelled():
    if cancelled:
        raise SystemExit(130)


def git(*args):
    for key in ("GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_INDEX_FILE", "GIT_CONFIG",
                "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES"):
        if key in os.environ:
            raise SystemExit(f"Unset {key} before preparing a worker checkout")
    return subprocess.check_output(["git", *args], text=True, cwd=ROOT, timeout=30).strip()


@contextmanager
def exclusive():
    if not ROOT.samefile(git("rev-parse", "--show-toplevel")):
        raise SystemExit("Expected the worker repository root")
    path = ROOT / git("rev-parse", "--git-path", "prepare-tests.lock")
    with path.open("a+b") as lock:
        try:
            if os.name == "nt":
                import msvcrt
                lock.seek(0)
                msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as error:
            raise SystemExit("Another preparation owns this checkout") from error
        yield


def checkout_state():
    # Switching away and back can leave the same SHA and a clean tree.
    # Git appends to this worktree's HEAD reflog, even for detached checkouts.
    log = ROOT / git("rev-parse", "--git-path", "logs/HEAD")
    if log.is_file():
        return git("hash-object", "--", str(log))
    # With logging disabled Git still replaces the HEAD file on checkout.
    head = (ROOT / git("rev-parse", "--git-path", "HEAD")).stat()
    return head.st_ino, head.st_mtime_ns


def check(sha, initial=None):
    if (git("rev-parse", "HEAD") != sha
            or git("status", "--porcelain", "--untracked-files=normal")
            or (initial is not None and checkout_state() != initial)):
        raise SystemExit(f"Expected a clean worker checkout of {sha}")


def run_restore(command):
    # The job owns the SDK, never the controller. Closing our pipe cancels
    # the job even when this controller is disconnected or killed. Popen's
    # context manager closes stdin and waits before releasing the lock.
    check_cancelled()
    job = Path(__file__).with_name("restore_job.py")
    with subprocess.Popen([sys.executable, "-B", job, *command],
                          cwd=ROOT, stdin=subprocess.PIPE) as process:
        deadline = time.monotonic() + 900
        while True:
            check_cancelled()
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise subprocess.TimeoutExpired(command, 900)
            try:
                code = process.wait(timeout=min(remaining, 0.25))
            except subprocess.TimeoutExpired:
                continue
            break
    check_cancelled()
    if code:
        raise SystemExit(code)


def restore(project, scratch):
    run_restore(["dotnet", "restore", project, "--disable-build-servers",
                 "-p:Configuration=Release", f"-p:ArtifactsPath={scratch}"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sha", required=True, help="full Git commit ID")
    args = parser.parse_args()
    if not re.fullmatch("[0-9a-f]{40}", args.sha):
        parser.error("use the full commit ID")
    with exclusive(), tempfile.TemporaryDirectory(prefix="vpnrouter-restore-") as temp:
        initial = checkout_state()
        check(args.sha, initial)
        sdk = subprocess.check_output(["dotnet", "--version"], text=True, cwd=ROOT, timeout=30).strip()
        print(f"Restoring dependencies for {args.sha} with SDK {sdk}", flush=True)
        restore(TESTS, Path(temp) / "tests")
        check(args.sha, initial)
    check_cancelled()
    print("NuGet preparation finished. Final build and verification are still required.")


if __name__ == "__main__":
    # Record a signal even in the window between spawning a child and
    # obtaining its process handle. Cancellation is processed under the lock.
    for name in ("SIGTERM", "SIGINT", "SIGHUP", "SIGBREAK"):
        if hasattr(signal, name):
            signal.signal(getattr(signal, name), interrupted)
    main()
