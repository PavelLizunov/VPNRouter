"""Exercise both sides of macOS staging without invoking a worker or GitHub."""

from contextlib import ExitStack, nullcontext
import hashlib
import json
import os
from io import BytesIO
from pathlib import Path
import plistlib
import stat
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock, patch
from zipfile import ZipFile, ZipInfo

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import mac_builder as mac
import prepare_release as release
import verify_mac_import as verifier

TAG = "v2.54.1-r2"
SHA = "1" * 40
DRAFT = dict(id=12, tag_name=TAG, draft=True, prerelease=True, assets=[])


def regular(name):
    file = ZipInfo(name)
    file.external_attr = (stat.S_IFREG | 0o755) << 16
    return file


class MacReleaseTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(self.enterContext(TemporaryDirectory()))
        self.enterContext(patch.dict(os.environ, XDG_STATE_HOME=str(self.root)))
        self.received = self.root / "received"
        self.received.mkdir()
        dmg, package = mac.binaries(TAG)
        plist = dict(CFBundleIdentifier="com.vpnrouter.app", CFBundleVersion=TAG[1:],
                     CFBundleShortVersionString=TAG[1:])
        buffer = BytesIO()
        with ZipFile(buffer, "w") as archive:
            archive.writestr(regular("VPNRouter.app/Contents/Info.plist"), plistlib.dumps(plist))
            for binary in ["VPNRouter.App", "vpnrouter-privileged", "sing-box"]:
                archive.writestr(regular("VPNRouter.app/Contents/MacOS/" + binary), b"executable")
        self.files = {package: buffer.getvalue(), dmg: b"disk"}
        self.refresh()

    def refresh(self):
        for name in mac.binaries(TAG):
            self.files[name + ".sha256"] = (hashlib.sha256(self.files[name]).hexdigest() + "  " + name).encode()
        self.digests = {name: "sha256:" + hashlib.sha256(data).hexdigest() for name, data in self.files.items()}
        self.assets = [dict(name=name, id=i, digest=self.digests[name], state="uploaded", size=len(data))
                       for i, (name, data) in enumerate(self.files.items(), 1)]

    def transfer(self, change=lambda item: item):
        data = BytesIO()
        with ZipFile(data, "w") as archive:
            for name, content in self.files.items():
                archive.writestr(change(regular(name)), content)
        mac.receive(data, self.received, TAG)

    def verify(self, receipt):
        def download(args, *, stdout, **kwargs):
            index = int(args[-1].split("/")[-1])
            stdout.write(self.files[self.assets[index - 1]["name"]])

        with patch.object(verifier, "api", return_value=dict(DRAFT, assets=self.assets)), \
                patch.object(verifier, "tag_commit", return_value=SHA), \
                patch.object(verifier.subprocess, "run", side_effect=download):
            verifier.verify(TAG, SHA, receipt, self.received)

    def test_controller_and_github_agree_on_the_exact_four_files(self):
        self.transfer()
        mac.inspect_bundle(self.received, TAG)
        hashes = release.verify_artifact_files(self.received, mac.binaries(TAG), "mini")
        self.assertEqual(hashes, self.digests)
        self.received = self.root / "hosted"
        self.received.mkdir()
        self.verify(mac.receipt(TAG, SHA, DRAFT["id"], hashes))

    def test_replacement_with_new_matching_sidecars_does_not_match_controller_receipt(self):
        original = mac.receipt(TAG, SHA, DRAFT["id"], self.digests)
        self.files[mac.binaries(TAG)[0]] = b"other"
        self.refresh()
        with self.assertRaisesRegex(release.PreparationError, "differ from the Mac mini"):
            self.verify(original)

    def test_same_files_cannot_be_used_with_another_commit_or_draft(self):
        real = mac.receipt(TAG, SHA, 12, self.digests)
        self.assertNotEqual(real, mac.receipt(TAG, SHA, 13, self.digests))
        with self.assertRaisesRegex(release.PreparationError, "differ from the Mac mini"):
            self.verify(mac.receipt(TAG, "9" * 40, 12, self.digests))

    def test_rejects_packaged_application_with_wrong_version(self):
        self.transfer()
        other = "v2.54.1-r1"
        (self.received / mac.binaries(TAG)[1]).rename(self.received / mac.binaries(other)[1])
        with self.assertRaisesRegex(ValueError, "version"):
            mac.inspect_bundle(self.received, other)

    def test_transfer_refuses_a_link_and_parent_paths(self):
        def link(item):
            item.external_attr = stat.S_IFLNK << 16
            return item

        with self.assertRaisesRegex(ValueError, "entry"):
            self.transfer(link)
        with self.assertRaisesRegex(ValueError, "inventory"):
            self.transfer(lambda item: regular("../" + item.filename))
        self.assertFalse(list(self.received.iterdir()))
        self.assertFalse((self.root / mac.binaries(TAG)[0]).exists())

    def start(self, result, *, draft=DRAFT, previous=None):
        self.gh = self.enterContext(patch.object(release, "gh"))
        self.dispatch = self.enterContext(patch.object(release, "dispatch", return_value=51))
        self.command = self.enterContext(patch.object(release, "command", return_value=release.REPO.split("/")[0]))
        self.enterContext(patch.object(release, "tag_commit", return_value=SHA))
        self.api = self.enterContext(patch.object(release, "api", return_value=draft))
        self.enterContext(patch.object(release, "latest_run", return_value=previous))
        self.enterContext(patch.object(mac, "build", return_value=nullcontext(Mock(side_effect=result))))
        stage = release.start_mini_build(self.enterContext(ExitStack()), TAG, SHA, 12, set(self.files))
        return lambda: stage(lambda: None)

    def test_failed_hosted_gate_in_same_poll_prevents_mac_staging(self):
        stage = Mock(return_value=100)
        runs = {mac.WORKFLOW: stage, "test.yml": 1}
        failed = release.PreparationError("test failure")
        with patch.object(release, "completed_run", side_effect=failed), self.assertRaisesRegex(
                release.PreparationError, "test failure"):
            release.wait_for_runs(runs, TAG, SHA, deadline=release.monotonic() + 60)
        stage.assert_not_called()

    def test_only_explicit_unavailability_dispatches_hosted_build(self):
        poll = self.start([None, False])
        self.assertIsNone(poll())
        self.dispatch.assert_not_called()
        self.assertEqual(poll(), 51)
        self.gh.assert_not_called()
        self.dispatch.assert_called_once_with(mac.WORKFLOW, TAG, {"version": TAG[1:], "upload_to_release": "true"})

    def test_ssh_identity_change_is_not_unavailability(self):
        failure = subprocess.CompletedProcess([], 255, "", "Host key verification failed.")
        with patch.object(mac.subprocess, "run", return_value=failure):
            with self.assertRaisesRegex(ValueError, "identity"):
                mac.reachable()
            failure.stderr = "ssh: connect to host worker port 22: Connection timed out"
            self.assertFalse(mac.reachable())
            failure.stderr = "Connection timed out during banner exchange\nConnection to worker port 22 timed out"
            self.assertFalse(mac.reachable())
        with patch.object(mac.subprocess, "run", side_effect=subprocess.TimeoutExpired("ssh", 30)):
            self.assertFalse(mac.reachable())

    def test_failed_or_ambiguous_worker_never_triggers_another_builder(self):
        with self.assertRaisesRegex(ValueError, "transfer failed"):
            self.start([ValueError("transfer failed")])()
        self.gh.assert_not_called()
        self.dispatch.assert_not_called()

    def test_checks_before_upload_and_rejects_conflicting_runs_or_partial_staging(self):
        self.transfer()
        for kwargs in ({"draft": dict(DRAFT, assets=self.assets[:1])}, {"previous": {"id": 33}},
                       {"draft": dict(DRAFT, draft=False)}, {"draft": dict(DRAFT, id=19)}):
            with self.subTest(case=kwargs), self.assertRaises(release.PreparationError):
                self.start([self.received], **kwargs)()
            self.gh.assert_not_called()
            self.dispatch.assert_not_called()

    def test_private_staging_sends_only_the_local_manifest_and_exact_files(self):
        self.transfer()
        poll = self.start([self.received])
        self.api.side_effect = [DRAFT, DRAFT, dict(DRAFT, assets=self.assets)]
        self.assertEqual(poll(), 51)
        self.assertEqual([call.args[6] for call in self.command.call_args_list[1:]], [
            f"https://uploads.github.com/repos/{release.REPO}/releases/12/assets?name={n}" for n in sorted(self.files)])
        self.assertFalse(list((self.root / "vpnrouter-mac").iterdir()))
        self.dispatch.assert_called_once_with(mac.WORKFLOW, TAG, {
            "version": TAG[1:], "upload_to_release": "false",
            "mini_receipt": mac.receipt(TAG, SHA, 12, self.digests),
        })

    def test_failed_upload_leaves_staging_for_inspection(self):
        self.transfer()
        poll = self.start([self.received])
        self.command.side_effect = [None, subprocess.CalledProcessError(1, "gh")]
        with self.assertRaises(subprocess.CalledProcessError):
            poll()
        self.dispatch.assert_not_called()
        self.assertEqual(self.command.call_count, 3)  # identity and two upload attempts
        saved, = (self.root / "vpnrouter-mac").iterdir()
        for name, data in self.files.items():
            self.assertEqual((saved / "files" / name).read_bytes(), data)
        original = json.loads((saved / "receipt.json").read_text())
        self.command.reset_mock(side_effect=True)
        self.api.side_effect = [dict(DRAFT, assets=self.assets[:1]), dict(DRAFT, assets=self.assets)]
        release.upload_mac_files(saved / "files", TAG, SHA, 12, original["receipt"], lambda: None)
        self.assertEqual(self.command.call_count, 3)
        self.assertNotIn(self.assets[0]["name"], [c.args[6].split("=")[-1] for c in self.command.call_args_list])

    def test_draft_replacement_after_upload_stops_before_dispatch(self):
        self.transfer()
        poll = self.start([self.received])
        self.api.side_effect = [DRAFT, DRAFT, dict(DRAFT, id=99, assets=self.assets)]
        with self.assertRaisesRegex(release.PreparationError, "ID changed"):
            poll()
        self.dispatch.assert_not_called()

    def test_visibility_lag_never_repeats_creation_or_retries_a_conflict(self):
        for reads, waits in (([None, None, DRAFT], 2), ([dict(DRAFT, draft=False)], 0), ([None] * 5, 4)):
            with self.subTest(waits=waits), patch.object(release, "gh") as create, \
                    patch.object(release, "find_release", side_effect=reads), patch.object(release, "sleep") as sleep, \
                    patch.object(release, "tag_commit", return_value=SHA):
                if reads[-1] == DRAFT:
                    self.assertEqual(release.create_draft(TAG, SHA, Path(__file__), SHA, None), DRAFT)
                else:
                    with self.assertRaises(release.PreparationError):
                        release.create_draft(TAG, SHA, Path(__file__), SHA, None)
                create.assert_called_once()
                self.assertEqual(sleep.call_count, waits)
