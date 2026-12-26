"""Run one cost-balanced shard of the Windows VSTest suite."""

import argparse
import hashlib
import os
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

BASE_FILTER = "FullyQualifiedName!~PageScreenshot"

# Keep the workflow's matrix order. First match wins, rest is the complement.
# VSTest matches substrings, so include the namespace in each term.
GROUPS = {
    "reports": (
        "DiagnosticsExporterTests.Export_Includes",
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
        "ZapretUpdaterDownloadTests.",
    ),
    "reload": (
        "VpnEngineHotReloadLifecycleTests.",
        "PostShipVerifierContractTests.",
        "WindowsRollbackRelaunchTests.",
    ),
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

    # Compare runs without publishing test arguments. Preserve repeated cases.
    methods = sorted(row.attrib["outcome"] + " " + row.attrib["testName"].partition("(")[0] for row in results)
    digest = hashlib.sha256("\n".join(methods).encode()).hexdigest()
    print(f"{name}: {passed} passed, {len(results) - passed} skipped, method/outcome SHA256 {digest}")


def main():
    parser = argparse.ArgumentParser(allow_abbrev=False)
    parser.add_argument("--filter", required=True)
    args = parser.parse_args()
    if os.environ.get("RUNNER_OS") != "Windows":
        raise SystemExit("This Windows shard runner requires RUNNER_OS=Windows")
    name = os.environ["SHARD"]
    expression = test_filter(name, int(os.environ["SHARD_INDEX"]), int(os.environ["SHARD_TOTAL"]), args.filter)

    report = PROJECT.parent / "TestResults" / f"{name}.trx"
    report.unlink(missing_ok=True)
    subprocess.run([
        "dotnet", "test", str(PROJECT), "-c", "Release",
        "--blame-hang-timeout", "4m", "--blame-hang-dump-type", "none",
        "--filter", expression,
        "--logger", "console;verbosity=normal",
        "--logger", f"trx;LogFileName={report.name}",
        "--", "RunConfiguration.TreatNoTestsAsError=true",
    ], check=True)
    validate_report(report, name)


if __name__ == "__main__":
    main()
