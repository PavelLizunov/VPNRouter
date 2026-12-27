import hashlib
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import unittest
from unittest.mock import MagicMock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from debian_version import debian_version
import prepare_release as release
import stamp_release_version as version

TAG = "v2.51.5-r3"
SHA = "a" * 40
RUN = {
    "id": 42, "run_attempt": 2, "head_sha": SHA, "head_branch": TAG,
    "path": ".github/workflows/test-windows-update.yml", "event": "workflow_dispatch",
    "status": "completed", "conclusion": "success",
}


class ReleasePreparationTests(unittest.TestCase):
    @unittest.skipUnless(shutil.which("dpkg"), "Debian package ordering requires dpkg")
    def test_apt_orders_installed_candidates_before_stable_and_next_patch(self):
        versions = ["2.53.2", "2.53.3-r2", "2.54.0-r4", "2.54.0-r5", "2.54.0-r10", "2.54.0",
                    "2.54.1-r1", "2.54.1-r2", "2.54.1"]
        packages = [debian_version(v) for v in versions]
        self.assertEqual(packages[:3], versions[:3])
        self.assertEqual(packages[-1], versions[-1])
        for installed, update in zip(packages, packages[1:]):
            with self.subTest(installed=installed, update=update):
                subprocess.run(["dpkg", "--compare-versions", installed, "lt", update], check=True)

    def test_stamp_verifies_tag_and_head_and_only_changes_the_version_line(self):
        with tempfile.TemporaryDirectory() as workspace:
            source = Path(workspace) / "AppVersion.cs"
            before = b'namespace VPNRouter.Core;\r\n    public static readonly string Version = "2.50.0";\r\n'
            source.write_bytes(before)
            with patch.object(version, "VERSION_SOURCE", source), \
                    patch.object(version.subprocess, "check_output", side_effect=[SHA, SHA]), \
                    patch.object(version.subprocess, "run") as fetch:
                version.stamp(TAG[1:], f"refs/tags/{TAG}", SHA)
            fetch.assert_called_once_with(["git", "fetch", "--no-tags", "origin", f"refs/tags/{TAG}"], check=True)
            self.assertEqual(source.read_bytes(), before.replace(b"2.50.0", TAG[1:].encode()))

    def test_stamp_refuses_tag_mismatch_before_fetch(self):
        with patch.object(version.subprocess, "run") as fetch:
            with self.assertRaisesRegex(ValueError, "exact workflow tag"):
                version.stamp(TAG[1:], "refs/heads/main", SHA)
        fetch.assert_not_called()

    def test_android_slots_and_version_code_boundaries(self):
        for valid in ("2.52.0-r1", "2.52.0-r98", "20.999.999-r98", "20.999.999"):
            with self.subTest(valid=valid):
                version.validate_version(valid)
        for invalid, reason in (
            ("2.52.0-r0", "1..98"), ("2.52.0-r01", "1..98"),
            ("2.52.0-r99", "1..98"), ("2.52.0-r100", "1..98"),
            ("2.1000.0", "0..999"), ("2.0.1000", "0..999"),
            ("21.0.0-r1", "versionCode"), ("21.0.0", "versionCode"),
        ):
            with self.subTest(invalid=invalid), patch.object(version.subprocess, "check_output") as git:
                with self.assertRaisesRegex(ValueError, re.escape(reason)):
                    version.stamp(invalid, f"refs/tags/v{invalid}", SHA)
                git.assert_not_called()

    def test_invalid_android_release_tags_never_reach_git_or_github(self):
        for tag, candidate in (
            ("v2.52.0-r99", None), ("v21.0.0-r1", None),
            ("v2.52.0", "v2.52.0-r99"), ("v21.0.0", "v21.0.0-r1"),
        ):
            with self.subTest(tag=tag, candidate=candidate), patch.object(release, "command") as command, \
                    patch.object(release, "create_draft") as create:
                with self.assertRaises(release.PreparationError):
                    release.prepare(tag, None, candidate)
                command.assert_not_called()
                create.assert_not_called()

    def test_stamp_refuses_moved_remote_tag_before_touching_version(self):
        with patch.object(version.subprocess, "check_output", side_effect=[SHA, "b" * 40]), \
                patch.object(version.subprocess, "run"), patch.object(version, "VERSION_SOURCE") as source:
            source.read_bytes.return_value = b'public static readonly string Version = "2.50.0";'
            with self.assertRaisesRegex(ValueError, "exact workflow commit"):
                version.stamp(TAG[1:], f"refs/tags/{TAG}", SHA)
        source.read_bytes.assert_not_called()

    def test_wrong_checkout_cannot_be_stamped_by_either_builder(self):
        for hosted in (True, False):
            with self.subTest(hosted=hosted), patch.object(version.subprocess, "run") as fetch, \
                    patch.object(version.subprocess, "check_output", side_effect=["b" * 40, SHA]), \
                    patch.object(version, "VERSION_SOURCE") as source:
                source.read_bytes.return_value = b'public static readonly string Version = "2.50.0";'
                with self.assertRaisesRegex(ValueError, "exact workflow commit"):
                    if hosted:
                        version.stamp(TAG[1:], f"refs/tags/{TAG}", SHA)
                    else:
                        version.stamp_checkout(TAG[1:], SHA)
                if not hosted:
                    fetch.assert_not_called()
                source.read_bytes.assert_not_called()
                source.write_bytes.assert_not_called()

    def test_incomplete_signing_configuration_stops_before_dispatch(self):
        with patch.object(release, "api", side_effect=[
            [{"secrets": [{"name": "SIGNPATH_API_TOKEN"}]}], [{"variables": []}],
        ]):
            with self.assertRaisesRegex(release.PreparationError, "partially configured"):
                release.signing_configured()

    def test_new_candidate_creates_the_draft_before_dispatching_the_first_job(self):
        draft = {"id": 1, "tag_name": TAG, "draft": True, "prerelease": True, "assets": []}
        stopped = RuntimeError("recorded first dispatch")
        with patch.object(release, "command", side_effect=[
            "https://github.com/PavelLizunov/VPNRouter", "https://github.com/PavelLizunov/VPNRouter",
            "", SHA,
        ]), patch.object(release, "tag_commit", return_value=None), \
                patch.object(release, "check_source"), patch.object(release, "find_release", return_value=None), \
                patch.object(release, "signing_configured", return_value=False), \
                patch.object(release, "create_draft", return_value=draft) as create, \
                patch.object(release, "launch_or_resume", side_effect=stopped) as dispatch:
            calls = unittest.mock.Mock()
            calls.attach_mock(create, "create")
            calls.attach_mock(dispatch, "dispatch")
            with self.assertRaisesRegex(RuntimeError, "recorded first dispatch"):
                release.prepare(TAG, None, None)
        self.assertEqual([event[0] for event in calls.mock_calls], ["create", "dispatch"])

    def test_resume_refuses_to_dispatch_over_partial_platform_upload(self):
        with patch.object(release, "api", return_value={"workflow_runs": []}), \
                patch.object(release, "dispatch") as dispatch:
            with self.assertRaisesRegex(release.PreparationError, "existing assets"):
                release.launch_or_resume("build-mac.yml", TAG, SHA, {}, staged={"a"}, expected={"a", "b"})
        dispatch.assert_not_called()

    def test_windows_resume_dispatches_packages_after_an_ordinary_updater_test(self):
        ordinary = dict(RUN, display_title=f"Windows updater test {TAG}")
        with patch.object(release, "api", return_value={"workflow_runs": [ordinary]}), \
                patch.object(release, "dispatch", return_value=43) as dispatch:
            self.assertEqual(release.launch_or_resume(release.UPDATE, TAG, SHA, {"release_artifacts": "true"}), 43)
        dispatch.assert_called_once_with(release.UPDATE, TAG, {"release_artifacts": "true"})

    def test_wait_refuses_wrong_workflow_or_run_source(self):
        for field, other in {
            "head_sha": "b" * 40, "head_branch": "main", "event": "push",
            "path": ".github/workflows/test.yml",
        }.items():
            with self.subTest(field=field), patch.object(release, "api", return_value=dict(RUN, **{field: other})):
                with self.assertRaisesRegex(release.PreparationError, "exact tag"):
                    release.wait_for_runs({release.UPDATE: 42}, TAG, SHA, deadline=release.monotonic() + 1)

    def test_wait_refuses_wrong_run_id_or_missing_attempt_identity(self):
        for changes in ({"id": 43}, {"run_attempt": None}, {"run_attempt": 0}, {"run_attempt": "2"}):
            with self.subTest(changes=changes), patch.object(release, "api", return_value=dict(RUN, **changes)):
                with self.assertRaisesRegex(release.PreparationError, "invalid workflow run or attempt"):
                    release.wait_for_runs({release.UPDATE: 42}, TAG, SHA, deadline=release.monotonic() + 1)

    def test_stable_source_uses_the_verified_candidate_commit(self):
        with patch.object(release, "api", side_effect=[{"commit": {"sha": "b" * 40}}, {"status": "ahead"}]), \
                patch.object(release, "find_release", return_value={"draft": False, "prerelease": True}), \
                patch.object(release, "tag_commit", return_value=SHA), \
                patch.object(release, "command") as command:
            release.check_source("v2.51.5", SHA, None, TAG)
        command.assert_called_once_with("git", "cat-file", "-e", f"{SHA}:.github/scripts/stamp_release_version.py")

    def test_legacy_candidate_tree_is_rejected_before_stable_preparation(self):
        missing_tool = subprocess.CalledProcessError(1, ["git", "cat-file"])
        with patch.object(release, "api", return_value={"commit": {"sha": SHA}}), \
                patch.object(release, "find_release", return_value={"draft": False, "prerelease": True}), \
                patch.object(release, "tag_commit", return_value=SHA), \
                patch.object(release, "command", side_effect=missing_tool):
            with self.assertRaisesRegex(release.PreparationError, "new candidate from main"):
                release.check_source("v2.51.5", SHA, None, TAG)

    def test_workflow_wait_can_resume_with_the_same_run_after_timeout(self):
        pending = dict(RUN, status="in_progress")
        with patch.object(release, "api", side_effect=[pending, RUN]), \
                patch.object(release, "monotonic", side_effect=[0, 1, 1, 2]), \
                patch.object(release, "sleep") as sleep:
            with self.assertRaisesRegex(release.PreparationError, "Rerun the same command"):
                release.wait_for_runs({release.UPDATE: 42}, TAG, SHA, deadline=1)
            result = release.wait_for_runs({release.UPDATE: 42}, TAG, SHA, deadline=10)
        self.assertEqual(result[release.UPDATE]["id"], 42)
        sleep.assert_called_once_with(0)

    def test_dispatch_reports_missing_run_identity_and_empty_response(self):
        with patch.object(release, "command", return_value=""):
            with self.assertRaisesRegex(release.PreparationError, "no usable JSON"):
                release.dispatch(release.UPDATE, TAG, {})
        with patch.object(release, "api", return_value={"html_url": "https://example.invalid/"}):
            with self.assertRaisesRegex(release.PreparationError, "did not return a workflow run ID"):
                release.dispatch(release.UPDATE, TAG, {})

    def test_windows_resume_uploads_only_missing_assets(self):
        check_downloads = unittest.mock.Mock()
        existing = {"id": 1, "name": "present", "state": "uploaded", "size": 1, "digest": "sha256:same"}
        draft = {"tag_name": TAG, "draft": True, "prerelease": True, "assets": [existing]}
        digests = {"present": "sha256:same", "missing": "sha256:other"}
        with patch.object(release, "gh") as gh, \
                patch.object(release, "signing_configured", return_value=False), \
                patch.object(release, "tag_commit", return_value=SHA), \
                patch.object(release, "api", side_effect=[RUN, draft]):
            release.stage_windows(RUN, TAG, SHA, 1, "work", digests, check_downloads)
        check_downloads.assert_called_once_with()
        gh.assert_called_once_with("release", "upload", TAG, str(Path("work") / "missing"),
                                   timeout=release.TRANSFER_TIMEOUT)

    def test_enabling_signing_during_build_blocks_unsigned_upload(self):
        with patch.object(release, "gh") as gh, \
                patch.object(release, "signing_configured", return_value=True):
            with self.assertRaisesRegex(release.PreparationError, "Signing policy"):
                release.stage_windows(RUN, TAG, SHA, 1, "work", {}, lambda: None)
        gh.assert_not_called()

    def test_windows_artifact_must_match_the_exact_inventory_and_sidecar(self):
        with tempfile.TemporaryDirectory() as workspace:
            directory = Path(workspace)
            binaries = release.windows_binaries(TAG)
            for name in binaries:
                (directory / name).write_bytes(b"binary")
                good = hashlib.sha256(b"binary").hexdigest()
                (directory / f"{name}.sha256").write_text(f"{good}  {name}")
            self.assertEqual(len(release.verify_artifact_files(directory, binaries, "windows")), 6)
            (directory / "extra").touch()
            with self.assertRaisesRegex(release.PreparationError, "exact expected assets"):
                release.verify_artifact_files(directory, binaries, "windows")
            (directory / "extra").unlink()
            (directory / f"{name}.sha256").write_text(f"{good}  other.exe")
            with self.assertRaisesRegex(release.PreparationError, "checksum or sidecar"):
                release.verify_artifact_files(directory, binaries, "windows")

    def test_platform_assets_must_match_the_artifact_from_the_completed_attempt(self):
        workflow = "build-android.yml"
        prefix, suffixes = release.PLATFORM_BUILDS[workflow]
        binary = f"VPNRouter-{TAG}{suffixes[0]}"
        run = dict(RUN, id=71, run_attempt=4)
        digests = {binary: "sha256:apk", binary + ".sha256": "sha256:sidecar"}
        assets = {name: {"digest": value} for name, value in digests.items()}
        with patch.object(subprocess, "Popen") as start, \
                patch.object(release, "verify_artifact_files", return_value=digests) as verify:
            start.return_value.__enter__.return_value.wait.return_value = 0
            verified = release.platform_digests(workflow, run, TAG, lambda: None)
            release.require_matching_assets(verified, assets)
            directory = start.call_args.args[0][7]
            self.assertEqual(start.call_count, 1)
            self.assertEqual(start.call_args.args[0], ("gh", "run", "download", "71", "--name", f"{prefix}-{TAG}-4",
                                                      "--dir", directory, "--repo", release.REPO))
            verify.assert_called_once_with(Path(directory), (binary,), f"{prefix}-{TAG}-4")
            # Another internally consistent APK and sidecar cannot replace the bytes from this run.
            assets[binary]["digest"] = "sha256:substitute"
            with self.assertRaisesRegex(release.PreparationError, "differs from the verified workflow artifact"):
                release.require_matching_assets(verified, assets)
            assets.pop(binary)
            with self.assertRaisesRegex(release.PreparationError, "differs from the verified workflow artifact"):
                release.require_matching_assets(verified, assets)

    def test_inventory_comparison_ignores_download_counts_but_detects_replacement(self):
        asset = {"id": 1, "state": "uploaded", "size": 100, "digest": "sha256:one",
                 "updated_at": "2026-12-10T01:00:00Z", "download_count": 0}
        before = release.inventory_identity({"asset": asset})
        self.assertEqual(before, release.inventory_identity({"asset": dict(asset, download_count=1)}))
        self.assertNotEqual(before, release.inventory_identity({"asset": dict(asset, digest="sha256:two")}))
        self.assertNotEqual(before, release.inventory_identity({"asset": dict(asset, updated_at="2026-12-10T02:00:00Z")}))

    def test_hosted_windows_artifact_name_and_inventory_match_staging_consumer(self):
        workflow = (release.ROOT / ".github/workflows/test-windows-update.yml").read_text()
        artifact = workflow.split("name: Retain tested Windows release packages", 1)[1]
        artifact = artifact.split("name: Capture logs as artifact", 1)[0]
        self.assertIn("name: windows-release-${{ github.ref_name }}-${{ github.run_attempt }}", artifact)
        names = {line.strip().replace("${{ steps.ver.outputs.version }}", TAG[1:])
                 for line in artifact.splitlines() if line.strip().startswith("VPNRouter-")}
        self.assertEqual(names, release.with_sidecars(release.windows_binaries(TAG)))

    def test_cli_and_integrity_workflow_use_the_same_eighteen_assets(self):
        source = (release.ROOT / ".github/workflows/verify-release-integrity.yml").read_text()
        checked = {name.replace("${EXPECTED_VERSION}", TAG[1:]) for name in re.findall(r'"(VPNRouter-[^"]+)"', source)
                   if "${EXPECTED_VERSION}" in name}
        built = release.with_sidecars(release.windows_binaries(TAG))
        for _, suffixes in release.PLATFORM_BUILDS.values():
            built |= release.with_sidecars(f"VPNRouter-{TAG}{suffix}" for suffix in suffixes)
        self.assertEqual(len(checked), 18)
        self.assertEqual(checked, built)

    def test_platform_producers_name_artifacts_for_the_run_attempt(self):
        for workflow, (prefix, _) in release.PLATFORM_BUILDS.items():
            with self.subTest(workflow=workflow):
                source = (release.ROOT / ".github/workflows" / workflow).read_text()
                self.assertIn(f"name: {prefix}-v${{{{ steps.version.outputs.version }}}}-${{{{ github.run_attempt }}}}", source)

    def test_release_preparation_runs_android_leak_gate_on_legacy_and_modern_emulators(self):
        self.assertEqual(release.ANDROID_LEAK, "android-leak-test.yml")
        prep_source = (release.ROOT / ".github/scripts/prepare_release.py").read_text()
        self.assertIn("runs[ANDROID_LEAK] = launch_or_resume(ANDROID_LEAK, tag, sha, {})", prep_source)
        leak_workflow = (release.ROOT / ".github/workflows" / release.ANDROID_LEAK).read_text()
        self.assertIn("workflow_dispatch:", leak_workflow)
        self.assertIn("api-level: 28", leak_workflow)
        self.assertIn("api-level: 34", leak_workflow)
        self.assertIn("run_leak_test.py", leak_workflow)


class DraftPreparationTests(unittest.TestCase):
    """Exercise preparation with real temporary files and no remote writes."""

    def setUp(self):
        workflows = (*release.PLATFORM_BUILDS, "test.yml", release.ANDROID_LEAK,
                     release.UPDATE, release.SIGN, release.INTEGRITY)
        self.runs = {name: dict(RUN, id=i, path=f".github/workflows/{name}")
                     for i, name in enumerate(workflows, 1)}
        self.runs["build-mac.yml"]["display_title"] = f"Hosted macOS {TAG}"
        self.latest = self.enterContext(patch.object(release, "latest_run", return_value=self.runs["build-mac.yml"]))
        self.binaries = {f"{prefix}-{TAG}-2": [f"VPNRouter-{TAG}{suffix}" for suffix in suffixes]
                         for prefix, suffixes in release.PLATFORM_BUILDS.values()}
        self.binaries[f"windows-release-{TAG}-2"] = release.windows_binaries(TAG)
        self.files = {}
        for group in self.binaries.values():
            for name in group:
                self.files[name] = name.encode()
                self.files[name + ".sha256"] = hashlib.sha256(self.files[name]).hexdigest().encode()
        self.assets = {name: dict(name=name, id=i, size=len(data), state="uploaded", updated_at="now",
                                  digest="sha256:" + hashlib.sha256(data).hexdigest())
                       for i, (name, data) in enumerate(self.files.items(), 1)}
        self.draft = dict(id=1, tag_name=TAG, draft=True, prerelease=True, assets=[])
        self.windows = release.with_sidecars(release.windows_binaries(TAG))
        self.staged = self.assets.keys() - self.windows
        remote = f"https://github.com/{release.REPO}"
        self.enterContext(patch.object(release, "command", side_effect=[remote, remote, "", SHA]))
        self.enterContext(patch.object(release, "tag_commit", return_value=SHA))
        self.enterContext(patch.object(release, "check_source"))
        self.enterContext(patch.object(release, "find_release", return_value=self.draft))
        self.signing = self.enterContext(patch.object(release, "signing_configured", return_value=False))
        self.enterContext(patch.object(release, "launch_or_resume",
                                       side_effect=lambda name, *a, **kw: self.runs[name]["id"]))
        self.dispatch = self.enterContext(patch.object(release, "dispatch",
                                                       return_value=self.runs[release.INTEGRITY]["id"]))
        self.api = self.enterContext(patch.object(release, "api", side_effect=self.get))
        self.gh = self.enterContext(patch.object(release, "gh", side_effect=self.upload))
        self.start = self.enterContext(patch.object(subprocess, "Popen", side_effect=self.download))
        self.sleep = self.enterContext(patch.object(release, "sleep", side_effect=AssertionError("unexpected wait")))
        self.addCleanup(self.check_cleanup)

    def get(self, path):
        self.assertIs(threading.current_thread(), threading.main_thread())
        if path == "releases/1":
            return dict(self.draft, assets=[dict(self.assets[name]) for name in self.staged])
        return next(dict(run) for run in self.runs.values() if path == f"actions/runs/{run['id']}")

    def upload(self, *args, timeout):
        self.assertEqual(args[:3], ("release", "upload", TAG))
        self.assertIs(threading.current_thread(), threading.main_thread())
        self.assertEqual({Path(file).name for file in args[3:]}, self.windows - self.staged)
        self.staged.update(self.windows)

    def download(self, args, **kwargs):
        self.assertEqual(args[:3], ("gh", "run", "download"))
        for name in release.with_sidecars(self.binaries[args[5]]):
            (Path(args[7]) / name).write_bytes(self.files[name])
        child = MagicMock()
        child.__enter__.return_value = child
        child.wait.return_value = child.poll.return_value = 0
        return child

    def check_cleanup(self):
        dirs = [c.args[0][7] for c in self.start.call_args_list]
        self.assertEqual(len(set(dirs)), len(dirs))
        self.assertFalse(any(Path(directory).exists() for directory in dirs))

    def test_platform_reads_overlap_while_tests_are_pending_and_integrity_waits_for_every_file(self):
        barrier = threading.Barrier(3, timeout=5)
        pending = [self.runs[name] for name in ("test.yml", release.UPDATE, "build-android.yml")]
        for run in pending:
            run["status"] = "in_progress"

        def transfer(args, **kwargs):
            if args[5].startswith(("macos-", "linux-")):
                barrier.wait()
            return self.download(args, **kwargs)

        def finish_tests(_):
            self.gh.assert_not_called()
            self.dispatch.assert_not_called()
            barrier.wait()
            for run in pending:
                run["status"] = "completed"

        self.start.side_effect = transfer
        self.sleep.side_effect = finish_tests
        release.prepare(TAG, None, None)
        self.assertCountEqual([c.args[0][5] for c in self.start.call_args_list], self.binaries)
        self.assertEqual(len(self.staged), 18)
        self.dispatch.assert_called_once_with(release.INTEGRITY, TAG, {"tag": TAG, "auto_draft_on_failure": "false"})

    def test_resumed_private_mac_artifact_must_still_match_its_original_draft_receipt(self):
        mac = release.mac_builder
        hashes = {name: asset["digest"] for name, asset in self.assets.items()}
        other = mac.receipt(TAG, SHA, self.draft["id"] + 1, hashes)
        self.runs[mac.WORKFLOW]["display_title"] = f"Mac mini {TAG} {other}"
        with self.assertRaisesRegex(release.PreparationError, "Mac build receipt"):
            release.prepare(TAG, None, None)
        self.dispatch.assert_not_called()

    def test_later_mac_dispatch_with_a_different_id_invalidates_success(self):
        self.latest.return_value = dict(self.runs["build-mac.yml"], id=1100)
        with self.assertRaisesRegex(release.PreparationError, "different macOS workflow"):
            release.prepare(TAG, None, None)
        self.dispatch.assert_called_once()

    def test_invalid_background_checksum_stops_before_integrity(self):
        self.files[f"VPNRouter-{TAG}-mac.zip"] = b"corrupt"
        with self.assertRaisesRegex(release.PreparationError, "checksum"):
            release.prepare(TAG, None, None)
        self.dispatch.assert_not_called()

    def test_failed_download_blocks_integrity_even_if_all_files_were_extracted(self):
        def fail_download(args, **kwargs):
            child = self.download(args, **kwargs)
            if args[5].startswith("android-build-"):
                child.wait.return_value = child.poll.return_value = 1
            return child

        self.start.side_effect = fail_download
        with self.assertRaises(subprocess.CalledProcessError):
            release.prepare(TAG, None, None)
        self.dispatch.assert_not_called()

    def test_late_platform_replacement_blocks_integrity(self):
        def replace_after_upload(*args, **kwargs):
            self.upload(*args, **kwargs)
            self.assets[f"VPNRouter-{TAG}-mac.zip"]["digest"] = "sha256:substitute"

        self.gh.side_effect = replace_after_upload
        with self.assertRaisesRegex(release.PreparationError, "differs from the verified workflow artifact"):
            release.prepare(TAG, None, None)
        self.dispatch.assert_not_called()

    def test_another_attempt_of_an_early_success_blocks_integrity(self):
        run = self.runs["build-android.yml"]

        def rerun(path):
            response = self.get(path)
            if path == f"actions/runs/{run['id']}":
                run["run_attempt"] += 1
            return response

        self.api.side_effect = rerun
        with self.assertRaisesRegex(release.PreparationError, "attempt changed"):
            release.prepare(TAG, None, None)
        self.dispatch.assert_not_called()

    def test_failed_retry_during_integrity_prevents_reporting_a_ready_draft(self):
        def retry(path):
            if path == f"actions/runs/{self.runs[release.INTEGRITY]['id']}":
                self.runs["test.yml"].update(run_attempt=3, conclusion="failure")
            return self.get(path)

        self.api.side_effect = retry
        with self.assertRaisesRegex(release.PreparationError, "test.yml .*failure"):
            release.prepare(TAG, None, None)
        self.dispatch.assert_called_once()

    def test_windows_rerun_during_download_prevents_stale_upload(self):
        def retry(args, **kwargs):
            if args[5].startswith("windows-release-"):
                self.runs[release.UPDATE]["run_attempt"] += 1
            return self.download(args, **kwargs)

        self.start.side_effect = retry
        with self.assertRaisesRegex(release.PreparationError, "attempt changed"):
            release.prepare(TAG, None, None)
        self.gh.assert_not_called()
        self.dispatch.assert_not_called()

    def test_failed_workflow_stops_windows_and_platform_downloads_before_upload(self):
        started = threading.Barrier(3, timeout=5)
        cancelled = threading.Event()
        self.enterContext(patch.object(release, "Event", return_value=cancelled))
        for name, run in self.runs.items():
            if name not in ("build-mac.yml", release.UPDATE):
                run["status"] = "in_progress"
        children = []

        def stall(args, **kwargs):
            child = MagicMock()
            children.append(child)
            child.__enter__.return_value = child
            child.poll.return_value = None

            def downloading(timeout=None):
                if timeout is None:
                    return -1
                started.wait()
                if not cancelled.wait(5):
                    child.poll.return_value = 1
                    return 1
                raise subprocess.TimeoutExpired("gh", timeout)

            child.wait.side_effect = downloading
            return child

        def fail_test(_):
            started.wait()
            self.runs["test.yml"].update(status="completed", conclusion="failure")

        self.start.side_effect = stall
        self.sleep.side_effect = fail_test
        with self.assertRaisesRegex(release.PreparationError, "test.yml .*failure"):
            release.prepare(TAG, None, None)
        for start in self.start.call_args_list:
            for key in ("TMPDIR", "TMP", "TEMP"):
                self.assertEqual(start.kwargs["env"].get(key), start.args[0][7])
        self.assertEqual(len(children), 2)
        for child in children:
            child.kill.assert_called_once_with()
            child.wait.assert_called_with()
            child.__exit__.assert_called_once()
        self.gh.assert_not_called()
        self.dispatch.assert_not_called()

    def test_failed_test_in_same_poll_prevents_transfers(self):
        self.runs[release.ANDROID_LEAK]["conclusion"] = "failure"
        with self.assertRaisesRegex(release.PreparationError, "failure"):
            release.prepare(TAG, None, None)
        self.gh.assert_not_called()
        self.assertFalse(self.start.called)
        self.dispatch.assert_not_called()

    def test_signed_preparation_never_stages_unsigned_windows_or_dispatches_integrity(self):
        self.signing.return_value = True
        with self.assertRaisesRegex(release.PreparationError, "installer requires"):
            release.prepare(TAG, None, None)
        self.gh.assert_not_called()
        self.assertEqual(self.start.call_count, 3)
        self.assertFalse(self.staged & self.windows)
        self.dispatch.assert_not_called()


if __name__ == "__main__":
    unittest.main()
