"""POSIX feed operation run via SSH on the owner's existing static file host."""
import fcntl
import hashlib
import os
from pathlib import Path
import re
import shutil
import sys
import tempfile


def require_package(path, size, digest):
    if path.is_symlink() or not path.is_file() or path.stat().st_size != size:
        raise ValueError("Unexpected Business ZIP size or type.")
    with path.open("rb") as stream:
        checksum = hashlib.sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            checksum.update(block)
        if checksum.hexdigest() != digest:
            raise ValueError("Existing or transferred Business ZIP differs.")


def apply(root, operation, name, size, digest, previous, stream):
    if not re.fullmatch(r"VPNRouterBusiness-update-v[0-9]+\.[0-9]+\.[0-9]+-win-x64\.zip", name):
        raise ValueError("Expected a stable Windows Business ZIP.")
    manifest = root / "latest.json"
    package = root / name
    directory = os.open(root, os.O_RDONLY | os.O_DIRECTORY)
    try:
        fcntl.flock(directory, fcntl.LOCK_EX)
        if manifest.is_symlink() or not manifest.is_file() or manifest.stat().st_size > 16384:
            raise ValueError("Missing or invalid feed manifest.")
        if hashlib.sha256(manifest.read_bytes()).hexdigest() != previous:
            raise ValueError("Feed changed since preflight.")
        if package.exists() or package.is_symlink() or operation == "activate":
            require_package(package, size, digest)
        if operation == "preflight":
            if not os.access(root, os.W_OK) or (not package.exists() and shutil.disk_usage(root).free < size + 16384):
                raise ValueError("Feed directory cannot accept the release.")
            return "present" if package.exists() else "missing"
        if operation not in ("stage", "activate"):
            raise ValueError("Unknown operation.")
        with tempfile.NamedTemporaryFile(dir=root, delete=False) as output:
            pending = Path(output.name)
            try:
                if operation == "stage":
                    shutil.copyfileobj(stream, output)
                else:
                    data = stream.read(16385)
                    if not 0 < len(data) <= 16384:
                        raise ValueError("Invalid manifest size.")
                    output.write(data)
                output.flush()
                os.fsync(output.fileno())
                if operation == "stage":
                    require_package(pending, size, digest)
                    if not package.exists():
                        pending.chmod(0o644)
                        os.link(pending, package)
                else:
                    if hashlib.sha256(manifest.read_bytes()).hexdigest() != previous:
                        raise ValueError("Concurrent feed update.")
                    pending.chmod(0o644)
                    os.replace(pending, manifest)
                os.fsync(directory)
            finally:
                pending.unlink(missing_ok=True)
    finally:
        os.close(directory)


if __name__ == "__main__":
    folder, op, filename, length, sha256, before = sys.argv[1:]
    status = apply(Path(folder), op, filename, int(length), sha256, before, sys.stdin.buffer)
    print("feed-ok", op, sha256, status or "done")
