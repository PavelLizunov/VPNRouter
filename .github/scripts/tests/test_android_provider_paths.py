import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
import warnings
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from android_provider_paths import verify_provider_paths


GITHUB_ENTRY = "res/xml/file_paths.xml"
PLAY_ENTRY = "res/renamed.xml"
GITHUB_ID = 0x7F150000
PLAY_ID = 0x7F150001
RESOURCE_DUMP = f"""
Binary APK
Package name=com.ninitux.vpnrouter id=7f
  type xml id=15 entryCount=2
    resource {GITHUB_ID:#010x} xml/file_paths
      () (file) {GITHUB_ENTRY} type=XML
    resource {PLAY_ID:#010x} xml/file_paths_play
      () (file) {PLAY_ENTRY} type=XML
  type string id=16 entryCount=1
    resource 0x7f160000 string/app_name
      () "VPNRouter"
"""
PLAY_XML = """<?xml version="1.0" encoding="utf-8"?>
<paths>
  <external-files-path name="diagnostics" path="diagnostics/" />
  <cache-path name="diagnostics_cache" path="diagnostics/" />
</paths>
"""
UPDATE_ROOT = '<cache-path name="update_cache" path="updates/" />'
GITHUB_XML = PLAY_XML.replace("<paths>", f"<paths>{UPDATE_ROOT}")


class AndroidProviderPathsTests(unittest.TestCase):
    def setUp(self):
        self.work = Path(self.enterContext(TemporaryDirectory()))
        self.sdk = self.work / "Android SDK"
        self.apk = self.work / "package with spaces.apk"
        with ZipFile(self.apk, "w") as archive:
            archive.writestr(GITHUB_ENTRY, "mocked binary XML")
            archive.writestr(PLAY_ENTRY, "mocked binary XML")
        self.enterContext(patch.dict(os.environ, {"ANDROID_HOME": str(self.sdk)}))
        self.run_sdk = self.enterContext(patch("android_provider_paths.subprocess.run"))

    def verify(self, reference, *, play=True, bundle_reference=None, dump=RESOURCE_DUMP, xml=PLAY_XML):
        self.run_sdk.reset_mock()
        self.run_sdk.side_effect = [
            subprocess.CompletedProcess([], 0, dump, ""),
            subprocess.CompletedProcess([], 0, xml, ""),
        ]
        verify_provider_paths(self.apk, reference, play=play, bundle_reference=bundle_reference)

    def test_github_accepts_its_update_and_diagnostics_roots(self):
        self.verify("@xml/file_paths", play=False, xml=GITHUB_XML)

    def test_play_resolves_symbolic_and_numeric_references_to_packaged_file(self):
        for reference in (
            "@xml/file_paths_play",
            "@com.ninitux.vpnrouter:xml/file_paths_play",
            f"@{PLAY_ID:#x}",
            f"@ref/{PLAY_ID:#x}",
            f"@{PLAY_ID}",
            str(PLAY_ID),
        ):
            with self.subTest(reference=reference):
                self.verify(reference, bundle_reference=f"@{PLAY_ID:#x}")
                self.assertEqual(
                    [call.args[0] for call in self.run_sdk.call_args_list],
                    [
                        [str(self.sdk / "build-tools/36.0.0/aapt2"), "dump", "resources", str(self.apk)],
                        [str(self.sdk / "cmdline-tools/latest/bin/apkanalyzer"),
                         "resources", "xml", "--file", f"/{PLAY_ENTRY}", str(self.apk)],
                    ],
                )

    def test_swapped_or_unsupported_manifest_references_fail(self):
        for play, reference in (
            (False, "@xml/file_paths_play"),
            (True, f"@{GITHUB_ID:#x}"),
            (True, "@com.example.other:xml/file_paths_play"),
            (True, "@string/file_paths_play"),
            (True, "@null"),
            (True, "@xml/file_paths_play @xml/file_paths"),
        ):
            with self.subTest(play=play, reference=reference), self.assertRaisesRegex(ValueError, "APK manifest"):
                self.verify(reference, play=play)
            self.run_sdk.assert_called_once()

    def test_play_rejects_aab_reference_mismatches(self):
        for reference in ("@xml/file_paths", str(GITHUB_ID), "@null", ""):
            with self.subTest(reference=reference), self.assertRaisesRegex(ValueError, "AAB manifest"):
                self.verify("@xml/file_paths_play", bundle_reference=reference)
            self.run_sdk.assert_called_once()

    def test_invalid_or_ambiguous_resource_table_entries_fail(self):
        default_value = f"() (file) {PLAY_ENTRY} type=XML"
        for dump, message in (
            (RESOURCE_DUMP.replace("xml/file_paths_play", "xml/unrelated"), "exactly one APK resource"),
            (RESOURCE_DUMP.replace("com.ninitux.vpnrouter", "com.example.other"), "exactly one APK resource"),
            (RESOURCE_DUMP.replace("xml/file_paths\n", "xml/file_paths_play\n"), "exactly one APK resource"),
            (RESOURCE_DUMP.replace(f"{GITHUB_ID:#010x}", f"{PLAY_ID:#010x}"), "ambiguous APK resource ID"),
            (RESOURCE_DUMP.replace(default_value, f"{default_value}\n      (fr) (file) {PLAY_ENTRY}"), "configuration"),
            (RESOURCE_DUMP.replace(default_value, f"{default_value}\n      (fr) @{GITHUB_ID:#x}"), "configuration"),
            (RESOURCE_DUMP.replace(default_value, f"(v24) (file) {PLAY_ENTRY}"), "configuration"),
            (RESOURCE_DUMP.replace(default_value, f"() @{GITHUB_ID:#x}"), "configuration"),
            (RESOURCE_DUMP.replace(PLAY_ENTRY, "res/../wrong.xml"), "invalid packaged file path"),
        ):
            with self.subTest(dump=dump), self.assertRaisesRegex(ValueError, message):
                self.verify("@xml/file_paths_play", dump=dump)
            self.run_sdk.assert_called_once()

    def test_packaged_file_must_exist_once(self):
        with self.assertRaisesRegex(ValueError, "exactly one .* entry"):
            self.verify("@xml/file_paths_play", dump=RESOURCE_DUMP.replace(PLAY_ENTRY, "res/missing.xml"))

        with warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)
            with ZipFile(self.apk, "a") as archive:
                archive.writestr(PLAY_ENTRY, "duplicate binary XML")
        with self.assertRaisesRegex(ValueError, "exactly one .* entry"):
            self.verify("@xml/file_paths_play")
        self.run_sdk.assert_called_once()

    def test_wrong_missing_or_extra_roots_fail(self):
        for xml in (
            GITHUB_XML,
            PLAY_XML.replace("diagnostics_cache", "wrong_name"),
            PLAY_XML.replace('path="diagnostics/"', 'path="."'),
            PLAY_XML.replace("<external-files-path", "<files-path"),
            PLAY_XML.replace("</paths>", '<root-path name="all" path="." /></paths>'),
            PLAY_XML.replace("</paths>", '<cache-path name="diagnostics_cache" path="diagnostics/" /></paths>'),
            "<paths/>",
        ):
            with self.subTest(xml=xml), self.assertRaisesRegex(ValueError, "unexpected FileProvider roots"):
                self.verify("@xml/file_paths_play", xml=xml)
        with self.assertRaisesRegex(ValueError, "unexpected FileProvider roots"):
            self.verify("@xml/file_paths", play=False, xml=PLAY_XML)

    def test_bad_xml_structure_fails(self):
        for xml, message in (
            ("<paths>", "could not decode"),
            (PLAY_XML.replace("paths>", "root>"), "plain <paths> root"),
            (PLAY_XML.replace("<paths>", '<paths extra="true">'), "plain <paths> root"),
            (PLAY_XML.replace("/>", ' extra="true" />', 1), "unexpected FileProvider path element"),
            (PLAY_XML.replace("/>", "><nested /></external-files-path>", 1), "unexpected FileProvider path element"),
        ):
            with self.subTest(xml=xml), self.assertRaisesRegex(ValueError, message):
                self.verify("@xml/file_paths_play", xml=xml)

    def test_sdk_failures_are_reported_as_value_errors(self):
        self.run_sdk.side_effect = FileNotFoundError("missing aapt2")
        with self.assertRaisesRegex(ValueError, "missing aapt2"):
            verify_provider_paths(self.apk, "@xml/file_paths_play", play=True)
        self.run_sdk.side_effect = [
            subprocess.CompletedProcess([], 0, RESOURCE_DUMP, ""),
            subprocess.CalledProcessError(1, "apkanalyzer", stderr="bad binary XML"),
        ]
        with self.assertRaisesRegex(ValueError, "apkanalyzer exited with status 1: bad binary XML"):
            verify_provider_paths(self.apk, "@xml/file_paths_play", play=True)


if __name__ == "__main__":
    unittest.main()
