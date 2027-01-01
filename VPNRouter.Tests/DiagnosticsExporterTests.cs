using System.IO.Compression;
using VPNRouter.Core;
using VPNRouter.Core.Services.Diagnostics;
using Xunit;

namespace VPNRouter.Tests;

public sealed class DiagnosticsExporterTests
{
    private const string Uuid = "2d54442d-158f-49e2-b225-67ba1a5b77f4";
    private const string Password = "superSecretPass123";
    private const string ShortId = "deadbeef01";
    private const string SubToken = "SECRETTOKEN123456";
    private const string LogSecret = "vless://2d54442d-158f-49e2-b225-67ba1a5b77f4@9.9.9.9:443";

    [Fact]
    public void CreatePowerShellStartInfo_UsesSystemExecutableWorkingDirectoryAndModulePath()
    {
        var windows = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "fixture-windows"));
        var system = Path.Combine(windows, "System32");
        var shellDir = Path.Combine(system, "WindowsPowerShell", "v1.0");
        const string script = "Get-Process";

        var start = DiagnosticsExporter.CreatePowerShellStartInfo(system, script);

        Assert.Equal(Path.Combine(shellDir, "powershell.exe"), start.FileName);
        Assert.Equal(system, start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
        Assert.Equal(Path.Combine(shellDir, "Modules"), start.Environment["PSModulePath"]);
        Assert.Equal(string.Join(';', system, windows, Path.Combine(system, "Wbem"), shellDir),
            start.Environment["PATH"]);
        Assert.Equal(new[] { "ComSpec", "PATH", "PATHEXT", "PSModulePath", "SystemDrive", "SystemRoot", "WINDIR" },
            start.Environment.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script },
            start.ArgumentList);
    }

    [Fact]
    public void Export_ProducesZip_WithNoSecretsAndExpectedEntries()
    {
        var previous = AppPaths.DataDir;
        var dataDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-test-" + Guid.NewGuid().ToString("N"));
        var outDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-out-" + Guid.NewGuid().ToString("N"));

        try
        {
            AppPaths.OverrideDataDir(dataDir);
            AppPaths.EnsureDirectories();

            File.WriteAllText(AppPaths.ConfigYamlPath, $@"
app:
  config_mode: subscribe
  subscriptions:
    - name: main
      url: https://ninitux.com/api/v1/app/config/{SubToken}
      enabled: true
vless:
  servers:
    - name: srv1
      server: 1.2.3.4
      port: 443
      uuid: {Uuid}
      password: {Password}
      server_name: www.microsoft.com
");

            File.WriteAllText(AppPaths.CurrentConfigPath, $@"{{
  ""outbounds"": [ {{ ""type"": ""vless"", ""tag"": ""proxy"", ""server"": ""1.2.3.4"",
    ""uuid"": ""{Uuid}"", ""tls"": {{ ""reality"": {{ ""short_id"": ""{ShortId}"" }} }} }} ],
  ""route"": {{ ""final"": ""direct"" }}
}}");

            File.WriteAllText(Path.Combine(AppPaths.LogsDir, "vpnrouter20260602.log"),
                $"2026-06-02 00:00:00 [INF] connecting {LogSecret} ok\n");
            File.WriteAllText(AppPaths.SingBoxLogPath, "Core log entry\n");

            const string legacyEndpoint = "previous-private-transport.example";
            File.WriteAllText(Path.Combine(AppPaths.LogsDir, "slipstream.log"), legacyEndpoint);
            File.WriteAllText(Path.Combine(AppPaths.LogsDir, "slipstream.log.prev"), legacyEndpoint);
            File.WriteAllText(Path.Combine(AppPaths.LogsDir, "slipstream-events.log"), legacyEndpoint);

            var newestBackup = Path.Combine(AppPaths.DataDir, "config.yaml.unloadable-20260815-120000");
            const string backupFirstFragment = "backup-fixture-first-line";
            const string backupSecondFragment = "backup-fixture-second-line";
            File.WriteAllText(newestBackup, $"""
                app:
                  password: |
                    {backupFirstFragment}
                    {backupSecondFragment}
                  invalid: [
                """);
            File.SetLastWriteTimeUtc(newestBackup, new DateTime(2026, 8, 15, 12, 0, 0, DateTimeKind.Utc));
            for (var i = 1; i <= 5; i++)
            {
                var olderBackup = Path.Combine(AppPaths.DataDir, $"config.yaml.invalid-2026080{i}-120000");
                File.WriteAllText(olderBackup, "app:\n  config_mode: generated\n");
                File.SetLastWriteTimeUtc(olderBackup, new DateTime(2026, 8, i, 12, 0, 0, DateTimeKind.Utc));
            }

            var result = DiagnosticsExporter.Export(
                new DateTime(2026, 6, 2, 1, 2, 3), connected: false, destinationDir: outDir);

            Assert.True(File.Exists(result.ZipPath), "diagnostics zip should exist");
            Assert.EndsWith("VPNRouter-diagnostics-20260602-010203.zip", result.ZipPath);
            var original = File.ReadAllBytes(result.ZipPath);
            var repeated = DiagnosticsExporter.Export(
                new DateTime(2026, 6, 2, 1, 2, 3), connected: true, destinationDir: outDir);
            Assert.EndsWith("VPNRouter-diagnostics-20260602-010203-2.zip", repeated.ZipPath);
            Assert.Equal(original, File.ReadAllBytes(result.ZipPath));
            using (var repeatedZip = ZipFile.OpenRead(repeated.ZipPath))
                Assert.NotNull(repeatedZip.GetEntry("README.txt"));
            Assert.Empty(Directory.EnumerateFiles(outDir, ".vpnrouter-*.tmp"));

            var all = new System.Text.StringBuilder();
            var entryNames = new List<string>();
            using (var zip = ZipFile.OpenRead(result.ZipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    entryNames.Add(entry.Name);
                    using var sr = new StreamReader(entry.Open());
                    var content = sr.ReadToEnd();
                    if (entry.Name == "config.unloadable-20260815-120000.redacted.yaml")
                        Assert.Equal(DiagnosticsRedactor.OmittedOnParseFailure, content);
                    all.Append(content);
                }
            }
            var bundle = all.ToString();

            Assert.DoesNotContain(Uuid, bundle);
            Assert.DoesNotContain(Password, bundle);
            Assert.DoesNotContain(ShortId, bundle);
            Assert.DoesNotContain(SubToken, bundle);
            Assert.DoesNotContain(LogSecret, bundle);
            Assert.DoesNotContain(legacyEndpoint, bundle);
            Assert.DoesNotContain(backupFirstFragment, bundle);
            Assert.DoesNotContain(backupSecondFragment, bundle);
            Assert.Contains("Core log entry", bundle);
            Assert.DoesNotContain(entryNames, name => name.StartsWith("slipstream", StringComparison.OrdinalIgnoreCase));

            Assert.Contains("README.txt", entryNames);
            Assert.Contains("summary.txt", entryNames);
            Assert.Contains("windows-services.txt", entryNames);
            Assert.Contains("antivirus-integrity.txt", entryNames);
            Assert.Contains("config.redacted.yaml", entryNames);
            Assert.Contains("current.redacted.json", entryNames);
            Assert.Contains("vpnrouter20260602.log", entryNames);
            Assert.Contains("singbox-tail.log", entryNames);
            Assert.Contains("config.unloadable-20260815-120000.redacted.yaml", entryNames);
            Assert.Equal(5, entryNames.Count(n =>
                n.StartsWith("config.unloadable-", StringComparison.Ordinal) ||
                n.StartsWith("config.invalid-", StringComparison.Ordinal)));
            Assert.DoesNotContain("config.invalid-20260801-120000.redacted.yaml", entryNames);

            Assert.Contains("1.2.3.4", bundle);
            Assert.Contains("www.microsoft.com", bundle);
            Assert.Contains(AppVersion.Version, bundle);
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            TryDelete(dataDir);
            TryDelete(outDir);
        }
    }

    [Fact]
    public void Export_IncludesCrashReportsAndAnIndexOfShutdownMarkers_WithoutSecrets()
    {
        var previous = AppPaths.DataDir;
        var dataDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-crash-" + Guid.NewGuid().ToString("N"));
        var outDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-crash-out-" + Guid.NewGuid().ToString("N"));

        try
        {
            AppPaths.OverrideDataDir(dataDir);
            AppPaths.EnsureDirectories();
            File.WriteAllText(Path.Combine(AppPaths.LogsDir, "vpnrouter20261002.log"), "2026-10-02 00:00:00 [INF] started\n");

            var crashes = Path.Combine(AppPaths.DataDir, "crashes");
            Directory.CreateDirectory(crashes);
            for (var i = 1; i <= 7; i++)
            {
                var report = Path.Combine(crashes, $"crash-2026100{i}-120000-000.txt");
                File.WriteAllText(report, $"VPNRouter crash report {i}\nSystem.InvalidOperationException: Visual was invalidated during the render pass\nconnecting {LogSecret}\n");
                File.SetLastWriteTimeUtc(report, new DateTime(2026, 10, i, 12, 0, 0, DateTimeKind.Utc));
            }
            File.WriteAllText(Path.Combine(crashes, "shutdown-20261001-120000-000.txt"), "graceful\n");

            var result = DiagnosticsExporter.Export(new DateTime(2026, 10, 2, 11, 43, 52), connected: false, destinationDir: outDir);

            var names = new List<string>();
            var all = new System.Text.StringBuilder();
            using (var zip = ZipFile.OpenRead(result.ZipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    names.Add(entry.Name);
                    using var sr = new StreamReader(entry.Open());
                    all.Append(sr.ReadToEnd());
                }
            }

            Assert.Contains("crash-index.txt", names);
            Assert.Equal(DiagnosticsExporter.MaxCrashReports, names.Count(n => n.StartsWith("crash-2026", StringComparison.Ordinal)));
            Assert.Contains("crash-20261007-120000-000.txt", names);
            Assert.DoesNotContain("crash-20261001-120000-000.txt", names);
            Assert.Contains("shutdown-20261001-120000-000.txt", all.ToString());
            Assert.Contains("Visual was invalidated during the render pass", all.ToString());
            Assert.DoesNotContain(LogSecret, all.ToString());
            Assert.DoesNotContain(Uuid, all.ToString());
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            TryDelete(dataDir);
            TryDelete(outDir);
        }
    }

    [Fact]
    public void Export_SummaryIncludesMemoryTelemetry_WithoutSecrets()
    {
        var previous = AppPaths.DataDir;
        var dataDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-mem-" + Guid.NewGuid().ToString("N"));
        var outDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-mem-out-" + Guid.NewGuid().ToString("N"));

        try
        {
            AppPaths.OverrideDataDir(dataDir);
            AppPaths.EnsureDirectories();
            File.WriteAllText(AppPaths.ConfigYamlPath, $"vless:\n  servers:\n    - uuid: {Uuid}\n      password: {Password}\n");

            var result = DiagnosticsExporter.Export(
                new DateTime(2026, 11, 25, 12, 0, 0), connected: false, destinationDir: outDir);

            string? summary = null;
            using (var zip = ZipFile.OpenRead(result.ZipPath))
            {
                var summaryEntry = zip.GetEntry("summary.txt");
                Assert.NotNull(summaryEntry);
                using var sr = new StreamReader(summaryEntry!.Open());
                summary = sr.ReadToEnd();
            }

            Assert.NotNull(summary);
            Assert.Contains("──── Memory ────", summary);
            Assert.Contains("WorkingSet=", summary);
            Assert.Contains("PrivateMemory=", summary);
            Assert.Contains("ManagedGC=", summary);
            Assert.Contains("GCCommitted=", summary);
            Assert.Contains("GC(Gen0=", summary);
            Assert.DoesNotContain(Uuid, summary);
            Assert.DoesNotContain(Password, summary);
            Assert.DoesNotContain(SubToken, summary);
            Assert.DoesNotContain(LogSecret, summary);
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            TryDelete(dataDir);
            TryDelete(outDir);
        }
    }

    [Fact]
    public void Export_IncludesInstallUpdateLogBootstrapLaunchErrorAndUpdateState_WithoutSecrets()
    {
        var previous = AppPaths.DataDir;
        var previousInstallOverride = DiagnosticsExporter.WindowsInstallDirOverride;
        var previousTempOverride = DiagnosticsExporter.TempDirOverride;
        var dataDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-upd-data-" + Guid.NewGuid().ToString("N"));
        var installDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-upd-inst-" + Guid.NewGuid().ToString("N"));
        var tempDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-upd-tmp-" + Guid.NewGuid().ToString("N"));
        var outDir = Path.Combine(Path.GetTempPath(), "vpnrouter-diag-upd-out-" + Guid.NewGuid().ToString("N"));

        try
        {
            AppPaths.OverrideDataDir(dataDir);
            AppPaths.EnsureDirectories();
            Directory.CreateDirectory(installDir);
            Directory.CreateDirectory(Path.Combine(installDir, "app.bak"));
            Directory.CreateDirectory(tempDir);
            DiagnosticsExporter.WindowsInstallDirOverride = () => installDir;
            DiagnosticsExporter.TempDirOverride = () => tempDir;

            File.WriteAllText(Path.Combine(installDir, "update.log"),
                $"[2026-12-17T00:00:00Z] Windows update publisher started\nERROR: xcopy failed {LogSecret}\n");
            File.WriteAllText(Path.Combine(installDir, ".update-installed-version"),
                "2026-12-17T00:00:00Z\n2.53.0\n");
            File.WriteAllText(Path.Combine(installDir, "app.bak.id"),
                "0123456789abcdef0123456789abcdef");
            File.WriteAllText(Path.Combine(installDir, "rollback-0123456789abcdef0123456789abcdef-1.log"),
                $"Rollback GUI exited without confirming launch {LogSecret}\n");
            File.WriteAllText(Path.Combine(tempDir, "vpnrouter-bootstrap.log"),
                $"bootstrap copy failed {LogSecret}\n");
            File.WriteAllText(Path.Combine(tempDir, "vpnrouter-update-1234.log"),
                $"FAIL: ditto copy {LogSecret}\n");
            File.WriteAllText(Path.Combine(tempDir, "vpnrouter-update-unrelated.log"), "unrelated");
            File.WriteAllText(Path.Combine(AppPaths.LogsDir, "update-relaunch.log"), $"relaunch failed {LogSecret}\n");
            if (OperatingSystem.IsLinux())
                File.CreateSymbolicLink(Path.Combine(tempDir, "vpnrouter-update-4321.log"),
                    Path.Combine(tempDir, "vpnrouter-update-unrelated.log"));
            File.WriteAllText(Path.Combine(AppPaths.LogsDir, "vpnrouter-launch-error.log"),
                $"elevation denied {LogSecret}\n");
            File.WriteAllText(Path.Combine(AppPaths.DataDir, "launch-counter.json"),
                "{\"consecutiveFailures\":2,\"lastFailureType\":\"rollback\"}\n");
            File.WriteAllText(Path.Combine(AppPaths.DataDir, "self-repair-marker"),
                "2026-12-17T00:00:00Z\n");

            var result = DiagnosticsExporter.Export(
                new DateTime(2026, 12, 17, 1, 0, 0), connected: false, destinationDir: outDir);

            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var zip = ZipFile.OpenRead(result.ZipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    using var sr = new StreamReader(entry.Open());
                    entries[entry.Name] = sr.ReadToEnd();
                }
            }

            Assert.True(entries.ContainsKey("update-install.log"), "Windows install update.log must be exported.");
            Assert.Contains("xcopy failed", entries["update-install.log"]);
            Assert.True(entries.ContainsKey("rollback-0123456789abcdef0123456789abcdef-1.log"), "Windows rollback log must be exported.");
            Assert.Contains("Rollback GUI exited without confirming launch", entries["rollback-0123456789abcdef0123456789abcdef-1.log"]);
            Assert.True(entries.ContainsKey("bootstrap.log"), "vpnrouter-bootstrap.log must be exported.");
            Assert.Contains("bootstrap copy failed", entries["bootstrap.log"]);
            Assert.True(entries.ContainsKey("launch-error.log"), "vpnrouter-launch-error.log must be exported.");
            Assert.Contains("elevation denied", entries["launch-error.log"]);
            Assert.True(entries.ContainsKey("launch-counter.json"), "launch-counter.json must be exported.");
            Assert.Contains("\"consecutiveFailures\":2", entries["launch-counter.json"]);
            Assert.True(entries.ContainsKey("vpnrouter-update-1234.log"), "legacy macOS temp update log must be exported.");
            Assert.Contains("FAIL: ditto copy", entries["vpnrouter-update-1234.log"]);
            Assert.False(entries.ContainsKey("vpnrouter-update-unrelated.log"));
            Assert.False(entries.ContainsKey("vpnrouter-update-4321.log"));
            Assert.Contains("relaunch failed", entries["update-relaunch.log"]);

            var summary = entries["summary.txt"];
            Assert.Contains("──── Update state ────", summary);
            Assert.Contains("InstallReceipt:", summary);
            Assert.Contains("prev=2.53.0", summary);
            Assert.Contains("SelfRepairMarker:  present", summary);
            Assert.Contains("BackupSnapshot:    present", summary);
            Assert.Contains("BackupSnapshotId:  present", summary);
            Assert.Contains("InstallUpdateLog:  present", summary);

            var combined = string.Concat(entries.Values);
            Assert.DoesNotContain(LogSecret, combined);
            Assert.DoesNotContain(Uuid, combined);
        }
        finally
        {
            DiagnosticsExporter.WindowsInstallDirOverride = previousInstallOverride;
            DiagnosticsExporter.TempDirOverride = previousTempOverride;
            AppPaths.OverrideDataDir(previous);
            TryDelete(dataDir);
            TryDelete(installDir);
            TryDelete(tempDir);
            TryDelete(outDir);
        }
    }

    [Fact]
    public void AppendLaunchDiagnostic_WritesRedactedEntryToLaunchErrorLog()
    {
        var previous = AppPaths.DataDir;
        var dataDir = Path.Combine(Path.GetTempPath(), "vpnrouter-launch-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            AppPaths.OverrideDataDir(dataDir);
            AppPaths.EnsureDirectories();

            VPNRouter.App.Program.AppendLaunchDiagnostic("health", $"Rollback refused for {LogSecret}");

            var logPath = Path.Combine(AppPaths.LogsDir, "vpnrouter-launch-error.log");
            Assert.True(File.Exists(logPath));
            var content = File.ReadAllText(logPath);
            Assert.Contains("[health]", content);
            Assert.Contains("Rollback refused for", content);
            Assert.DoesNotContain(LogSecret, content);
            Assert.DoesNotContain(Uuid, content);
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            TryDelete(dataDir);
        }
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }
}
