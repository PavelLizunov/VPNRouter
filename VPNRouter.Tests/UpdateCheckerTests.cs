#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class UpdateCheckerTests
{
    [Fact]
    public void TryParseSemVer_StableTag_PrefixedV_Parses()
    {
        Assert.True(UpdateChecker.TryParseSemVer("v2.35.0", out var v));
        Assert.Equal(new Version(2, 35, 0), v.Core);
        Assert.Null(v.Rc);
    }

    [Fact]
    public void TryParseSemVer_StableTag_NoVPrefix_Parses()
    {
        Assert.True(UpdateChecker.TryParseSemVer("2.35.0", out var v));
        Assert.Equal(new Version(2, 35, 0), v.Core);
        Assert.Null(v.Rc);
    }

    [Fact]
    public void TryParseSemVer_RollingCandidate_PrefixedV_ParsesRcNumber()
    {
        Assert.True(UpdateChecker.TryParseSemVer("v2.35.0-r1", out var v));
        Assert.Equal(new Version(2, 35, 0), v.Core);
        Assert.Equal(1, v.Rc);
    }

    [Fact]
    public void TryParseSemVer_RollingCandidate_DoubleDigit_NumericNotLexicographic()
    {
        Assert.True(UpdateChecker.TryParseSemVer("v2.35.0-r18", out var v));
        Assert.Equal(18, v.Rc);
    }

    [Fact]
    public void TryParseSemVer_UpperCaseVPrefix_Parses()
    {
        Assert.True(UpdateChecker.TryParseSemVer("V2.35.0", out var v));
        Assert.Equal(new Version(2, 35, 0), v.Core);
    }

    [Fact]
    public void TryParseSemVer_PlatformSuffix_Rejected()
    {
        Assert.False(UpdateChecker.TryParseSemVer("v1.0.0-mac", out _));
        Assert.False(UpdateChecker.TryParseSemVer("v2.0.0-beta.1", out _));
    }

    [Fact]
    public void TryParseSemVer_NullOrWhitespace_Rejected()
    {
        Assert.False(UpdateChecker.TryParseSemVer(null, out _));
        Assert.False(UpdateChecker.TryParseSemVer(string.Empty, out _));
        Assert.False(UpdateChecker.TryParseSemVer("   ", out _));
    }

    [Fact]
    public void TryParseSemVer_NonNumericCore_Rejected()
    {
        Assert.False(UpdateChecker.TryParseSemVer("v.alpha", out _));
        Assert.False(UpdateChecker.TryParseSemVer("v2.x.0", out _));
        Assert.False(UpdateChecker.TryParseSemVer("vX.Y.Z", out _));
    }

    [Fact]
    public void TryParseSemVer_NegativeRc_Rejected()
    {
        Assert.False(UpdateChecker.TryParseSemVer("v2.35.0-r-1", out _));
    }

    [Fact]
    public void EscapeShellArgument_SingleQuotesEscapedCorrectly()
    {
        Assert.Equal("plainPath", UpdateChecker.EscapeShellArgument("plainPath"));
        Assert.Equal("path'\\''sWithQuote", UpdateChecker.EscapeShellArgument("path'sWithQuote"));
        Assert.Equal("path'\\''with'\\''multiple'\\''quotes", UpdateChecker.EscapeShellArgument("path'with'multiple'quotes"));
    }

    [Fact]
    public void BuildMacUpdateScript_AppendsToDurableLogAndRelaunchesOnFailure()
    {
        var script = UpdateChecker.BuildMacUpdateScript(
            "/tmp/staged/VPNRouter.app",
            "/Applications/VPNRouter.app",
            4242,
            "/Users/test/Library/Application Support/VPNRouter/logs/update.log",
            "/tmp/vpnrouter-update-4242.sh");

        Assert.Contains("exec >>'/Users/test/Library/Application Support/VPNRouter/logs/update.log' 2>&1", script);
        Assert.Contains("trap cleanup EXIT", script);
        Assert.Contains("FAIL: mv old bundle aside", script);
        Assert.Contains("FAIL: ditto copy", script);
        Assert.Contains("FAIL: could not open updated application", script);
    }

    [Theory]
    [InlineData("copy", 11, "old", "old")]
    [InlineData("launch", 12, "old", "new old")]
    [InlineData("restore", 13, null, "new")]
    [InlineData("success", 0, "new", "new")]
    public async Task MacUpdater_PreservesPreviousBundleUntilLaunch(
        string scenario, int expectedExit, string? expectedBundle, string launches)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("vpnrouter mac's ");
        try
        {
            var path = root.FullName;
            var stage = Directory.CreateDirectory(Path.Combine(path, "staged.app")).FullName;
            var target = Directory.CreateDirectory(Path.Combine(path, "installed.app")).FullName;
            File.WriteAllText(Path.Combine(stage, "version"), "new");
            File.WriteAllText(Path.Combine(target, "version"), "old");
            var log = Path.Combine(path, "update.log");
            var script = Path.Combine(path, "apply.sh");
            var commands = Path.Combine(path, "commands.sh");
            File.WriteAllText(commands, """
                xattr() { :; }
                ditto() { cp -R "$2" "$3" && [ "$scenario" != copy ]; }
                open() {
                  local version=$(cat "$1/version")
                  echo "$version" >> launches
                  [ "$version" = old ] || [ "$scenario" = success ]
                }
                mv() {
                  if [[ "$scenario" = restore && "$1" = */previous.app ]]; then return 1; fi
                  command mv "$@"
                }
                """);
            File.WriteAllText(script, UpdateChecker.BuildMacUpdateScript(stage, target, int.MaxValue, log, script));
            var start = new ProcessStartInfo("/bin/bash") { WorkingDirectory = path, UseShellExecute = false };
            start.ArgumentList.Add(script);
            start.Environment["BASH_ENV"] = commands;
            start.Environment["scenario"] = scenario;
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25));
            Assert.Equal(expectedExit, process.ExitCode);
            Assert.Equal(launches, string.Join(" ", File.ReadAllLines(Path.Combine(path, "launches"))));
            Assert.False(File.Exists(script));
            Assert.Equal(expectedExit == 0, File.ReadAllText(log).Contains("Done."));
            if (expectedBundle == null)
            {
                Assert.False(Directory.Exists(target));
                var backup = Assert.Single(root.GetDirectories("installed.app.update.*"));
                Assert.Equal("old", File.ReadAllText(Path.Combine(backup.FullName, "previous.app", "version")));
                Assert.Contains("Backup retained", File.ReadAllText(log));
            }
            else
            {
                Assert.Equal(expectedBundle, File.ReadAllText(Path.Combine(target, "version")));
                Assert.Empty(root.GetDirectories("installed.app.update.*"));
            }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task LinuxRelaunch_MissingBinaryFailsBeforeWaitingForParent()
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("vpnrouter linux's ");
        try
        {
            var log = Path.Combine(root.FullName, "update-relaunch.log");
            var script = Path.Combine(root.FullName, "relaunch.sh");
            File.WriteAllText(script, UpdateChecker.BuildLinuxRelaunchScript(
                Path.Combine(root.FullName, "missing"), Environment.ProcessId, log, script));
            var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            start.ArgumentList.Add(script);
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, process.ExitCode);
            Assert.Contains("FAIL: missing executable", File.ReadAllText(log));
            Assert.False(File.Exists(script));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void CheckInstallReceipt_IncludesRedactedFailureReasonFromLatestRun()
    {
        var dir = Directory.CreateTempSubdirectory("vpnrouter-receipt-reason-");
        try
        {
            var receipt = Path.Combine(dir.FullName, ".update-installed-version");
            var log = Path.Combine(dir.FullName, "update.log");
            File.WriteAllText(receipt, "2026-12-17T00:00:00Z\n2.53.0\n");
            File.WriteAllText(log, string.Join(Environment.NewLine, new[]
            {
                "[2026-12-16T00:00:00Z] Windows update publisher started (parent=1)",
                "[2026-12-16T00:00:01Z] ERROR: Old error from yesterday",
                "[2026-12-17T00:00:00Z] Windows update publisher started (parent=2)",
                "[2026-12-17T00:00:01Z] ERROR: Quit VPNRouter Desktop (vless://2d54442d-158f-49e2-b225-67ba1a5b77f4@9.9.9.9:443)",
                "[2026-12-17T00:00:02Z] Relaunching VPNRouter.GUI.exe after update failure.",
            }));
            File.SetLastWriteTimeUtc(log, new DateTime(2026, 12, 17, 0, 0, 2, DateTimeKind.Utc));

            var warning = UpdateChecker.CheckInstallReceipt("2.53.0", receipt, log);

            Assert.NotNull(warning);
            Assert.Contains("Reason: Quit VPNRouter Desktop", warning);
            Assert.DoesNotContain("Old error from yesterday", warning);
            Assert.DoesNotContain("2d54442d-158f-49e2-b225-67ba1a5b77f4", warning);
            Assert.Contains(log, warning);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void CheckInstallReceipt_IgnoresStaleErrorWhenLatestRunCompletedCleanly()
    {
        var dir = Directory.CreateTempSubdirectory("vpnrouter-receipt-clean-");
        try
        {
            var receipt = Path.Combine(dir.FullName, ".update-installed-version");
            var log = Path.Combine(dir.FullName, "update.log");
            File.WriteAllText(receipt, "2026-12-17T00:00:00Z\n2.53.0\n");
            File.WriteAllText(log, string.Join(Environment.NewLine, new[]
            {
                "[2026-12-16T00:00:00Z] Windows update publisher started (parent=1)",
                "[2026-12-16T00:00:01Z] ERROR: Stale previous error",
                "[2026-12-17T00:00:00Z] Windows update publisher started (parent=2)",
                "[2026-12-17T00:00:02Z] helper done",
            }));
            File.SetLastWriteTimeUtc(log, new DateTime(2026, 12, 17, 0, 0, 2, DateTimeKind.Utc));

            var warning = UpdateChecker.CheckInstallReceipt("2.53.0", receipt, log);

            Assert.NotNull(warning);
            Assert.DoesNotContain("Stale previous error", warning);
            Assert.DoesNotContain("Reason:", warning);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void CheckInstallReceipt_ReportsWhenHelperNeverWroteUpdateLog()
    {
        var dir = Directory.CreateTempSubdirectory("vpnrouter-receipt-blocked-");
        try
        {
            var receipt = Path.Combine(dir.FullName, ".update-installed-version");
            var log = Path.Combine(dir.FullName, "update.log");
            File.WriteAllText(receipt, "2026-12-17T12:00:00Z\n2.53.0\n");

            // Missing update.log
            var missingWarning = UpdateChecker.CheckInstallReceipt("2.53.0", receipt, log);
            Assert.NotNull(missingWarning);
            Assert.Contains(UpdateChecker.UpdateHelperDidNotWriteLogReason, missingWarning);

            // Stale update.log from an older day must not be reported as this attempt's reason
            File.WriteAllText(log, "[2026-12-10T00:00:00Z] Windows update publisher started\n[2026-12-10T00:00:01Z] ERROR: Ancient error\n");
            File.SetLastWriteTimeUtc(log, new DateTime(2026, 12, 10, 0, 0, 1, DateTimeKind.Utc));

            var staleWarning = UpdateChecker.CheckInstallReceipt("2.53.0", receipt, log);
            Assert.NotNull(staleWarning);
            Assert.Contains(UpdateChecker.UpdateHelperDidNotWriteLogReason, staleWarning);
            Assert.DoesNotContain("Ancient error", staleWarning);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CheckAsync_StableChannel_SkipsPrereleaseAssets()
    {
        var http = new FakeHttpClient();
        http.Setup("api.github.com/repos/", BuildReleasesJson(
            new ReleaseShape("v2.35.0-r1", Prerelease: true, IncludeWinAsset: true)));

        var settings = new UpdateSettings { Channel = "stable", GitHubRepo = "PavelLizunov/VPNRouter" };
        var source = new GitHubReleaseSource(settings, "2.34.0", http, NullInstaller.Instance);

        var info = await source.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Null(info);
    }

    private static string BuildReleasesJson(params ReleaseShape[] releases)
    {
        var sb = new StringBuilder();
        sb.Append('[');
        for (int i = 0; i < releases.Length; i++)
        {
            if (i > 0) sb.Append(',');
            var r = releases[i];
            sb.Append('{');
            sb.Append("\"tag_name\":\"").Append(r.TagName).Append("\",");
            sb.Append("\"prerelease\":").Append(r.Prerelease ? "true" : "false").Append(',');
            sb.Append("\"draft\":false,");
            sb.Append("\"html_url\":\"https://github.com/PavelLizunov/VPNRouter/releases/tag/").Append(r.TagName).Append("\",");
            sb.Append("\"body\":\"release notes for ").Append(r.TagName).Append("\",");
            sb.Append("\"assets\":[");
            var first = true;
            var ver = r.TagName.StartsWith("v") ? r.TagName.Substring(1) : r.TagName;
            if (r.IncludeWinAsset)
            {
                if (!first) sb.Append(',');
                AppendAsset(sb, $"VPNRouter-v{ver}-win.zip", 25_000_000);
                sb.Append(',');
                AppendAsset(sb, $"VPNRouter-v{ver}-win.zip.sha256", 64);
                first = false;
            }
            if (r.IncludeLinuxAsset)
            {
                if (!first) sb.Append(',');
                AppendAsset(sb, $"VPNRouter-v{ver}-linux.tar.gz", 26_000_000);
                sb.Append(',');
                AppendAsset(sb, $"VPNRouter-v{ver}-linux.tar.gz.sha256", 64);
                first = false;
            }
            if (r.IncludeLiteAsset)
            {
                if (!first) sb.Append(',');
                AppendAsset(sb, $"VPNRouter-update-v{ver}-win.zip", 3_500_000);
                first = false;
            }
            sb.Append("]}");
        }
        sb.Append(']');
        return sb.ToString();

        static void AppendAsset(StringBuilder sb, string name, long size)
        {
            sb.Append('{');
            sb.Append("\"name\":\"").Append(name).Append("\",");
            sb.Append("\"size\":").Append(size).Append(',');
            sb.Append("\"browser_download_url\":\"https://github.com/PavelLizunov/VPNRouter/releases/download/synthetic/").Append(name).Append('"');
            sb.Append('}');
        }
    }

    private sealed record ReleaseShape(
        string TagName,
        bool Prerelease = false,
        bool IncludeWinAsset = true,
        bool IncludeLinuxAsset = true,
        bool IncludeLiteAsset = false);

    private sealed class NullInstaller : IDesktopInstaller
    {
        public static readonly NullInstaller Instance = new();

        public Task<string> DownloadAndStageAsync(
            UpdateSourceInfo info,
            IProgress<DownloadProgress>? progress,
            System.Threading.CancellationToken ct) =>
            throw new InvalidOperationException(
                "NullInstaller.DownloadAndStageAsync called — CheckAsync must not download.");

        public Task<bool> ApplyStagedAsync(
            UpdateSourceInfo info,
            string stagedPath,
            System.Threading.CancellationToken ct) =>
            throw new InvalidOperationException(
                "NullInstaller.ApplyStagedAsync called — CheckAsync must not apply.");
    }
}
