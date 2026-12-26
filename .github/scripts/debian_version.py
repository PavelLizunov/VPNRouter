"""Map an application version to the Debian control field used by builds and APT."""

import sys

from stamp_release_version import validate_version


def debian_version(version):
    validate_version(version)
    base, _, revision = version.partition("-r")
    # Keep published revisions intact. The last four outrank a bare 2.54.0.
    if (*map(int, base.split(".")), int(revision or 99)) <= (2, 54, 0, 4):
        return version
    if base == "2.54.0":
        base += "+1"
    return f"{base}~r{revision}" if revision else base


if __name__ == "__main__":
    print(debian_version(sys.argv[1]))
