from contextlib import redirect_stderr, redirect_stdout
import io
import json
from pathlib import Path
import struct
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest import mock
import xml.etree.ElementTree as ET
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile, ZipInfo

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import verify_android_distribution as verifier


VERSION = "2.52.0-r4"
VERSION_CODE = 205200004
INSTALL = '<uses-permission android:name="android.permission.REQUEST_INSTALL_PACKAGES" />'
QUERY = '<uses-permission android:name="android.permission.QUERY_ALL_PACKAGES" />'
SDK = '<uses-sdk android:minSdkVersion="23" android:targetSdkVersion="36" />'
PROVIDER = """
    <provider android:name="androidx.core.content.FileProvider"
              android:authorities="com.ninitux.vpnrouter.fileprovider"
              android:exported="false" android:grantUriPermissions="true">
      <meta-data android:name="android.support.FILE_PROVIDER_PATHS" android:resource="@xml/file_paths" />
    </provider>
"""


def manifest(*, permission="", provider=PROVIDER, receiver="", extract=None):
    extraction = f' android:extractNativeLibs="{extract}"' if extract is not None else ""
    return f"""<manifest xmlns:android="http://schemas.android.com/apk/res/android"
                         package="com.ninitux.vpnrouter"
                         android:versionName="{VERSION}" android:versionCode="{VERSION_CODE}">
      {SDK}{QUERY}{permission}
      <application{extraction}>{provider}{receiver}</application>
    </manifest>"""


def config_manifest(split="config.arm64_v8a", code=VERSION_CODE):
    return f"""<manifest xmlns:android="http://schemas.android.com/apk/res/android"
                         package="com.ninitux.vpnrouter" split="{split}" android:versionCode="{code}">
      <application android:hasCode="false" />
    </manifest>"""


def program_header(kind, address, memory_size, *, flags, file_offset=0, file_size=0, alignment=16384):
    return struct.pack("<IIQQQQQQ", kind, flags, file_offset, address, 0, file_size, memory_size, alignment)


def elf(*headers, alignment=16384, address=16384, kind=1, machine=183):
    if not headers:
        headers = (program_header(kind, address, 120, flags=5, file_size=120, alignment=alignment),)
    return struct.pack(
        "<16sHHIQQQIHHHHHH", b"\x7fELF\x02\x01\x01", 3, machine, 1, 0, 64, 0, 0, 64, 56, len(headers), 0, 0, 0,
    ) + b"".join(headers)


class AndroidDistributionTests(unittest.TestCase):
    def setUp(self):
        self.work = Path(self.enterContext(TemporaryDirectory()))

    def write_manifest(self, name, content):
        path = self.work / name
        path.write_text(content, encoding="utf-8")
        return path

    def write_archive(self, name, *, prefix="lib/", library=None, stored=False, aligned=False, extra=None, has_box=True,
                      frames=elf(), dex_payload=b"\n".join(verifier.OWNER_GUARD_DEX_MARKERS)):
        path = self.work / name
        with ZipFile(path, "w") as archive:
            if has_box:
                for filename, data in (("libbox.so", elf() if library is None else library),
                                       ("libvpnrouter_frames.so", frames)):
                    if data is None:
                        continue
                    entry = ZipInfo(prefix + "arm64-v8a/" + filename)
                    entry.compress_type = ZIP_STORED if stored else ZIP_DEFLATED
                    if aligned:
                        padding = -(archive.fp.tell() + 30 + len(entry.filename) + 4) % 16384
                        entry.extra = struct.pack("<HH", 0xFFFF, padding) + bytes(padding)
                    archive.writestr(entry, data)
            if dex_payload is not None:
                dex_name = "base/dex/classes.dex" if prefix.startswith("base/") else "classes.dex"
                archive.writestr(dex_name, dex_payload)
            if extra:
                name, data = extra
                archive.writestr(prefix + name, data)
        return path

    def test_manifest_accepts_default_and_play_with_matching_versions(self):
        default = self.write_manifest("default.xml", manifest(permission=INSTALL))
        play_xml = manifest().replace(str(VERSION_CODE), hex(VERSION_CODE))
        play = self.write_manifest("play.xml", play_xml)
        self.assertEqual(
            verifier.verify_manifest(default, ET.parse(default).getroot(), VERSION, VERSION_CODE, play=False),
            ("@xml/file_paths", True),
        )
        self.assertEqual(
            verifier.verify_manifest(play, ET.parse(play).getroot(), VERSION, VERSION_CODE, play=True),
            ("@xml/file_paths", True),
        )

    def test_manifest_rejects_wrong_package_versions_and_test_receiver(self):
        for invalid, message in (
            (manifest().replace('package="com.ninitux.vpnrouter"', 'package="com.example.other"'), "package"),
            (manifest().replace(VERSION, VERSION + "+testhook"), "versionName"),
            (manifest().replace(str(VERSION_CODE), "123"), "versionCode"),
            (manifest(receiver='<receiver android:name=".TestHookReceiver"/>'), "test-only broadcast receiver"),
        ):
            with self.subTest(message=message), self.assertRaisesRegex(ValueError, message):
                path = self.write_manifest("play.xml", invalid)
                verifier.verify_manifest(path, ET.parse(path).getroot(), VERSION, VERSION_CODE, play=True)

    def test_manifest_rejects_permission_on_play_and_missing_permission_on_default(self):
        for play, permission in (
            (True, INSTALL),
            (True, INSTALL.replace("uses-permission ", "uses-permission-sdk-23 ")),
            (False, ""),
            (False, INSTALL.replace(" />", ' android:maxSdkVersion="25" />')),
        ):
            with self.subTest(play=play, permission=permission), self.assertRaisesRegex(
                ValueError, "REQUEST_INSTALL_PACKAGES"
            ):
                path = self.write_manifest("manifest.xml", manifest(permission=permission))
                verifier.verify_manifest(path, ET.parse(path).getroot(), VERSION, VERSION_CODE, play=play)

    def test_manifest_rejects_missing_or_unsafe_diagnostics_provider(self):
        for provider, message in (
            ("", "expected one diagnostics FileProvider"),
            (PROVIDER * 2, "expected one diagnostics FileProvider"),
            (PROVIDER.replace('exported="false"', 'exported="true"'), "android:exported"),
            (PROVIDER.replace('grantUriPermissions="true"', 'grantUriPermissions="false"'), "android:grantUriPermissions"),
            (PROVIDER.replace('android:resource="@xml/file_paths"', 'android:value="broken"'), "paths resource"),
        ):
            with self.subTest(provider=provider), self.assertRaisesRegex(ValueError, message):
                path = self.write_manifest("play.xml", manifest(provider=provider))
                verifier.verify_manifest(path, ET.parse(path).getroot(), VERSION, VERSION_CODE, play=True)

    def test_native_payload_rejects_extra_abi_and_incompatible_load_headers(self):
        invalid_archives = (
            ({"extra": ("x86_64/libbox.so", elf(machine=62))}, "only arm64-v8a"),
            ({"extra": ("arm64-v8a/libother.so", elf(alignment=4096))}, "libother.so: .*16 KiB aligned"),
            ({"library": elf(alignment=4096)}, "16 KiB aligned"),
            ({"library": elf(address=4096)}, "16 KiB aligned"),
            ({"library": elf(kind=4)}, "no ELF PT_LOAD headers"),
            ({"library": elf(machine=62)}, "AArch64 ELF64"),
        )
        for options, message in invalid_archives:
            with self.subTest(message=message), self.assertRaisesRegex(ValueError, message):
                path = self.write_archive("play.aab", prefix="base/lib/", **options)
                verifier.verify_native([path], "base/lib/", extract_native_libs=None)

    def test_play_rejects_unaligned_relro_within_writable_load_in_either_header_order(self):
        load = program_header(1, 0x4000, 0x3000, flags=6)
        relro = program_header(0x6474E552, 0x4000, 0x1000, flags=4, alignment=1)
        for relro_first in (False, True):
            with self.subTest(relro_first=relro_first), self.assertRaisesRegex(ValueError, "PT_GNU_RELRO"):
                headers = (relro, load) if relro_first else (load, relro)
                path = self.write_archive("play.aab", prefix="base/lib/", library=elf(*headers))
                verifier.verify_native([path], "base/lib/", extract_native_libs=None)

    def test_play_accepts_relro_without_an_unaligned_writable_tail_in_the_same_load(self):
        writable_load = program_header(1, 0x4000, 0x5000, flags=6)
        short_load = program_header(1, 0x4000, 0x1000, flags=6)
        separate_load = program_header(1, 0x5000, 0x1000, flags=6, file_offset=0x1000)
        read_only_load = program_header(1, 0x4000, 0x3000, flags=4)
        unaligned_relro = program_header(0x6474E552, 0x4000, 0x1000, flags=4, alignment=1)
        aligned_relro = program_header(0x6474E552, 0x4000, 0x4000, flags=4, alignment=1)
        empty_relro = program_header(0x6474E552, 0x5000, 0, flags=4, alignment=1)
        for case, headers in (
            ("no RELRO", (writable_load,)),
            ("aligned RELRO", (writable_load, aligned_relro)),
            ("load ends at RELRO", (short_load, unaligned_relro)),
            ("separate writable load", (short_load, separate_load, unaligned_relro)),
            ("read-only load", (read_only_load, unaligned_relro)),
            ("empty RELRO", (writable_load, empty_relro)),
        ):
            with self.subTest(case=case):
                path = self.write_archive("play.aab", prefix="base/lib/", library=elf(*headers))
                verifier.verify_native([path], "base/lib/", extract_native_libs=None)

    def test_manifest_checks_sdk_uncapped_visibility_and_major_version(self):
        valid = manifest(extract="false").replace(
            "package=", 'android:versionCodeMajor="0x0" package=', 1
        )
        path = self.write_manifest("play.xml", valid)
        self.assertEqual(
            verifier.verify_manifest(path, ET.parse(path).getroot(), VERSION, VERSION_CODE, play=True),
            ("@xml/file_paths", False),
        )
        for invalid, message in (
            (valid.replace(SDK, ""), "uses-sdk"),
            (valid.replace(SDK, SDK * 2), "uses-sdk"),
            (valid.replace('minSdkVersion="23"', 'minSdkVersion="24"'), "minSdkVersion"),
            (valid.replace('targetSdkVersion="36"', 'targetSdkVersion="35"'), "targetSdkVersion"),
            (valid.replace(QUERY, ""), "QUERY_ALL_PACKAGES"),
            (valid.replace(QUERY, QUERY.replace(" />", ' android:maxSdkVersion="36" />')), "QUERY_ALL_PACKAGES"),
            (valid.replace(QUERY, QUERY.replace("uses-permission ", "uses-permission-sdk-23 ")), "QUERY_ALL_PACKAGES"),
            (valid.replace('versionCodeMajor="0x0"', 'versionCodeMajor="1"'), "versionCodeMajor"),
            (valid.replace('versionCodeMajor="0x0"', 'versionCodeMajor="invalid"'), "versionCodeMajor"),
            (valid.replace('extractNativeLibs="false"', 'extractNativeLibs="@bool/extract"'), "extractNativeLibs"),
        ):
            with self.subTest(invalid=invalid), self.assertRaisesRegex(ValueError, message):
                path = self.write_manifest("play.xml", invalid)
                verifier.verify_manifest(path, ET.parse(path).getroot(), VERSION, VERSION_CODE, play=True)

    def test_apk_requires_stored_16_kib_alignment_for_direct_loading(self):
        compressed = self.write_archive("deflated.apk")
        aligned = self.write_archive("aligned.apk", stored=True, aligned=True)
        unaligned = self.write_archive("unaligned.apk", stored=True)
        bundle = self.write_archive("play.aab", prefix="base/lib/", stored=True)

        expected = verifier.verify_native([aligned], "lib/", extract_native_libs=False)
        self.assertEqual(verifier.verify_native([compressed], "lib/", extract_native_libs=True), expected)
        self.assertEqual(verifier.verify_native([unaligned], "lib/", extract_native_libs=True), expected)
        self.assertEqual(verifier.verify_native([bundle], "base/lib/", extract_native_libs=None), expected)
        with self.assertRaisesRegex(ValueError, "must be uncompressed"):
            verifier.verify_native([compressed], "lib/", extract_native_libs=False)
        with self.assertRaisesRegex(ValueError, "unaligned ZIP offset"):
            verifier.verify_native([unaligned], "lib/", extract_native_libs=False)

    def test_apk_checks_elf_and_relro_for_every_library(self):
        load = program_header(1, 0x4000, 0x3000, flags=6)
        relro = program_header(0x6474E552, 0x4000, 0x1000, flags=4, alignment=1)
        for bad_library, message in (
            (elf(alignment=4096), "not 16 KiB aligned"),
            (elf(load, relro), "ELF PT_GNU_RELRO"),
            (elf(program_header(1, 0x4000, 120, flags=5, file_size=121)), "invalid file or memory size"),
        ):
            with self.subTest(message=message), self.assertRaisesRegex(ValueError, f"libother.so: .*{message}"):
                path = self.write_archive("default.apk", extra=("arm64-v8a/libother.so", bad_library))
                verifier.verify_native([path], "lib/", extract_native_libs=True)

    def test_bundle_alignment_requirements_follow_generated_apk_extraction(self):
        for alignment in (None, "PAGE_ALIGNMENT_4K", "PAGE_ALIGNMENT_16K", "PAGE_ALIGNMENT_64K"):
            with self.subTest(alignment=alignment):
                config = self.write_config(alignment)
                verifier.verify_bundle_config(config, direct_load=False)
                if alignment in {"PAGE_ALIGNMENT_16K", "PAGE_ALIGNMENT_64K"}:
                    verifier.verify_bundle_config(config, direct_load=True)
                else:
                    with self.assertRaisesRegex(ValueError, "require 16 KiB bundle alignment"):
                        verifier.verify_bundle_config(config, direct_load=True)

        config = self.write_manifest("config.json", '{"optimizations":[]}')
        with self.assertRaisesRegex(ValueError, "expected bundletool dump config JSON"):
            verifier.verify_bundle_config(config, direct_load=False)

    def write_version(self, version=VERSION):
        return self.write_manifest("AppVersion.cs", f'    public static readonly string Version = "{version}";\n')

    def write_config(self, alignment=None):
        config = {"optimizations": {"uncompressNativeLibraries": {"alignment": alignment}}} if alignment else {}
        return self.write_manifest("config.json", json.dumps(config))

    def test_version_code_uses_app_version_and_preserves_candidate_stable_order(self):
        for version, code in (
            ("0.0.0-r1", 1),
            ("2.51.4-r5", 205100405),
            ("2.51.4-r98", 205100498),
            ("2.51.4", 205100499),
            ("2.51.5-r1", 205100501),
            ("20.999.999", 2099999999),
        ):
            with self.subTest(version=version):
                self.assertEqual(verifier.expected_version(self.write_version(version), version), (version, code))

        for version in ("02.51.4", "2.1000.4", "2.51.1000", "2.51.4-r0", "2.51.4-r01", "2.51.4-r99", "21.0.0"):
            with self.subTest(version=version), self.assertRaisesRegex(ValueError, "invalid Android|exceeds the Play limit"):
                verifier.expected_version(self.write_version(version))
        with self.assertRaisesRegex(ValueError, "does not match tag version"):
            verifier.expected_version(self.write_version(), "2.52.0")

    def run_cli(self, arguments):
        output = io.StringIO()
        errors = io.StringIO()
        with mock.patch.object(sys, "argv", [verifier.__file__, *map(str, arguments)]):
            with redirect_stdout(output), redirect_stderr(errors):
                status = verifier.main()
        return status, output.getvalue(), errors.getvalue()

    @mock.patch.object(verifier, "verify_provider_paths")
    def test_github_only_cli_checks_the_tag_and_declared_provider(self, provider):
        apk = self.write_archive("default.apk")
        xml = self.write_manifest("default.xml", manifest(permission=INSTALL))
        command = ["--app-version-source", self.write_version(), "--default-apk", apk, xml, "--github-only"]
        status, output, errors = self.run_cli([*command, "--tag-version", VERSION])
        self.assertEqual(status, 0, errors)
        self.assertIn(str(VERSION_CODE), output)
        provider.assert_called_once_with(apk, "@xml/file_paths", play=False)

        status, _, errors = self.run_cli([*command, "--tag-version", "2.52.0"])
        self.assertEqual(status, 1)
        self.assertIn("does not match tag version", errors)

        wrong_code = manifest(permission=INSTALL).replace(str(VERSION_CODE), str(VERSION_CODE + 1))
        self.write_manifest("default.xml", wrong_code)
        status, _, errors = self.run_cli([*command, "--tag-version", VERSION])
        self.assertEqual(status, 1)
        self.assertIn("expected versionCode", errors)

        self.write_manifest("default.xml", manifest(permission=INSTALL))
        provider.side_effect = ValueError("unexpected FileProvider roots")
        status, _, errors = self.run_cli([*command, "--tag-version", VERSION])
        self.assertEqual(status, 1)
        self.assertIn("unexpected FileProvider roots", errors)

    @mock.patch.object(verifier, "verify_provider_paths")
    def test_cli_checks_libbox_parity_and_provider_references_across_channels_and_splits(self, provider):
        default = self.write_archive("default.apk")
        bundle = self.write_archive("play.aab", prefix="base/lib/")
        universal = self.write_archive("universal.apk", stored=True, aligned=True)
        split_base = self.write_archive("base-master.apk", has_box=False)
        split_abi = self.write_archive("base-arm64_v8a.apk", stored=True, aligned=True)
        bundle_xml = manifest(provider=PROVIDER.replace("@xml/file_paths", "@xml/file_paths_play"))
        universal_xml = manifest(extract="false", provider=PROVIDER.replace("@xml/file_paths", "@0x7f120001"))
        split_base_xml = universal_xml.replace("@0x7f120001", "@0x7f120002")
        command = [
            "--app-version-source", self.write_version(),
            "--default-apk", default, self.write_manifest("default.xml", manifest(permission=INSTALL)),
            "--play-aab", bundle, self.write_manifest("aab.xml", bundle_xml), self.write_config("PAGE_ALIGNMENT_16K"),
            "--play-apk", universal, self.write_manifest("universal.xml", universal_xml),
            "--play-split-apk", split_base, self.write_manifest("base.xml", split_base_xml),
            "--play-split-apk", split_abi, self.write_manifest("abi.xml", config_manifest()),
        ]

        status, output, errors = self.run_cli(command)
        self.assertEqual(status, 0, errors)
        self.assertIn("libbox.so parity", output)
        self.assertEqual(provider.call_args_list, [
            mock.call(default, "@xml/file_paths", play=False),
            mock.call(universal, "@0x7f120001", play=True, bundle_reference="@xml/file_paths_play"),
            mock.call(split_base, "@0x7f120002", play=True, bundle_reference="@xml/file_paths_play"),
        ])

        for name, options in (
            ("default.apk", {}),
            ("play.aab", {"prefix": "base/lib/"}),
            ("universal.apk", {"stored": True, "aligned": True}),
            ("base-arm64_v8a.apk", {"stored": True, "aligned": True}),
        ):
            with self.subTest(name=name):
                self.write_archive(name, library=elf() + b"changed native payload", **options)
                status, _, errors = self.run_cli(command)
                self.assertEqual(status, 1)
                self.assertIn("libbox.so must match across the default APK and Play artifacts", errors)
                self.write_archive(name, frames=None, **options)
                status, _, errors = self.run_cli(command)
                self.assertEqual(status, 1)
                self.assertIn("expected native library", errors)
                self.assertIn("libvpnrouter_frames.so", errors)
                self.write_archive(name, frames=elf() + b"changed frame clock", **options)
                status, _, errors = self.run_cli(command)
                self.assertEqual(status, 1)
                self.assertIn("libvpnrouter_frames.so must match", errors)
                self.write_archive(name, **options)

        self.write_config("PAGE_ALIGNMENT_4K")
        status, _, errors = self.run_cli(command)
        self.assertEqual(status, 1)
        self.assertIn("require 16 KiB bundle alignment", errors)

    @mock.patch.object(verifier, "verify_provider_paths")
    def test_device_split_set_checks_base_manifest_and_applies_extraction_to_config_apks(self, _):
        base = self.write_archive("base-master.apk", has_box=False)
        abi = self.write_archive("base-arm64_v8a.apk", stored=True, aligned=True)
        base_xml = self.write_manifest("base.xml", manifest(extract="false"))
        abi_xml = self.write_manifest("abi.xml", config_manifest())
        splits = [(base, base_xml), (abi, abi_xml)]
        with self.assertRaisesRegex(ValueError, "expected one Play device split base manifest"):
            verifier.verify_device_splits(splits[1:], VERSION, VERSION_CODE, "@xml/file_paths_play")
        with self.assertRaisesRegex(ValueError, "duplicate device split"):
            verifier.verify_device_splits(splits + splits[1:], VERSION, VERSION_CODE, "@xml/file_paths_play")

        for bad_base, message in (
            (manifest(extract="false", permission=INSTALL), "REQUEST_INSTALL_PACKAGES"),
            (manifest(extract="false").replace(SDK, ""), "uses-sdk"),
        ):
            with self.subTest(message=message), self.assertRaisesRegex(ValueError, message):
                self.write_manifest("base.xml", bad_base)
                verifier.verify_device_splits(splits, VERSION, VERSION_CODE, "@xml/file_paths_play")
        self.write_manifest("base.xml", manifest(extract="false"))

        self.write_manifest("abi.xml", config_manifest(code=VERSION_CODE + 1))
        with self.assertRaisesRegex(ValueError, "expected versionCode"):
            verifier.verify_device_splits(splits, VERSION, VERSION_CODE, "@xml/file_paths_play")
        self.write_manifest("abi.xml", config_manifest())

        self.write_archive(abi.name)
        with self.assertRaisesRegex(ValueError, "must be uncompressed"):
            verifier.verify_device_splits(splits, VERSION, VERSION_CODE, "@xml/file_paths_play")
        self.write_archive(abi.name, has_box=False)
        with self.assertRaisesRegex(ValueError, "expected native library .*libbox.so"):
            verifier.verify_device_splits(splits, VERSION, VERSION_CODE, "@xml/file_paths_play")

    def test_dex_owner_guard_accepts_full_markers_and_rejects_missing_dex_or_marker(self):
        apk = self.write_archive("guarded.apk")
        verifier.verify_dex_owner_guard(apk)
        aab = self.write_archive("guarded.aab", prefix="base/lib/")
        verifier.verify_dex_owner_guard(aab, dex_prefix="base/dex/")

        no_dex = self.write_archive("no-dex.apk", dex_payload=None)
        with self.assertRaisesRegex(ValueError, "expected compiled DEX"):
            verifier.verify_dex_owner_guard(no_dex)

        for omitted in verifier.OWNER_GUARD_DEX_MARKERS:
            partial = b"\n".join(m for m in verifier.OWNER_GUARD_DEX_MARKERS if m != omitted)
            with self.subTest(omitted=omitted.decode("ascii")):
                bad_apk = self.write_archive("bad.apk", dex_payload=partial)
                with self.assertRaisesRegex(ValueError, "owner-guard markers"):
                    verifier.verify_dex_owner_guard(bad_apk)
