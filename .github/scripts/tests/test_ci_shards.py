"""Exercise the CI test partitions and failure paths without launching dotnet."""

import io
from pathlib import Path
import subprocess
import sys
import tempfile
from threading import Barrier
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET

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
        op = "=" if "=" in term else "~"
        field, value = term.split(op)
        if field not in ("FullyQualifiedName", "FullyQualifiedName!"):
            raise ValueError(field)
        match = value.lower() == test.lower() if op == "=" else value.lower() in test.lower()
        return match != field.endswith("!")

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
                     "SimpleConnectStatusTests.Example", "AssistantRouteRecipeViewModelTests.Example",
                     "ProtocolGroupsTests.Example", "MyStartupPipelineTests.Example"):
            self.assertEqual(assigned(case), ["rest"])
        self.assertEqual(assigned("PageScreenshotTests.NetworkPage_SuperStrict_Russian"), [])
        self.assertEqual(assigned("ReleaseToolingContractTests.Example"), ["reports"])
        self.assertEqual(assigned("PostShipVerifierContractTests.Example"), ["reports"])
        self.assertEqual(assigned("MainWindowViewModelZapretProbeTests.Example"), ["reports"])
        self.assertEqual(assigned("WindowsRollbackRelaunchTests.Example"), ["archives"])
        for method in ("IncludesCrashReports", "IncludesInstallUpdateLog"):
            self.assertEqual(assigned("DiagnosticsExporterTests.Export_" + method), ["reports"])
        for method in ("ProducesZip", "SummaryIncludesMemoryTelemetry"):
            self.assertEqual(assigned("DiagnosticsExporterTests.Export_" + method), ["archives"])
        # Both namespace-qualified terms match. Only the earlier group should run.
        self.assertEqual(assigned("VpnEngineConnectedEventTests.VPNRouter.Tests.StartupPipelineTests.X"),
                         ["reports"])

    def test_parallel_hosts_partition_the_original_filter(self):
        windows = {name: shard.test_filter(name, i, len(NAMES), BASE) for i, name in enumerate(NAMES)}
        self.assertEqual(set(shard.ISOLATED), {"reports", "archives", "test-results"})
        self.assertEqual([sum(shard.ISOLATED[n].values()) for n in ("reports", "archives", "test-results")],
                         [2, 2, 6])
        for name, expression in {**windows, "test-results": BASE}.items():
            hosts = shard.host_filters(name, expression)
            for case in shard.ISOLATED.get(name, {}):
                for suffix, host in (("", name + "-isolated"), ("_Other", name)):
                    test = "VPNRouter.Tests." + case + suffix
                    self.assertEqual([label for label, pattern in hosts.items() if selected(pattern, test)], [host])
            for case in ("DiagnosticsExporterTests.AppendLaunchDiagnostic",
                         "StartupPipelineTests.StartupProbes_UseAcceptedController",
                         "StartupPipelineTests.SubscriptionWarmup_UsesAcceptedController",
                         "ConfigSanityCheckTests.Probe_FirstAttemptOk", "StartupPipelineTests.HotReload",
                         "VerificationProxyLoopbackTests.SelectionStunRidesTheAuthenticatedTunnelAsUotV2Frames",
                         "SuperStrictModeTests.Example", "ANewFixture.Example", "PageScreenshotTests.Example",
                         "ReleaseToolingContractTests.VPNRouter.Tests.DiagnosticsExporterTests.Export_ProducesZip"):
                test = "VPNRouter.Tests." + case
                matches = [label for label, pattern in hosts.items() if selected(pattern, test)]
                self.assertEqual(matches, [name] if selected(expression, test) else [], (name, case))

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
        env = dict(RUNNER_OS="Windows", SHARD="rest", SHARD_INDEX="3", SHARD_TOTAL="4")
        with (tempfile.TemporaryDirectory() as directory,
              patch.dict(shard.os.environ, env), patch.object(sys, "argv", ["runner", "--filter", BASE]),
              patch.object(shard, "PROJECT", Path(directory) / "Tests.csproj"),
              patch.object(shard.subprocess, "run") as run):
            path = Path(directory) / "TestResults" / "rest" / "rest.trx"
            path.parent.mkdir(parents=True)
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
            self.assertEqual(command[command.index("--filter") + 1], shard.test_filter("rest", 3, 4, BASE))
            self.assertIn("RunConfiguration.TreatNoTestsAsError=true", command)
            self.assertIn("trx;LogFileName=rest.trx", command)
            self.assertEqual(command[command.index("--blame-hang-timeout") + 1], "4m")
            self.assertEqual(command[command.index("--blame-hang-dump-type") + 1], "none")

    def test_both_hosts_must_finish_and_report_distinct_results(self):
        def simulate(command, *, check, env=None):
            self.assertTrue(check)
            self.assertIn("--no-build", command)
            self.assertIn("RunConfiguration.TreatNoTestsAsError=true", command)
            directory = Path(command[command.index("--results-directory") + 1])
            self.assertIn(f"trx;LogFileName={directory.name}.trx", command)
            directory.mkdir(parents=True, exist_ok=True)
            together.wait()
            report = VALID_TRX
            if env is not None:
                self.assertTrue(directory.name.endswith("-isolated"))
                self.assertTrue(Path(env["TMPDIR"]).is_dir())
                self.assertNotIn("VPNROUTER_STRICT_FIXTURE", env)
                if failure == "missing":
                    return
                if failure == "exit":
                    raise subprocess.CalledProcessError(1, "dotnet")
                rows = methods[1:] if failure == "partial" else methods
                root = ET.fromstring(VALID_TRX)
                results = root.find("{*}Results")
                results.clear()
                for i, method in enumerate(rows):
                    outcome = "NotExecuted" if i == 0 and failure == "skipped" else "Passed"
                    ET.SubElement(results, "UnitTestResult", testName=method, outcome=outcome)
                passed = len(rows) - int(failure == "skipped")
                root.find("{*}ResultSummary/{*}Counters").attrib.update(
                    total=str(len(rows)), executed=str(passed), passed=str(passed))
                report = ET.tostring(root, encoding="unicode")
            elif failure == "overlap":
                report = report.replace("VPNRouter.Tests.Valid.Example", methods[0])
            (directory / f"{directory.name}.trx").write_text(report, encoding="utf-8")

        for name in ("reports", "archives", "test-results"):
            system = "Linux" if name == "test-results" else "Windows"
            index = str(NAMES.index(name)) if system == "Windows" else "0"
            methods = ["VPNRouter.Tests." + case for case, n in shard.ISOLATED[name].items() for _ in range(n)]
            env = dict(RUNNER_OS=system, SHARD=name, SHARD_INDEX=index, SHARD_TOTAL="4",
                       VPNROUTER_STRICT_FIXTURE="main-only")
            argv = ["runner", "--filter", BASE] + (["--linux"] if system == "Linux" else [])
            with (self.subTest(group=name), tempfile.TemporaryDirectory() as root,
                  patch.dict(shard.os.environ, env), patch.object(sys, "argv", argv),
                  patch.object(shard, "PROJECT", Path(root) / "Tests.csproj"),
                  patch.object(shard.subprocess, "run", simulate)):
                # Leave the successful reports in place to test stale file rejection.
                failure = None
                together = Barrier(2, timeout=5)
                with patch("sys.stdout", new_callable=io.StringIO) as output:
                    shard.main()
                self.assertIn(f"{len(methods) + 1} passed, 1 skipped", output.getvalue())
                self.assertNotIn("secret", output.getvalue())
                for failure, error in (("missing", SystemExit), ("overlap", SystemExit),
                                       ("partial", SystemExit), ("skipped", SystemExit),
                                       ("exit", subprocess.CalledProcessError)):
                    with self.subTest(failure=failure), self.assertRaises(error):
                        shard.main()
