"""Run the Linux suite or one Windows shard from a completed Release build."""

import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import hashlib
import os
from pathlib import Path
import subprocess
import tempfile
import xml.etree.ElementTree as ET

BASE_FILTER = "FullyQualifiedName!~PageScreenshot"

# Keep the workflow's matrix order. First match wins, rest is the complement.
# VSTest matches substrings, so include the namespace in each term.
GROUPS = {
    "reports": (
        "DiagnosticsExporterTests.Export_Includes",
        "MainWindowViewModelZapretProbeTests.",
        "PostShipVerifierContractTests.",
        "VpnEngineConnectedEventTests.",
        "ReleaseToolingContractTests.",
        "ReleaseSafetyBehaviorTests.",
        "ReleaseDefectGateTests.",
    ),
    "archives": (
        "DiagnosticsExporterTests.Export_Produces",
        "DiagnosticsExporterTests.Export_Summary",
        "StartupPipelineTests.",
        "ConfigSanityCheckTests.",
        "TgProxyManagerProcessRunnerTests.",
        "VlessDeepVerifierProcessRunnerTests.",
        "WindowsRollbackRelaunchTests.",
        "ZapretUpdaterDownloadTests.",
    ),
    "reload": (
        "VpnEngineHotReloadLifecycleTests.",
    ),
}

# Overlap only these cases and require every invocation to pass. Windows
# exports use private data directories. Linux waits use fake HTTP or probes.
# Keep all real loopback users in the same serial host.
ISOLATED = {
    "reports": {
        "DiagnosticsExporterTests.Export_IncludesCrashReportsAndAnIndexOfShutdownMarkers_WithoutSecrets": 1,
        "DiagnosticsExporterTests.Export_IncludesInstallUpdateLogBootstrapLaunchErrorAndUpdateState_WithoutSecrets": 1,
    },
    "archives": {
        "DiagnosticsExporterTests.Export_ProducesZip_WithNoSecretsAndExpectedEntries": 1,
        "DiagnosticsExporterTests.Export_SummaryIncludesMemoryTelemetry_WithoutSecrets": 1,
    },
    "test-results": {
        "ConfigSanityCheckTests.Probe_BothAttemptsHttp504_ReturnsDead": 2,
        "ConfigSanityCheckTests.LocalControllerErrorAndOneTimeoutDoNotProveADeadRoute": 1,
        "ConfigSanityCheckTests.Probe_DelayZero_TreatedAsDead": 1,
        "ZapretUpdaterDownloadTests.Download_GitHubRateLimit_IsRetriedTwiceThenReportedAsRateLimit": 1,
        "AutoFailoverCandidateProbeTests.ASlowProbe_IsCutOffByTheBudget_AndFailoverStillSwitches": 1,
    },
}

PROJECT = Path("VPNRouter.Tests/VPNRouter.Tests.csproj")
FAILURE_COUNTERS = (
    "failed", "error", "timeout", "aborted", "inconclusive",
    "passedButRunAborted", "notRunnable", "disconnected", "warning",
    "inProgress", "pending",
)


def test_filter(name, index, total, base):
    if base != BASE_FILTER:
        raise ValueError(f"Unsupported base filter {base!r}; expected {BASE_FILTER!r}")
    names = [*GROUPS, "rest"]
    if total != len(names) or not 0 <= index < total or names[index] != name:
        raise ValueError(f"Inconsistent Windows matrix entry {name!r} at {index} of {total}, expected {names}")

    terms = [base]
    for group, prefixes in GROUPS.items():
        if group == name:
            terms.append("(" + "|".join(f"FullyQualifiedName~VPNRouter.Tests.{prefix}" for prefix in prefixes) + ")")
            break
        terms.extend(f"FullyQualifiedName!~VPNRouter.Tests.{prefix}" for prefix in prefixes)
    return "&".join(terms)


def host_filters(name, expression):
    methods = ISOLATED.get(name)
    if not methods:
        return {name: expression}
    paths = ["VPNRouter.Tests." + method for method in methods]
    # Partition the entire incoming expression, including earlier Windows exclusions.
    main = expression + "".join("&FullyQualifiedName!=" + path for path in paths)
    isolated = expression + "&(" + "|".join("FullyQualifiedName=" + path for path in paths) + ")"
    return {name: main, name + "-isolated": isolated}


def validate_report(report, name):
    try:
        root = ET.parse(report).getroot()
    except (ET.ParseError, OSError) as error:
        raise SystemExit(f"Unreadable {name} test report: {error}") from error

    summary = root.find("{*}ResultSummary")
    if summary is None or summary.get("outcome") != "Completed":
        raise SystemExit(f"Incomplete {name} test report")
    counters = summary.find("{*}Counters")
    if counters is None:
        raise SystemExit(f"Missing counters in {name} test report")
    try:
        counts = {key: int(counters.get(key, "0"))
                  for key in ("total", "executed", "passed", *FAILURE_COUNTERS)}
    except ValueError as error:
        raise SystemExit(f"Invalid counters in {name} test report") from error
    if counts["passed"] < 1:
        raise SystemExit(f"No passing tests in {name}")
    if any(counts[key] for key in FAILURE_COUNTERS):
        raise SystemExit(f"Failed tests in {name}")

    # VSTest counts skips in total but can leave the notExecuted counter at zero.
    results = root.findall("{*}Results/{*}UnitTestResult")
    passed = sum(row.get("outcome") == "Passed" for row in results)
    if len(results) != counts["total"] or passed != counts["passed"] or passed != counts["executed"]:
        raise SystemExit(f"Inconsistent counters in {name} test report")
    if any(row.get("outcome") not in ("Passed", "NotExecuted") for row in results):
        raise SystemExit(f"Unexpected test result in {name}")

    return [(row.attrib["outcome"], row.attrib["testName"].partition("(")[0]) for row in results]


def run_host(label, expression, isolated):
    results = (PROJECT.parent / "TestResults" / label).resolve()
    report = results / f"{label}.trx"
    report.unlink(missing_ok=True)
    command = ["dotnet", "test", str(PROJECT), "-c", "Release", "--no-build"]
    if os.environ["RUNNER_OS"] == "Windows":
        command.extend(["--blame-hang-timeout", "4m", "--blame-hang-dump-type", "none"])
    command.extend([
        "--filter", expression, "--results-directory", str(results),
        "--logger", "console;verbosity=normal",
        "--logger", f"trx;LogFileName={report.name}",
        "--", "RunConfiguration.TreatNoTestsAsError=true",
    ])
    if isolated:
        with tempfile.TemporaryDirectory(prefix="vpn-ci-") as temp:
            env = dict(os.environ, TMP=temp, TEMP=temp, TMPDIR=temp, XDG_CONFIG_HOME=temp,
                       MSBUILDDISABLENODEREUSE="1")
            env.pop("VPNROUTER_STRICT_FIXTURE", None)
            subprocess.run(command, check=True, env=env)
    else:
        subprocess.run(command, check=True)
    return validate_report(report, label)


def run_tests(name, expression):
    filters = host_filters(name, expression)
    with ThreadPoolExecutor(max_workers=len(filters)) as pool:
        hosts = [pool.submit(run_host, label, pattern, label != name) for label, pattern in filters.items()]
        # Join every host, even when another command or report fails.
        groups = [host.result() for host in hosts]

    if name in ISOLATED:
        expected = {("Passed", "VPNRouter.Tests." + method): count for method, count in ISOLATED[name].items()}
        if len(groups) != 2 or Counter(groups[1]) != expected:
            raise SystemExit(f"Missing, skipped or unexpected isolated tests in {name}")

    # Keep repeated theory cases within one host, but reject overlapping filters.
    seen = set()
    for group in groups:
        methods = {method for _, method in group}
        if seen.intersection(methods):
            raise SystemExit(f"Overlapping test hosts in {name}")
        seen.update(methods)
    rows = sorted(outcome + " " + method for group in groups for outcome, method in group)
    passed = sum(row.startswith("Passed ") for row in rows)
    digest = hashlib.sha256("\n".join(rows).encode()).hexdigest()
    print(f"{name}: {passed} passed, {len(rows) - passed} skipped, method/outcome SHA256 {digest}")


def main():
    parser = argparse.ArgumentParser(allow_abbrev=False)
    parser.add_argument("--linux", action="store_true")
    parser.add_argument("--filter", required=True)
    args = parser.parse_args()
    if args.linux:
        if os.environ.get("RUNNER_OS") != "Linux" or args.filter != BASE_FILTER:
            raise SystemExit("Expected the complete Linux test suite on a Linux runner")
        run_tests("test-results", BASE_FILTER)
        return
    if os.environ.get("RUNNER_OS") != "Windows":
        raise SystemExit("This Windows shard runner requires RUNNER_OS=Windows")
    name = os.environ["SHARD"]
    expression = test_filter(name, int(os.environ["SHARD_INDEX"]), int(os.environ["SHARD_TOTAL"]), args.filter)
    run_tests(name, expression)


if __name__ == "__main__":
    main()
