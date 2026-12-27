"""Set the release version in an ephemeral checkout bound to a GitHub tag."""

import os
from pathlib import Path
import re
import subprocess
import sys

VERSION_PATTERN = re.compile(r"(0|[1-9][0-9]?)\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})(?:-r([1-9][0-9]?))?")
VERSION_FIELD = re.compile(rb'(?m)^( *public static readonly string Version = ")[^"\r\n]+(";\r?$)')
VERSION_SOURCE = Path("VPNRouter.Core/AppVersion.cs")


def validate_version(version):
    match = VERSION_PATTERN.fullmatch(version)
    if not match or match[4] == "99":
        raise ValueError("Expected X.Y.Z or X.Y.Z-rN with X in 0..99, Y and Z in 0..999, and N in 1..98.")
    major, minor, patch = map(int, match.groups()[:3])
    slot = int(match[4] or 99)
    if major * 100_000_000 + minor * 100_000 + patch * 100 + slot > 2_100_000_000:
        raise ValueError("Android versionCode exceeds Google's maximum of 2100000000.")


def stamp(version, ref, sha):
    validate_version(version)
    if ref != f"refs/tags/v{version}":
        raise ValueError("Release version must match the exact workflow tag.")

    head = subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip()
    subprocess.run(["git", "fetch", "--no-tags", "origin", ref], check=True)
    commit = subprocess.check_output(["git", "rev-parse", "FETCH_HEAD^{commit}"], text=True).strip()
    if head != sha or commit != sha:
        raise ValueError("Requested tag does not point to the exact workflow commit.")

    _write_version(version)


def stamp_checkout(version, sha):
    """The caller checks the remote tag before supplying the exact Git snapshot."""
    validate_version(version)
    if subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip() != sha:
        raise ValueError("Checkout does not match the exact workflow commit.")
    _write_version(version)


def _write_version(version):
    source = VERSION_SOURCE.read_bytes()
    stamped, count = VERSION_FIELD.subn(
        lambda match: match[1] + version.encode("ascii") + match[2], source
    )
    if count != 1:
        raise ValueError("Expected exactly one AppVersion.Version declaration.")
    VERSION_SOURCE.write_bytes(stamped)


if __name__ == "__main__":
    try:
        stamp(sys.argv[1], os.environ["GITHUB_REF"], os.environ["GITHUB_SHA"])
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        raise SystemExit(str(error)) from None
