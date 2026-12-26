"""Exercise the Windows CI shard planner and its failure paths."""

import io
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import run_test_shard as shard

BASE = "FullyQualifiedName!~PageScreenshot"
NAMES = ("reports", "archives", "reload", "rest")
# The bundled VSTest emits NotExecuted rows even when notExecuted is zero.
VALID_TRX = """<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>
    <UnitTestResult testName="VPNRouter.Tests.Valid.Example(secret)" outcome="Passed"/>
    <UnitTestResult testName="VPNRouter.Tests.Skipped.Example" outcome="NotExecuted"/>
  </Results>
  <ResultSummary outcome="Completed">
    <Counters total="2" executed="1" passed="1" failed="0" notExecuted="0"/>
  </ResultSummary>
</TestRun>"""


def selected(expression, test):
    """Evaluate the subset of the VSTest filter grammar used by the planner."""
    def matches(term):
        field, value = term.split("~")
        if field not in ("FullyQualifiedName", "FullyQualifiedName!"):
            raise ValueError(field)
        return (value.lower() in test.lower()) != field.endswith("!")

    return all(any(matches(term) for term in group.strip("()").split("|"))
               for group in expression.split("&"))


class TestPartitions(unittest.TestCase):
    def test_each_case_runs_once_except_page_screenshots(self):
        filters = {name: shard.test_filter(name, i, len(NAMES), BASE) for i, name in enumerate(NAMES)}

        def assigned(case):
            return [name for name, expr in filters.items() if selected(expr, "VPNRouter.Tests." + case)]

        for name, prefixes in shard.GROUPS.items():
            for prefix in prefixes:
                self.assertEqual(assigned(prefix + "Example"), [name])
                self.assertEqual(assigned(prefix + "PageScreenshot"), [])
        for case in ("ANewFixture.Example", "BratVerifierContractTests.Example",
                     "MainWindowViewModelZapretProbeTests.Example",
                     "SimpleConnectStatusTests.Example", "AssistantRouteRecipeViewModelTests.Example",
                     "ProtocolGroupsTests.Example", "MyStartupPipelineTests.Example"):
            self.assertEqual(assigned(case), ["rest"])
        self.assertEqual(assigned("PageScreenshotTests.NetworkPage_SuperStrict_Russian"), [])
        self.assertEqual(assigned("ReleaseToolingContractTests.Example"), ["reports"])
        self.assertEqual(assigned("PostShipVerifierContractTests.Example"), ["reload"])
        # Both namespace-qualified terms match. Only the earlier group should run.
        self.assertEqual(assigned("VpnEngineConnectedEventTests.VPNRouter.Tests.StartupPipelineTests.X"),
                         ["reports"])

    def test_invalid_matrix_or_extra_exclusions_cannot_pass(self):
        for name, index, total in (("reports", 0, 3), ("reports", 0, 5), ("reports", 1, 4),
                                   ("rest", -1, 4), ("rest", 4, 4), ("other", 3, 4)):
            with self.subTest(name=name, index=index, total=total), self.assertRaises(ValueError):
                shard.test_filter(name, index, total, BASE)
        with self.assertRaises(ValueError):
            shard.test_filter("rest", 3, 4, BASE + "&FullyQualifiedName!~Release")


class TestReports(unittest.TestCase):
    def test_incomplete_failed_and_skipped_only_results_cannot_pass(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "rest.trx"
            with self.assertRaises(SystemExit):
                shard.validate_report(path, "rest")
            for invalid in ("", "<TestRun>", VALID_TRX.replace("Completed", "Aborted"),
                            VALID_TRX.replace("Counters", "Missing"),
                            VALID_TRX.replace('failed="0"', 'failed="1"'),
                            VALID_TRX.replace('total="2"', 'total="3"'),
                            VALID_TRX.replace('passed="1"', 'passed="x"'),
                            VALID_TRX.replace("NotExecuted", "Failed"),
                            VALID_TRX.replace("Passed", "NotExecuted").replace('="1"', '="0"')):
                with self.subTest(xml=invalid), self.assertRaises(SystemExit):
                    path.write_text(invalid, encoding="utf-8")
                    shard.validate_report(path, "rest")

    def test_requires_a_fresh_report_and_propagates_dotnet_failure(self):
        env = dict(RUNNER_OS="Windows", SHARD="archives", SHARD_INDEX="1", SHARD_TOTAL="4")
        with (tempfile.TemporaryDirectory() as directory,
              patch.dict(shard.os.environ, env), patch.object(sys, "argv", ["runner", "--filter", BASE]),
              patch.object(shard, "PROJECT", Path(directory) / "Tests.csproj"),
              patch.object(shard.subprocess, "run") as run):
            path = Path(directory) / "TestResults" / "archives.trx"
            path.parent.mkdir()
            path.write_text(VALID_TRX, encoding="utf-8")
            with self.assertRaises(SystemExit):
                shard.main()
            self.assertFalse(path.exists())
            run.side_effect = subprocess.CalledProcessError(1, "dotnet")
            with self.assertRaises(subprocess.CalledProcessError):
                shard.main()
            run.side_effect = lambda *args, **kwargs: path.write_text(VALID_TRX, encoding="utf-8")
            with patch("sys.stdout", new_callable=io.StringIO) as output:
                shard.main()
            self.assertIn("1 passed, 1 skipped", output.getvalue())
            self.assertNotIn("secret", output.getvalue())
            self.assertTrue(run.call_args.kwargs["check"])
            command = run.call_args.args[0]
            self.assertEqual(command[command.index("--filter") + 1], shard.test_filter("archives", 1, 4, BASE))
            self.assertIn("RunConfiguration.TreatNoTestsAsError=true", command)
            self.assertIn("trx;LogFileName=archives.trx", command)
            self.assertEqual(command[command.index("--blame-hang-timeout") + 1], "4m")
            self.assertEqual(command[command.index("--blame-hang-dump-type") + 1], "none")
