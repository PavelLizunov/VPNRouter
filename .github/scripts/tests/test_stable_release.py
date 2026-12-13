from contextlib import ExitStack, redirect_stdout
import hashlib
import io
import json
from pathlib import Path
import shlex
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import corp_release as corp
import prepare_release as release
import publish_stable as stable

TAG = "v2.53.0"
STANDARD = "a" * 40
BUSINESS = "b" * 40
ZIP = b"synthetic verified package"
DIGEST = hashlib.sha256(ZIP).hexdigest()
UPDATE = stable.entry(TAG[1:], len(ZIP), DIGEST)
OLD = stable.entry("2.52.0", 10, "1" * 64)
BEFORE = json.dumps(OLD).encode()


class StableFeedTests(unittest.TestCase):
    def test_history_is_bounded_and_retry_keeps_the_exact_manifest(self):
        history = [stable.entry(f"2.51.{i}", 7, "2" * 64) for i in range(12, 0, -1)]
        raw = stable.next_manifest(json.dumps(dict(OLD, releases=history)).encode(), UPDATE)
        self.assertEqual(json.loads(raw), dict(UPDATE, releases=[OLD, *history[:11]]))
        self.assertEqual(stable.next_manifest(raw, UPDATE), raw)
        self.assertLessEqual(len(raw), 16384)

    def test_rejects_downgrade_replacement_foreign_origin_and_duplicate_history(self):
        for old in (dict(UPDATE, size=10), stable.entry("2.54.0", 1, "a" * 64),
                    dict(OLD, url="https://example.invalid/" + OLD["asset"]), dict(OLD, releases=[OLD])):
            with self.subTest(version=old["version"]), self.assertRaises(ValueError):
                stable.next_manifest(json.dumps(old).encode(), UPDATE)

    def test_candidates_cannot_reach_any_mutation(self):
        with patch.object(release, "command") as command, self.assertRaises(ValueError):
            stable.publish(TAG + "-r1", "a" * 64, "fixture", "/test")
        command.assert_not_called()


@unittest.skipUnless(sys.platform == "linux", "The feed store runs on a POSIX Linux host.")
class StablePublicationTests(unittest.TestCase):
    def setUp(self):
        self.stack = ExitStack()
        self.addCleanup(self.stack.close)
        self.root = Path(self.stack.enter_context(tempfile.TemporaryDirectory()))
        self.feed = self.root / "latest.json"
        self.feed.write_bytes(BEFORE)
        self.archive = self.root / UPDATE["asset"]
        self.payload = {self.archive.name: ZIP, self.archive.name + ".sha256":
                        f"{DIGEST}  {self.archive.name}\n".encode()}
        records = []
        for index, name in enumerate(sorted(release.expected_inventory(TAG)), 1):
            data = self.payload.get(name, b"fixture")
            records.append(dict(id=index, name=name, state="uploaded", updated_at="fixture", size=len(data),
                                digest="sha256:" + hashlib.sha256(data).hexdigest()))
        self.current = dict(tag_name=TAG, draft=True, prerelease=False, id=1, assets=records)
        self.fingerprint = release.stable_fingerprint(TAG, STANDARD, BUSINESS, 1, release.asset_records(self.current))
        self.publications = 0
        self.bad_transfer = False
        self.concurrent = False
        self.stack.enter_context(patch.object(release, "command", side_effect=lambda *a: STANDARD if a[1] == "rev-parse" else ""))
        self.stack.enter_context(patch.object(release, "find_release", side_effect=lambda _: dict(self.current)))
        self.stack.enter_context(patch.object(release, "api", side_effect=self.api))
        self.stack.enter_context(patch.object(release, "gh", side_effect=self.gh))
        self.stack.enter_context(patch.object(corp, "pinned_commit", return_value=BUSINESS))
        self.stack.enter_context(patch.object(corp, "inspect_package"))
        self.stack.enter_context(patch.object(stable, "fetch", side_effect=self.fetch))
        self.run_local = subprocess.run
        self.stack.enter_context(patch.object(subprocess, "run", side_effect=self.local_store))
        self.stack.enter_context(redirect_stdout(io.StringIO()))

    def local_store(self, args, **kwargs):
        # Execute the actual transmitted script with its stdin and quoting, without SSH.
        self.assertEqual(args[0], "ssh")
        self.assertEqual(args[-2], "fixture")
        argv = shlex.split(args[-1])
        self.assertEqual(argv[:3], ["python3", "-I", "-c"])
        self.assertEqual(argv[4], str(self.root))
        return self.run_local([sys.executable, *argv[1:]], stderr=subprocess.PIPE, **kwargs)

    def gh(self, *args, **kwargs):
        if args[:3] == ("release", "download", TAG):
            for name, data in self.payload.items():
                (Path(args[-1]) / name).write_bytes(data)
        else:
            self.assertEqual(args, ("release", "edit", TAG, "--draft=false", "--prerelease=false", "--latest"))
            self.assertTrue(self.current["draft"])
            self.current["draft"] = False
            self.publications += 1

    def api(self, endpoint):
        self.assertEqual(endpoint, "releases/latest")
        if self.current["draft"]:
            return {"tag_name": "v2.52.0"}
        return self.current

    def fetch(self, name, target=None):
        if name == "latest.json":
            return self.feed.read_bytes()
        self.assertEqual(name, self.archive.name)
        self.assertFalse(self.current["draft"])
        self.assertEqual(self.archive.read_bytes(), ZIP)
        target.write_bytes(b"wrong" if self.bad_transfer else ZIP)
        if self.concurrent:
            self.feed.write_bytes(b"concurrent writer")

    def publish(self):
        stable.publish(TAG, self.fingerprint, "fixture", str(self.root))

    def test_interruption_after_github_and_two_safe_retries(self):
        self.bad_transfer = True
        with self.assertRaisesRegex(ValueError, "Public Business ZIP differs"):
            self.publish()
        self.assertEqual(self.feed.read_bytes(), BEFORE)
        inode = self.archive.stat().st_ino
        self.bad_transfer = False
        self.publish()
        self.assertEqual(json.loads(self.feed.read_bytes()), dict(UPDATE, releases=[OLD]))
        after = self.feed.stat().st_ino
        self.publish()
        self.assertEqual(self.publications, 1)
        self.assertEqual(self.archive.stat().st_ino, inode)
        self.assertEqual(self.feed.stat().st_ino, after)
        self.assertEqual(set(self.root.iterdir()), {self.archive, self.feed})

    def test_concurrent_manifest_wins(self):
        self.concurrent = True
        with self.assertRaises(subprocess.CalledProcessError):
            self.publish()
        self.assertEqual(self.feed.read_bytes(), b"concurrent writer")

    def test_conflicting_zip_blocks_github_publication(self):
        self.archive.write_bytes(b"other")
        with self.assertRaises(subprocess.CalledProcessError):
            self.publish()
        self.assertEqual(self.publications, 0)
        self.assertEqual(self.archive.read_bytes(), b"other")
        self.assertEqual(self.feed.read_bytes(), BEFORE)

    def test_changed_standard_asset_blocks_publication(self):
        self.current["assets"][0]["id"] += 500
        with self.assertRaisesRegex(ValueError, "verified stable draft"):
            self.publish()
        self.assertEqual(self.publications, 0)
        self.assertFalse(self.archive.exists())

    def test_outdated_draft_cannot_displace_newer_github_latest(self):
        with patch.object(release, "api", return_value={"tag_name": "v2.54.0"}):
            with self.assertRaisesRegex(ValueError, "Latest backwards"):
                self.publish()
        self.assertEqual(self.publications, 0)
        self.assertEqual(self.feed.read_bytes(), BEFORE)

    def test_withdrawal_is_not_a_retryable_draft(self):
        for change in ({"body": "<!-- verify-release-integrity: FAILED -->"}, {"published_at": "2026-01-01T00:00:00Z"}):
            with self.subTest(change=change), patch.dict(self.current, change), self.assertRaisesRegex(
                    ValueError, "withdrawn or flagged"):
                self.publish()
        self.assertEqual(self.publications, 0)
        self.assertFalse(self.archive.exists())

    def test_wrong_public_latest_cannot_activate(self):
        self.current["draft"] = False
        with patch.object(release, "api", return_value=dict(self.current, tag_name="v2.54.0")):
            with self.assertRaisesRegex(ValueError, "stable release and channel"):
                self.publish()
        self.assertFalse(self.archive.exists())
        self.assertEqual(self.feed.read_bytes(), BEFORE)


if __name__ == "__main__":
    unittest.main()
