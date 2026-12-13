import base64
from contextlib import redirect_stdout
import hashlib
import io
import json
import os
from pathlib import Path
import sys
import tarfile
import tempfile
import unittest
from unittest.mock import patch
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import corp_release as corp
import prepare_release as release
import resolve_corp_source as hosted

TAG = "v2.53.0-r1"
STANDARD = "a" * 40
BUSINESS = "b" * 40
NEWER = "c" * 40
RUN = {"id": 42, "run_attempt": 3}
DRAFT = {"id": 7, "tag_name": TAG, "draft": True, "prerelease": True, "assets": []}


def pair(root, rid, *, wrong=False, private=False):
    root.mkdir(exist_ok=True)
    binary = root / corp.binaries(TAG)[rid]
    prefix = corp.LAYOUT[rid][1] + "/"
    extension = ".exe" if rid == "win-x64" else ""
    files = {prefix + name: b"fixture" for name in ("VPNRouter.App" + extension, "sing-box" + extension,
                                                    "VPNRouter.Core.dll", "VPNRouter.App.dll")}
    receipt = dict(schema=1, version="1.0.0" if wrong else TAG[1:], architecture=rid, edition="Business",
                   provisioning="external")
    files[prefix + "vpnrouter-business-update.json"] = json.dumps(receipt).encode()
    if private:
        files[prefix + "provisioning/business.json"] = b"unwanted"
    if rid == "osx-arm64":
        files[prefix + "vpnrouter-privileged"] = b"fixture"
    if rid == "linux-x64":
        files["support/vpnrouter-super-strict"] = b"fixture"
        with tarfile.open(binary, "w:gz") as archive:
            for name, data in files.items():
                info = tarfile.TarInfo(name)
                info.size = len(data)
                archive.addfile(info, io.BytesIO(data))
    else:
        with zipfile.ZipFile(binary, "w") as archive:
            for name, data in files.items():
                archive.writestr(name, data)
    sidecar = root / (binary.name + ".sha256")
    sidecar.write_text(f"{release.digest(binary)}  {binary.name}\n")
    return binary


class CorpReleaseTests(unittest.TestCase):
    def test_hosted_resolver_requires_a_tag_and_rechecks_its_binding(self):
        with tempfile.TemporaryDirectory() as root, patch.object(hosted, "resolve", return_value=BUSINESS) as resolve:
            output = Path(root) / "output"
            env = dict(GITHUB_REF_NAME=TAG, GITHUB_REF_TYPE="branch", GITHUB_REPOSITORY=release.REPO,
                       GITHUB_OUTPUT=str(output), GITHUB_SHA=STANDARD)
            with patch.dict(os.environ, env, clear=True), self.assertRaises(SystemExit):
                hosted.main()
            resolve.assert_not_called()
            env["GITHUB_REF_TYPE"] = "tag"
            with patch.dict(os.environ, dict(env, EXPECTED_CORP=NEWER), clear=True), self.assertRaises(SystemExit):
                hosted.main()
            self.assertFalse(output.exists())
            with patch.dict(os.environ, env, clear=True), redirect_stdout(io.StringIO()):
                hosted.main()
            self.assertEqual(output.read_text(), f"commit={BUSINESS}\nversion={TAG[1:]}\n")

    def test_stable_refuses_an_incomplete_published_candidate(self):
        candidate = dict(DRAFT, draft=False, assets=[])
        with patch.object(release, "api", return_value={"commit": {"sha": STANDARD}}), \
                patch.object(release, "find_release", return_value=candidate), \
                patch.object(release, "tag_commit", return_value=STANDARD), patch.object(release, "command"):
            with self.assertRaisesRegex(release.PreparationError, "complete coordinated"):
                release.check_source("v2.53.0", STANDARD, None, TAG)

    def test_workflow_checks_out_the_pin_and_retains_an_artifact_per_platform_attempt(self):
        workflow = (release.ROOT / ".github/workflows" / corp.WORKFLOW).read_text()
        self.assertIn("contents: read", workflow)
        self.assertNotIn("secrets.", workflow)
        self.assertIn("ref: ${{ env.SOURCE }}", workflow)
        self.assertIn("SOURCE: ${{ needs.source.outputs.commit }}", workflow)
        self.assertIn("name: corp-${{ matrix.rid }}-${{ github.ref_name }}-${{ env.SOURCE }}-${{ github.run_attempt }}", workflow)
        for rid in corp.LAYOUT:
            self.assertEqual(workflow.count("rid: " + rid), 1)

    def test_tag_requires_one_binding_and_an_exact_standard_commit(self):
        obj = {"message": corp.annotation(TAG, BUSINESS), "tag": TAG, "object": {"sha": STANDARD, "type": "commit"}}

        def verify(record):
            with patch.object(release, "api", side_effect=[{"object": {"type": "tag", "sha": "ref"}}, record]):
                return corp.pinned_commit(release.api, TAG, STANDARD)

        self.assertEqual(verify(obj), BUSINESS)
        for change in ({"message": "legacy"}, {"message": obj["message"] + "\nBusiness-Commit: " + NEWER},
                       {"object": {"sha": NEWER, "type": "commit"}}, {"tag": TAG + "2"}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                verify(dict(obj, **change))

    def test_fresh_candidate_uses_head_but_retry_and_promotion_preserve_the_pair(self):
        def api(path):
            if path == "branches/business":
                return {"commit": {"sha": NEWER}}
            if path == f"compare/{BUSINESS}...{NEWER}":
                return {"status": "ahead"}
            self.assertIn(path, [f"contents/tools/build-corp.py?ref={sha}" for sha in (BUSINESS, NEWER)])
            return {"type": "file", "encoding": "base64", "content": base64.b64encode(b"example")}

        with patch.object(corp, "check_pins") as pins, patch.object(corp, "pinned_commit", return_value=BUSINESS):
            self.assertEqual(corp.resolve(api, TAG, STANDARD, False), NEWER)
            self.assertEqual(corp.resolve(api, TAG, STANDARD, True), BUSINESS)
            self.assertEqual(corp.resolve(api, "v2.53.0", STANDARD, False, TAG), BUSINESS)
            self.assertEqual(pins.call_count, 3)
        with patch.object(corp, "pinned_commit", side_effect=[BUSINESS, NEWER]), self.assertRaisesRegex(
                ValueError, "commits differ"):
            corp.resolve(api, "v2.53.0", STANDARD, True, TAG)
        with patch.object(corp, "pinned_commit", return_value=BUSINESS), self.assertRaisesRegex(
                ValueError, "outside accepted"):
            corp.resolve(lambda path: api(path) if path == "branches/business" else {"status": "diverged"},
                         TAG, STANDARD, True)

    def test_native_pins_reject_single_platform_drift_and_do_not_execute_the_builder(self):
        targets = {
            "win-x64": ("win32", "windows-amd64", "fcc976802f0be5cbcd2f3898d6c324f01811ad2bb5a9ba9240aeb2f4e4f8883b"),
            "linux-x64": ("linux", "linux-amd64", "d806b49984a2e889a067cfc586bc3fdbcfbbc1a4811209c6872ce769c20f5a67"),
            "osx-arm64": ("darwin", "darwin-universal", "07dea36abba57ad1f3ffb5f422b33b8b39f0bf3a956fe56cb6e3063c1f77c938"),
        }
        source = f'CORE = "1.14.7-vpnctl.1"\nTARGETS = {targets!r}\nraise AssertionError()'
        corp.check_pins(source)
        for rid, (_, _, sha) in targets.items():
            with self.subTest(rid=rid), self.assertRaisesRegex(ValueError, rid):
                corp.check_pins(source.replace(sha, "0" * 64))

    def test_packages_reject_wrong_identity_or_private_files_even_with_correct_hash(self):
        for rid in corp.LAYOUT:
            for invalid in ({"wrong": True}, {"private": True}):
                with self.subTest(rid=rid, invalid=invalid), tempfile.TemporaryDirectory() as root:
                    binary = pair(Path(root), rid, **invalid)
                    release.verify_artifact_files(Path(root), (binary.name,), "fixture")
                    with self.assertRaises(ValueError):
                        corp.inspect_package(binary, TAG)

    def test_stage_downloads_the_exact_three_attempts_before_any_upload(self):
        for scenario in ("success", "resume", "missing", "substituted", "binding", "bad-hash"):
            with self.subTest(scenario=scenario):
                received = []
                uploaded = []
                draft = dict(DRAFT, assets=[])

                def gh(*args, timeout):
                    if args[:2] == ("release", "upload"):
                        self.assertEqual(len(received), 3)
                        self.assertEqual(args[2], TAG)
                        uploaded.extend(Path(path).name for path in args[3:])
                        return
                    self.assertEqual(args[:4], ("run", "download", "42", "--name"))
                    rid = Path(args[-1]).name
                    self.assertEqual(args[4], f"corp-{rid}-{TAG}-{BUSINESS}-3")
                    received.append(rid)
                    path = pair(Path(args[-1]), rid)
                    if rid == "win-x64" and scenario in ("resume", "substituted"):
                        digest = release.digest(path) if scenario == "resume" else "0" * 64
                        draft["assets"].append(dict(name=path.name, state="uploaded", size=10,
                                                    id=1, digest="sha256:" + digest))
                    if rid == "osx-arm64" and scenario == "missing":
                        path.unlink()
                    if rid == "osx-arm64" and scenario == "bad-hash":
                        path.write_bytes(b"changed")

                with patch.object(release, "gh", side_effect=gh), patch.object(release, "api", return_value=draft), \
                        patch.object(corp, "pinned_commit", return_value=NEWER if scenario == "binding" else BUSINESS):
                    if scenario in ("success", "resume"):
                        digests = release.stage_corp(RUN, TAG, STANDARD, BUSINESS, 7)
                        self.assertEqual(set(digests), release.with_sidecars(corp.binaries(TAG).values()))
                        self.assertEqual(set(uploaded), set(digests) - {a["name"] for a in draft["assets"]})
                    else:
                        with self.assertRaises(release.PreparationError):
                            release.stage_corp(RUN, TAG, STANDARD, BUSINESS, 7)
                        self.assertFalse(uploaded)

    def test_coordinator_waits_for_all_seven_and_refuses_standard_only_inventory(self):
        groups = {name: "sha256:" + hashlib.sha256(name.encode()).hexdigest()
                  for name in release.with_sidecars(corp.binaries(TAG).values())}
        names = release.with_sidecars(release.windows_binaries(TAG))
        for _, suffixes in release.PLATFORM_BUILDS.values():
            names |= release.with_sidecars(f"VPNRouter-{TAG}{suffix}" for suffix in suffixes)
        self.assertEqual(len(names), 18)
        for complete in (False, True):
            records = [dict(name=name, state="uploaded", size=1, id=i, updated_at="fixture",
                            digest=groups.get(name, "sha256:fixture"))
                       for i, name in enumerate(sorted(names | set(groups) if complete else names), 1)]
            launched = []
            origin = "https://github.com/" + release.REPO

            def launch(workflow, *args, **kwargs):
                launched.append(workflow)
                return len(launched)

            def wait(runs, *args, **kwargs):
                self.assertEqual(set(launched), set(release.PLATFORM_BUILDS) |
                                 {corp.WORKFLOW, "test.yml", release.UPDATE})
                return dict.fromkeys(runs, RUN)

            with self.subTest(complete=complete), redirect_stdout(io.StringIO()), \
                    patch.object(release, "command", side_effect=[origin, origin, "", STANDARD]), \
                    patch.object(release, "tag_commit", return_value=STANDARD), patch.object(release, "check_source"), \
                    patch.object(release, "signing_configured", return_value=False), patch.object(release, "find_release"), \
                    patch.object(corp, "resolve", return_value=BUSINESS), patch.object(release, "create_draft", return_value=DRAFT), \
                    patch.object(release, "launch_or_resume", side_effect=launch), patch.object(release, "wait_for_runs", side_effect=wait), \
                    patch.object(release, "stage_windows", return_value={}), patch.object(release, "stage_corp", return_value=groups), \
                    patch.object(release, "api", return_value=dict(DRAFT, assets=records)), patch.object(release, "verify_platform_assets"), \
                    patch.object(corp, "pinned_commit", return_value=BUSINESS), patch.object(release, "dispatch") as integrity:
                if complete:
                    release.prepare(TAG, None, None)
                    integrity.assert_called_once_with(release.INTEGRITY, TAG, {"tag": TAG, "auto_draft_on_failure": "false"})
                else:
                    with self.assertRaises(release.PreparationError):
                        release.prepare(TAG, None, None)
                    integrity.assert_not_called()


if __name__ == "__main__":
    unittest.main()
