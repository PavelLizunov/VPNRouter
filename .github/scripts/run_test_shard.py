"""Run one cost-balanced subset of the shared VSTest suite on an isolated VM."""

import argparse
import os
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

# Keep the workflow's matrix order. First match wins, all other tests run in rest.
# These are VSTest substring matches within the VPNRouter.Tests namespace.
GROUPS = {
    "Linux": {
        "stop": ("SingBoxManagerConcurrentStopTests.",),
        "lifecycle": ("SingBoxManagerCleanupPathTests.", "StartupPipelineTests.", "ConfigSanityCheckTests."),
    },
    "Windows": {
        "reports": ("DiagnosticsExporterTests.Export_Includes",),
        "archives": ("DiagnosticsExporterTests.Export_Produces", "DiagnosticsExporterTests.Export_Summary"),
        "reload": ("VpnEngineHotReloadLifecycleTests.",),
        "shutdown": ("SingBoxManagerConcurrentStopTests.", "SingBoxManagerCleanupPathTests."),
        "startup": ("StartupPipelineTests.", "VpnEngineConnectedEventTests.",
                    "TgProxyManagerProcessRunnerTests.", "ConfigSanityCheckTests."),
        "release": ("PostShipVerifierContractTests.", "Release", "WindowsRollbackRelaunchTests.",
                    "MainWindowViewModelZapretProbeTests.", "ZapretUpdaterDownloadTests.",
                    "VlessDeepVerifierProcessRunnerTests."),
    },
}


def test_filter(platform, name, index, total, base):
    groups = GROUPS[platform]
    names = [*groups, "rest"]
    if total != len(names) or not 0 <= index < total or names[index] != name:
        raise ValueError(f"Inconsistent {platform} matrix entry {name} at {index} of {total}, expected {names}")

    terms = [base]
    for group, prefixes in groups.items():
        if group == name:
            terms.append("(" + "|".join(f"FullyQualifiedName~VPNRouter.Tests.{p}" for p in prefixes) + ")")
            break
        terms.extend(f"FullyQualifiedName!~VPNRouter.Tests.{p}" for p in prefixes)
    return "&".join(terms)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--filter", required=True)
    args = parser.parse_args()
    platform = os.environ["RUNNER_OS"]
    name = os.environ["SHARD"]
    expression = test_filter(platform, name, int(os.environ["SHARD_INDEX"]), int(os.environ["SHARD_TOTAL"]), args.filter)
    project = Path("VPNRouter.Tests/VPNRouter.Tests.csproj")
    report = project.parent / "TestResults" / f"{name}.trx"
    report.unlink(missing_ok=True)
    options = (["--blame-hang-timeout", "4m", "--blame-hang-dump-type", "none"]
               if platform == "Windows" else ["--no-build"])
    subprocess.run(["dotnet", "test", str(project), "-c", "Release", *options, "--filter", expression,
                    "--logger", "console;verbosity=normal", "--logger", f"trx;LogFileName={report.name}",
                    "--", "RunConfiguration.TreatNoTestsAsError=true"], check=True)
    counters = ET.parse(report).find(".//{*}ResultSummary/{*}Counters")
    if counters is None or int(counters.get("passed", "0")) < 1:
        raise SystemExit(f"No passing tests in {name}")


if __name__ == "__main__":
    main()
