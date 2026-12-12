"""Verify the FileProvider paths resource packaged in a channel's APK."""

from collections import Counter
import os
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET
from zipfile import BadZipFile, ZipFile


_PACKAGE = "com.ninitux.vpnrouter"
_PACKAGE_HEADER = re.compile(r"Package name=(\S+)")
_RESOURCE_HEADER = re.compile(r"resource (0x[0-9a-fA-F]{8})\s+(\S+)")
_DEFAULT_FILE = re.compile(r"\(\)\s+\(file\)\s+([a-zA-Z0-9_.+/-]+)(?:\s+type=[A-Z_]+)?")
_NUMERIC_REFERENCE = re.compile(r"(?:@(?:ref/)?)?(0[xX][0-9a-fA-F]{1,8}|[0-9]{1,10})")
_DIAGNOSTICS_ROOTS = Counter({
    ("external-files-path", "diagnostics", "diagnostics/"): 1,
    ("cache-path", "diagnostics_cache", "diagnostics/"): 1,
})


def _run_sdk(tool: Path, *args: str) -> str:
    try:
        result = subprocess.run(
            [str(tool), *args], check=True, capture_output=True, encoding="utf-8",
        )
    except subprocess.CalledProcessError as error:
        raise ValueError(f"{tool.name} exited with status {error.returncode}: {error.stderr.strip()}") from error
    except (OSError, UnicodeError) as error:
        raise ValueError(f"could not read {tool.name} output: {error}") from error
    return result.stdout


def _packaged_file(dump: str, name: str) -> tuple[int, str]:
    ids = Counter()
    matches = []
    package = None
    values = None
    for raw_line in dump.splitlines():
        line = raw_line.strip()
        if line.startswith("Package "):
            header = _PACKAGE_HEADER.match(line)
            package = header[1] if header else None
            values = None
        elif line.startswith("type "):
            values = None
        elif line.startswith("resource "):
            header = _RESOURCE_HEADER.match(line)
            if not header:
                raise ValueError(f"unsupported aapt2 resource declaration {line!r}")
            resource_id = int(header[1], 16)
            ids[resource_id] += 1
            values = None
            if package == _PACKAGE and header[2] in (name, f"{_PACKAGE}:{name}"):
                values = []
                matches.append((resource_id, values))
        elif values is not None and line:
            values.append(line)

    if len(matches) != 1:
        raise ValueError(f"expected exactly one APK resource {_PACKAGE}:{name}, found {len(matches)}")
    resource_id, values = matches[0]
    if ids[resource_id] != 1:
        raise ValueError(f"ambiguous APK resource ID {resource_id:#x} for {name}")
    file_value = _DEFAULT_FILE.fullmatch(values[0]) if len(values) == 1 else None
    if not file_value:
        raise ValueError(f"{name} must have exactly one configuration, a default packaged file")
    entry = file_value[1]
    if any(part in ("", ".", "..") for part in entry.split("/")):
        raise ValueError(f"{name} has an invalid packaged file path {entry!r}")
    return resource_id, entry


def _verify_reference(reference: str, name: str, resource_id: int, source: str) -> None:
    if reference in (f"@{name}", f"@{_PACKAGE}:{name}"):
        return
    if isinstance(reference, str) and (numeric := _NUMERIC_REFERENCE.fullmatch(reference)):
        value = numeric[1]
        if int(value, 16 if value.lower().startswith("0x") else 10) == resource_id:
            return
    raise ValueError(f"{source} FileProvider reference {reference!r} must select @{name} ({resource_id:#x})")


def _verify_xml(xml: str, *, play: bool) -> None:
    try:
        root = ET.fromstring(xml)
    except ET.ParseError as error:
        raise ValueError(f"could not decode FileProvider paths XML: {error}") from error
    if root.tag != "paths" or root.attrib or (root.text or "").strip():
        raise ValueError("FileProvider paths XML must have a plain <paths> root")

    expected = _DIAGNOSTICS_ROOTS.copy()
    if not play:
        expected["cache-path", "update_cache", "updates/"] = 1
    actual = Counter()
    for child in root:
        if (
            set(child.attrib) != {"name", "path"}
            or len(child)
            or (child.text or "").strip()
            or (child.tail or "").strip()
        ):
            raise ValueError(f"unexpected FileProvider path element <{child.tag}>")
        actual[child.tag, child.attrib["name"], child.attrib["path"]] += 1
    if actual != expected:
        raise ValueError(
            f"unexpected FileProvider roots: expected {sorted(expected.elements())}, "
            f"got {sorted(actual.elements())}"
        )


def verify_provider_paths(
    apk: Path, reference: str, *, play: bool, bundle_reference: str | None = None,
) -> None:
    """Validate manifest references and the selected APK XML, or raise ValueError.

    Verify the Play universal APK to cover resources across configuration splits.
    """
    android_home = os.environ.get("ANDROID_HOME")
    if not android_home:
        raise ValueError("ANDROID_HOME is required to verify FileProvider paths")
    sdk = Path(android_home)
    apk = apk.absolute()
    name = "xml/file_paths_play" if play else "xml/file_paths"
    dump = _run_sdk(sdk / "build-tools/36.0.0/aapt2", "dump", "resources", str(apk))
    resource_id, entry = _packaged_file(dump, name)
    _verify_reference(reference, name, resource_id, "APK manifest")
    if bundle_reference is not None:
        if not play:
            raise ValueError("a bundle FileProvider reference is only supported for Play")
        _verify_reference(bundle_reference, name, resource_id, "AAB manifest")

    try:
        with ZipFile(apk) as archive:
            if archive.namelist().count(entry) != 1:
                raise ValueError(f"expected exactly one {entry!r} entry in {apk}")
    except (BadZipFile, OSError) as error:
        raise ValueError(f"could not read APK {apk}: {error}") from error
    xml = _run_sdk(sdk / "cmdline-tools/latest/bin/apkanalyzer", "resources", "xml", "--file", f"/{entry}", str(apk))
    _verify_xml(xml, play=play)
