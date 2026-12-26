"""Exercise the VSTest filter grammar emitted by the CI shard planner."""

from pathlib import Path
import subprocess
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import run_test_shard as shard


def selected(expression, test):
    def matches(term):
        field, value = term.split("~")
        if field not in ("FullyQualifiedName", "FullyQualifiedName!"):
            raise ValueError(field)
        return (value.lower() in test.lower()) != field.endswith("!")

    return all(any(matches(term) for term in group.strip("()").split("|"))
               for group in expression.split("&"))


class TestPartitions(unittest.TestCase):
    def test_every_case_runs_once_including_new_tests_and_release_guards(self):
        for platform, groups in shard.GROUPS.items():
            names = [*groups, "rest"]
            filters = {name: shard.test_filter(platform, name, i, len(names), "FullyQualifiedName!~PageScreenshot")
                       for i, name in enumerate(names)}

            def assigned(case):
                return [name for name, f in filters.items() if selected(f, "VPNRouter.Tests." + case)]

            for name, prefixes in groups.items():
                for prefix in prefixes:
                    self.assertEqual(assigned(prefix + "Example"), [name])
                    self.assertEqual(assigned(prefix + "PageScreenshot"), [])
            for case in ("PostShipVerifierContractTests.Example", "BratVerifierContractTests.Example",
                         "ReleaseToolingContractTests.Example", "WindowsRollbackRelaunchTests.Example"):
                self.assertEqual(len(assigned(case)), 1)
            for case in ("ANewFixture.Example", "SuperStrictModeTests.Example",
                         "SimpleConnectStatusTests.Example", "AssistantRouteRecipeViewModelTests.Example"):
                self.assertEqual(assigned(case), ["rest"])
            self.assertEqual(assigned("PageScreenshotTests.NetworkPage_SuperStrict_Russian"), [])

    def test_missing_duplicate_or_unknown_matrix_entry_cannot_pass(self):
        for platform, groups in shard.GROUPS.items():
            count = len(groups) + 1
            for name, index, total in (("rest", count - 1, count - 1), ("rest", 0, count),
                                       ("other", count - 1, count), ("rest", count, count)):
                with self.subTest(platform=platform, name=name, index=index, total=total):
                    with self.assertRaises(ValueError):
                        shard.test_filter(platform, name, index, total, "FullyQualifiedName!~PageScreenshot")

    def test_failure_empty_and_skipped_only_reports_cannot_pass(self):
        with (patch.dict(shard.os.environ, RUNNER_OS="Linux", SHARD="stop", SHARD_INDEX="0", SHARD_TOTAL="3"),
              patch.object(sys, "argv", ["run_test_shard.py", "--filter", "FullyQualifiedName!~PageScreenshot"]),
              patch.object(Path, "unlink"), patch.object(shard.subprocess, "run") as run,
              patch.object(shard.ET, "parse") as parse):
            run.side_effect = subprocess.CalledProcessError(1, "dotnet")
            with self.assertRaises(subprocess.CalledProcessError):
                shard.main()
            self.assertTrue(run.call_args.kwargs["check"])
            parse.assert_not_called()
            run.side_effect = None
            for counters in ("", '<Counters passed="0" notExecuted="3"/>'):
                parse.return_value = shard.ET.fromstring(f"<TestRun><ResultSummary>{counters}</ResultSummary></TestRun>")
                with self.assertRaises(SystemExit):
                    shard.main()
            parse.return_value = shard.ET.fromstring(
                '<TestRun xmlns="urn:test"><ResultSummary><Counters passed="1"/></ResultSummary></TestRun>')
            shard.main()
