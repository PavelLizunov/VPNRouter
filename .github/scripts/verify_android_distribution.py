"""Verify Android manifests and native payloads from the hosted channel builds."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import struct
import sys
import xml.etree.ElementTree as ET
from zipfile import BadZipFile, ZIP_DEFLATED, ZIP_STORED, ZipFile

from android_provider_paths import verify_provider_paths


ANDROID = "{http://schemas.android.com/apk/res/android}"
PACKAGE = "com.ninitux.vpnrouter"
INSTALL_PERMISSION = "android.permission.REQUEST_INSTALL_PACKAGES"
QUERY_PERMISSION = "android.permission.QUERY_ALL_PACKAGES"
FILE_PROVIDER = PACKAGE + ".fileprovider"
ABI = "arm64-v8a"
PAGE_SIZE = 16 * 1024
PT_LOAD = 1
PT_GNU_RELRO = 0x6474E552
PF_W = 2
ELF_HEADER = struct.Struct("<16sHHIQQQIHHHHHH")
PROGRAM_HEADER = struct.Struct("<IIQQQQQQ")
ZIP_LOCAL_HEADER = struct.Struct("<4s4xH16xHH")
APP_VERSION = re.compile(r'^[ 	]*public static readonly string Version = "([^"\r\n]+)";[ 	]*$', re.MULTILINE)
RELEASE_VERSION = re.compile(r"(0|[1-9][0-9]?)\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})(?:-r([1-9][0-9]?))?")
OWNER_GUARD_DEX_MARKERS = (
    b"vpnrouter-approved",
    b"Lcom/ninitux/vpnrouter/AndroidTunnelPolicy;",
    b"Lcom/ninitux/vpnrouter/AndroidTunnelPolicy$Owners;",
    b"getConnectionOwnerUid",
    b"findConnectionOwner",
)


def expected_version(path, tag_version=None):
    versions = APP_VERSION.findall(path.read_text(encoding="utf-8-sig"))
    if len(versions) != 1:
        raise ValueError(f"{path}: expected exactly one AppVersion.Version declaration")
    version = versions[0]
    if tag_version is not None and version != tag_version:
        raise ValueError(f"{path}: AppVersion.Version {version!r} does not match tag version {tag_version!r}")

    match = RELEASE_VERSION.fullmatch(version)
    if not match or match[4] == "99":
        raise ValueError(f"{path}: invalid Android AppVersion.Version {version!r}")
    major, minor, patch = map(int, match.groups()[:3])
    slot = int(match[4]) if match[4] else 99
    code = major * 100_000_000 + minor * 100_000 + patch * 100 + slot
    if code > 2_100_000_000:
        raise ValueError(f"{path}: Android versionCode {code} exceeds the Play limit")
    return version, code


def manifest_int(raw):
    try:
        return int(raw, 16 if raw.lower().startswith("0x") else 10)
    except ValueError:
        return None


def verify_identity(path, manifest, version_name, version_code):
    if manifest.tag != "manifest" or manifest.get("package") != PACKAGE:
        raise ValueError(f"{path}: expected manifest package {PACKAGE}")
    actual_name = manifest.get(ANDROID + "versionName")
    # Configuration splits may omit the display version. The base must declare it.
    if actual_name != version_name and (actual_name is not None or not manifest.get("split")):
        raise ValueError(f"{path}: expected versionName {version_name}")
    raw_code = manifest.get(ANDROID + "versionCode", "")
    if manifest_int(raw_code) != version_code:
        raise ValueError(f"{path}: expected versionCode {version_code}, got {raw_code!r}")
    code_major = manifest.get(ANDROID + "versionCodeMajor")
    if code_major is not None and manifest_int(code_major) != 0:
        raise ValueError(f"{path}: expected versionCodeMajor absent or zero, got {code_major!r}")


def verify_manifest(path, manifest, version_name, version_code, *, play):
    verify_identity(path, manifest, version_name, version_code)
    if manifest.get("split"):
        raise ValueError(f"{path}: expected a base manifest")
    sdk_entries = manifest.findall("uses-sdk")
    if len(sdk_entries) != 1:
        raise ValueError(f"{path}: expected exactly one uses-sdk declaration")
    for name, value in (("minSdkVersion", 23), ("targetSdkVersion", 36)):
        if manifest_int(sdk_entries[0].get(ANDROID + name, "")) != value:
            raise ValueError(f"{path}: expected android:{name}={value}")

    permissions = [
        entry for entry in manifest
        if entry.tag == "uses-permission" or entry.tag.startswith("uses-permission-")
    ]
    if play and any(entry.get(ANDROID + "name") == INSTALL_PERMISSION for entry in permissions):
        raise ValueError(f"{path}: Play must omit {INSTALL_PERMISSION}")
    uncapped = {
        entry.get(ANDROID + "name") for entry in permissions
        if entry.tag == "uses-permission" and ANDROID + "maxSdkVersion" not in entry.attrib
    }
    required = (QUERY_PERMISSION,) if play else (QUERY_PERMISSION, INSTALL_PERMISSION)
    for permission in required:
        if permission not in uncapped:
            raise ValueError(f"{path}: expected {permission} without a maxSdkVersion")

    applications = manifest.findall("application")
    if len(applications) != 1:
        raise ValueError(f"{path}: expected exactly one application declaration")
    # Android extracts native libraries by default when the manifest omits this attribute.
    extract_native_libs = applications[0].get(ANDROID + "extractNativeLibs", "true")
    if extract_native_libs not in {"true", "false"}:
        raise ValueError(f"{path}: invalid android:extractNativeLibs {extract_native_libs!r}")

    providers = [
        provider for provider in manifest.findall("./application/provider")
        if FILE_PROVIDER in provider.get(ANDROID + "authorities", "").split(";")
    ]
    if len(providers) != 1:
        raise ValueError(f"{path}: expected one diagnostics FileProvider with authority {FILE_PROVIDER}")
    provider = providers[0]
    expected = {
        "name": "androidx.core.content.FileProvider",
        "authorities": FILE_PROVIDER,
        "exported": "false",
        "grantUriPermissions": "true",
    }
    for name, value in expected.items():
        if provider.get(ANDROID + name) != value:
            raise ValueError(f"{path}: diagnostics FileProvider must set android:{name}={value}")
    paths = [
        entry.get(ANDROID + "resource")
        for entry in provider.findall("meta-data")
        if entry.get(ANDROID + "name") == "android.support.FILE_PROVIDER_PATHS"
    ]
    if len(paths) != 1 or not paths[0] or paths[0] == "@null":
        raise ValueError(f"{path}: diagnostics FileProvider must declare a paths resource")

    for receiver in applications[0].findall("receiver"):
        if receiver.get(ANDROID + "name", "").rsplit(".", 1)[-1] == "TestHookReceiver":
            raise ValueError(f"{path}: found the test-only broadcast receiver")
    return paths[0], extract_native_libs == "true"


def verify_elf(stream, size, label):
    header = stream.read(ELF_HEADER.size)
    if len(header) != ELF_HEADER.size:
        raise ValueError(f"{label}: truncated ELF header")
    ident, kind, machine, version, _, offset, _, _, header_size, entry_size, count, *_ = ELF_HEADER.unpack(header)
    # ELF64, little-endian, AArch64, ET_DYN.
    if ident[:7] != b"\x7fELF\x02\x01\x01" or machine != 183 or kind != 3 or version != 1:
        raise ValueError(f"{label}: expected a little-endian AArch64 ELF64 shared library")
    if (
        header_size != ELF_HEADER.size
        or entry_size != PROGRAM_HEADER.size
        or count == 0
        or offset < ELF_HEADER.size
        or offset + entry_size * count > size
    ):
        raise ValueError(f"{label}: invalid ELF program header table")

    stream.seek(offset)
    load_count = 0
    writable_loads = []
    unaligned_relro = []
    for index in range(count):
        kind, flags, file_offset, address, _, file_size, memory_size, alignment = PROGRAM_HEADER.unpack(
            stream.read(entry_size)
        )
        end = address + memory_size
        if kind == PT_GNU_RELRO and memory_size and end % PAGE_SIZE:
            unaligned_relro.append((index, address, end))
        if kind != PT_LOAD:
            continue
        load_count += 1
        if file_size > memory_size or (file_size and file_offset + file_size > size):
            raise ValueError(f"{label}: ELF PT_LOAD header {index} has an invalid file or memory size")
        if (
            alignment < PAGE_SIZE
            or alignment & (alignment - 1)
            or (file_offset - address) % alignment
        ):
            raise ValueError(f"{label}: ELF PT_LOAD header {index} is not 16 KiB aligned")
        if flags & PF_W:
            writable_loads.append((address, end))
    if not load_count:
        raise ValueError(f"{label}: no ELF PT_LOAD headers")

    # Page rounding would protect writable data after RELRO in the same load segment.
    for index, start, end in unaligned_relro:
        if any(load_start <= start and end < load_end for load_start, load_end in writable_loads):
            raise ValueError(
                f"{label}: ELF PT_GNU_RELRO header {index} ends at {end:#x} without 16 KiB alignment "
                "and is followed by writable data in the same PT_LOAD segment"
            )


def apk_data_offset(raw, entry, label):
    raw.seek(entry.header_offset)
    header = raw.read(ZIP_LOCAL_HEADER.size)
    if len(header) != ZIP_LOCAL_HEADER.size:
        raise ValueError(f"{label}: truncated local ZIP header")
    signature, compression, name_length, extra_length = ZIP_LOCAL_HEADER.unpack(header)
    if signature != b"PK\x03\x04":
        raise ValueError(f"{label}: invalid local ZIP header")
    if compression != entry.compress_type:
        raise ValueError(f"{label}: inconsistent local ZIP compression method")
    return entry.header_offset + ZIP_LOCAL_HEADER.size + name_length + extra_length


def verify_native(archives, prefix, *, extract_native_libs):
    # An AAB is a publishing archive. Only generated APKs have install-time ZIP constraints.
    required = ("libbox.so", "libvpnrouter_frames.so")
    digests = {}
    names = set()
    for path in archives:
        with path.open("rb") as raw, ZipFile(raw) as archive:
            for entry in archive.infolist():
                if entry.is_dir() or not entry.filename.startswith(prefix):
                    continue
                abi, _, name = entry.filename[len(prefix):].partition("/")
                if abi != ABI:
                    raise ValueError(f"{path}: expected only {ABI} native libraries, found {abi}")
                if not name.endswith(".so"):
                    continue
                label = f"{path}!{entry.filename}"
                if "/" in name or name in names:
                    raise ValueError(f"{label}: expected unique native libraries directly under {ABI}")
                names.add(name)

                if extract_native_libs is not None:
                    if entry.compress_type not in {ZIP_STORED, ZIP_DEFLATED}:
                        raise ValueError(f"{label}: unsupported APK library compression method {entry.compress_type}")
                    data_offset = apk_data_offset(raw, entry, label)
                    if not extract_native_libs:
                        if entry.compress_type != ZIP_STORED:
                            raise ValueError(f"{label}: APK library must be uncompressed when extractNativeLibs=false")
                        if data_offset % PAGE_SIZE:
                            raise ValueError(f"{label}: uncompressed APK library starts at unaligned ZIP offset {data_offset}")

                with archive.open(entry) as stream:
                    verify_elf(stream, entry.file_size, label)
                    if name in required:
                        stream.seek(0)
                        digests[name] = hashlib.file_digest(stream, "sha256").hexdigest()
    for name in required:
        if name not in digests:
            raise ValueError(f"{', '.join(map(str, archives))}: expected native library {prefix}{ABI}/{name}")
    return digests


def verify_dex_owner_guard(archive_path, *, dex_prefix=""):
    dex_blobs = []
    with ZipFile(archive_path) as archive:
        for entry in archive.infolist():
            if entry.is_dir():
                continue
            if not entry.filename.startswith(dex_prefix):
                continue
            rel = entry.filename[len(dex_prefix):]
            if "/" not in rel and re.fullmatch(r"classes[0-9]*\.dex", rel):
                dex_blobs.append(archive.read(entry))
    if not dex_blobs:
        raise ValueError(f"{archive_path}: expected compiled DEX under {dex_prefix or 'archive root'}")
    combined = b"".join(dex_blobs)
    missing = [marker.decode("ascii") for marker in OWNER_GUARD_DEX_MARKERS if marker not in combined]
    if missing:
        raise ValueError(
            f"{archive_path}: compiled DEX is missing Android split-tunnel owner-guard markers: {', '.join(missing)}"
        )


def verify_bundle_config(path, *, direct_load):
    config = json.loads(path.read_text(encoding="utf-8"))
    try:
        alignment = config.get("optimizations", {}).get("uncompressNativeLibraries", {}).get("alignment")
    except AttributeError as error:
        raise ValueError(f"{path}: expected bundletool dump config JSON") from error
    if alignment is not None and not isinstance(alignment, str):
        raise ValueError(f"{path}: expected a bundle alignment enum value, got {alignment!r}")
    # The bundle's alignment setting governs generated APKs that load from ZIP.
    # APKs that extract their libraries can use a bundle with no page alignment setting.
    if direct_load and alignment not in {"PAGE_ALIGNMENT_16K", "PAGE_ALIGNMENT_64K"}:
        raise ValueError(f"{path}: direct-loaded Play libraries require 16 KiB bundle alignment, got {alignment!r}")


def verify_device_splits(splits, version_name, version_code, bundle_reference):
    bases = []
    split_ids = set()
    for apk, path in splits:
        manifest = ET.parse(path).getroot()
        split_id = manifest.get("split")
        if not split_id:
            bases.append((apk, path, manifest))
            continue
        if split_id in split_ids:
            raise ValueError(f"{path}: duplicate device split {split_id!r}")
        split_ids.add(split_id)
        verify_identity(path, manifest, version_name, version_code)

    if len(bases) != 1:
        raise ValueError(f"expected one Play device split base manifest, found {len(bases)}")
    base, path, manifest = bases[0]
    reference, extract = verify_manifest(path, manifest, version_name, version_code, play=True)
    verify_provider_paths(base, reference, play=True, bundle_reference=bundle_reference)
    verify_dex_owner_guard(base)
    # Android applies the base application's extraction setting to the full installed split set.
    digest = verify_native([apk for apk, _ in splits], "lib/", extract_native_libs=extract)
    return digest, extract


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--app-version-source", required=True, type=Path)
    parser.add_argument("--tag-version")
    parser.add_argument("--github-only", action="store_true")
    parser.add_argument("--default-apk", required=True, nargs=2, type=Path, metavar=("APK", "MANIFEST"))
    parser.add_argument("--play-aab", nargs=3, type=Path, metavar=("AAB", "MANIFEST", "CONFIG"))
    parser.add_argument("--play-apk", nargs=2, type=Path, metavar=("APK", "MANIFEST"))
    parser.add_argument("--play-split-apk", action="append", nargs=2, type=Path, metavar=("APK", "MANIFEST"))
    args = parser.parse_args()

    play_inputs = (args.play_aab, args.play_apk, args.play_split_apk)
    if args.github_only and any(play_inputs):
        parser.error("--github-only does not take Play artifacts")
    if not args.github_only and not all(play_inputs):
        parser.error("Play verification requires the AAB, universal APK and device split set")

    try:
        version_name, version_code = expected_version(args.app_version_source, args.tag_version)
        apk, path = args.default_apk
        reference, extract = verify_manifest(path, ET.parse(path).getroot(), version_name, version_code, play=False)
        verify_provider_paths(apk, reference, play=False)
        verify_dex_owner_guard(apk)
        default_digest = verify_native([apk], "lib/", extract_native_libs=extract)
        print(f"Verified {apk} manifest and native payload for {PACKAGE} {version_name} ({version_code})")

        if not args.github_only:
            aab, path, config = args.play_aab
            bundle_reference, _ = verify_manifest(path, ET.parse(path).getroot(), version_name, version_code, play=True)
            verify_dex_owner_guard(aab, dex_prefix="base/dex/")
            bundle_digest = verify_native([aab], "base/lib/", extract_native_libs=None)

            universal, path = args.play_apk
            reference, extract = verify_manifest(path, ET.parse(path).getroot(), version_name, version_code, play=True)
            verify_provider_paths(universal, reference, play=True, bundle_reference=bundle_reference)
            verify_dex_owner_guard(universal)
            universal_digest = verify_native([universal], "lib/", extract_native_libs=extract)
            device_digest, device_extract = verify_device_splits(
                args.play_split_apk, version_name, version_code, bundle_reference
            )
            verify_bundle_config(config, direct_load=not (extract and device_extract))

            digests = (
                (apk, default_digest),
                (aab, bundle_digest),
                (universal, universal_digest),
                ("Play device split set", device_digest),
            )
            for name, expected in default_digest.items():
                if any(digest[name] != expected for _, digest in digests):
                    details = ", ".join(f"{label}={digest[name]}" for label, digest in digests)
                    raise ValueError(f"{name} must match across the default APK and Play artifacts: {details}")
            print(f"Verified {aab}, {universal} and the Play device split set, including libbox.so parity and frame clock parity")
    except (BadZipFile, ET.ParseError, OSError, ValueError, struct.error) as error:
        print(f"Android distribution verification failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
