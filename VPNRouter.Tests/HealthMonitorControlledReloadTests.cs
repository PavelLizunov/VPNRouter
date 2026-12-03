using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class HealthMonitorControlledReloadTests
{
    private sealed class StubScanner : IProcessScanner
    {
        private readonly string[] _names;
        public int ScanCount { get; private set; }
        public StubScanner(params string[] names) => _names = names;
        public ScanResult ScanForProfile(Profile profile)
        {
            ScanCount++;
            return new ScanResult { ProcessNames = new List<string>(_names) };
        }
    }

    private sealed class StubFirewall : IFirewallManager
    {
        public int EnableCount { get; private set; }
        public int DisableCount { get; private set; }
        public int DeleteCount { get; private set; }
        public void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true) { }
        public void EnableBlockRules() => EnableCount++;
        public void DisableBlockRules() => DisableCount++;
        public void DeleteAllRules() => DeleteCount++;
        public void Dispose() { }
    }

    private static AppSettings Settings(string routingMode = "full", string routingAppsMode = "include",
        List<string>? includeApps = null, bool includeInitialized = false)
    {
        var settings = new AppSettings
        {
            App = new AppConfig
            {
                ConfigMode = "generated",
                RoutingMode = routingMode,
                RoutingAppsMode = routingAppsMode,
                RoutingAppsInclude = includeApps ?? new List<string>(),
                RoutingAppsIncludeInitialized = includeInitialized,
                BypassRussianTraffic = false,
            },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings(),
            Vless = new VlessConfig
            {
                Servers = new List<VlessServerEntry>
                {
                    new()
                    {
                        Name = "main", Server = "1.2.3.4", Port = 443, Uuid = "u",
                        Security = "reality",
                        Reality = new VlessRealityConfig { PublicKey = "k", ShortId = "ab" },
                    },
                },
            },
        };
        settings.Vless.ActiveServer = "main";
        return settings;
    }

    private static HealthMonitor Build(string[] scannerNames, out StubFirewall firewall,
        AppSettings? settings = null, string? clashApiSecret = null,
        Action<SingBoxManager>? configureSingBox = null, FakeHttpClient? http = null, IProcessRunner? runner = null) =>
        Build(scannerNames, out firewall, out _, settings, clashApiSecret, configureSingBox, http, runner);

    private static HealthMonitor Build(string[] scannerNames, out StubFirewall firewall,
        out StubScanner scanner, AppSettings? settings = null, string? clashApiSecret = null,
        Action<SingBoxManager>? configureSingBox = null, FakeHttpClient? http = null, IProcessRunner? runner = null)
    {
        var singBox = new SingBoxManager(
            new SingBoxSettings { ClashApi = "127.0.0.1:65535" }, http: http ?? new FakeHttpClient(), runner: runner);
        configureSingBox?.Invoke(singBox);
        firewall = new StubFirewall();
        scanner = new StubScanner(scannerNames);
        var monitor = new HealthMonitor(singBox, scanner, firewall,
            new MonitoringSettings { HealthCheckInterval = 3600, MaxRestartAttempts = 5, RestartOnFailure = true },
            api: new FakeSingBoxApi(), clashApiSecret: clashApiSecret);
        monitor.Start(new Profile { Name = "test" }, settings ?? Settings());
        return monitor;
    }

    private static void SetField(object target, string name, object? value) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static T GetField<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private static T? GetFieldOrNull<T>(object target, string name) where T : class =>
        (T?)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);

    private static void Rescan(HealthMonitor monitor) =>
        typeof(HealthMonitor).GetMethod("RescanProcesses", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(monitor, null);

    private static ConfigApplyState ApplyConfigWithRestart(HealthMonitor monitor, string configJson) =>
        (ConfigApplyState)typeof(HealthMonitor)
            .GetMethod("ApplyConfigWithRestart", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(monitor, new object?[] { configJson })!;

    private static void RunScheduledRestart(HealthMonitor monitor) =>
        typeof(HealthMonitor).GetMethod("RunScheduledRestart", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(monitor, new object?[] { CancellationToken.None });

    private static string GenerateRecoveryConfig(HealthMonitor monitor) =>
        (string)typeof(HealthMonitor)
            .GetMethod("GenerateConfigJson", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(monitor, new object?[] { new List<string>(), null })!;

    private static int DeferredKillSwitchLift(HealthMonitor monitor) =>
        GetField<int>(monitor, "_deferredBlockRuleDisable");

    [Fact]
    public void ProcessRescan_NeverRestartsLiveTunnelOrArmsKillSwitch()
    {
        using var monitor = Build(new[] { "new.exe" }, out var firewall, out var scanner,
            settings: Settings(routingMode: "split"));
        SetField(monitor, "_lastScan", new ScanResult { ProcessNames = new List<string> { "old.exe" } });
        var reloads = 0;
        monitor.ReloadOutcomeHookForTests = _ => { reloads++; return ConfigApplyState.Confirmed; };

        Rescan(monitor);

        Assert.Equal(1, scanner.ScanCount);
        Assert.Equal(0, reloads);
        Assert.Equal(0, firewall.EnableCount);
        Assert.Equal(0, firewall.DisableCount);
        Assert.Equal(0, DeferredKillSwitchLift(monitor));
        Assert.Equal(new[] { "old.exe", "new.exe" }, GetField<ScanResult>(monitor, "_lastScan").ProcessNames);
    }

    [Fact]
    public void ProcessRescan_RetainsPreviouslyTrackedProcessesWhenChildExits()
    {
        using var monitor = Build(new[] { "still-running.exe" }, out var firewall,
            settings: Settings(routingMode: "split"));
        SetField(monitor, "_lastScan",
            new ScanResult { ProcessNames = new List<string> { "still-running.exe", "exited-child.exe" } });
        var reloads = 0;
        monitor.ReloadOutcomeHookForTests = _ => { reloads++; return ConfigApplyState.Confirmed; };

        Rescan(monitor);

        Assert.Equal(0, reloads);
        Assert.Equal(0, firewall.EnableCount);
        Assert.Equal(
            new[] { "still-running.exe", "exited-child.exe" },
            GetField<ScanResult>(monitor, "_lastScan").ProcessNames);
    }

    [Theory]
    [InlineData("full", "include", false, false)]
    [InlineData("split", "exclude", false, false)]
    [InlineData("split", "include", true, false)]
    [InlineData("split", "include", false, true)]
    public void ProcessRescan_SkipsScanWhenModeDoesNotUseDynamicProfileScan(
        string routingMode, string routingAppsMode, bool withExplicitApps, bool includeInitialized)
    {
        var settings = Settings(
            routingMode: routingMode,
            routingAppsMode: routingAppsMode,
            includeApps: withExplicitApps ? new List<string> { "chrome.exe" } : null,
            includeInitialized: includeInitialized);
        using var monitor = Build(new[] { "new.exe" }, out var firewall, out var scanner, settings: settings);
        var previous = new ScanResult { ProcessNames = new List<string> { "old.exe" } };
        SetField(monitor, "_lastScan", previous);
        var reloads = 0;
        monitor.ReloadOutcomeHookForTests = _ => { reloads++; return ConfigApplyState.Confirmed; };

        Rescan(monitor);
        monitor.OnNewProcessDetected("new");

        Assert.Equal(0, scanner.ScanCount);
        Assert.Equal(0, reloads);
        Assert.Equal(0, firewall.EnableCount);
        Assert.Same(previous, GetField<ScanResult>(monitor, "_lastScan"));
        Assert.Null(GetFieldOrNull<Timer>(monitor, "_debounceTimer"));
    }

    [Fact]
    public void OnNewProcessDetected_MatchesWindowsExeSuffixWithoutSchedulingDebounce()
    {
        using var monitor = Build(new[] { "chrome.exe" }, out _, settings: Settings(routingMode: "split"));
        SetField(monitor, "_lastScan", new ScanResult { ProcessNames = new List<string> { "chrome.exe" } });

        monitor.OnNewProcessDetected("chrome");
        Assert.Null(GetFieldOrNull<Timer>(monitor, "_debounceTimer"));

        monitor.OnNewProcessDetected("Discord");
        Assert.NotNull(GetFieldOrNull<Timer>(monitor, "_debounceTimer"));
    }

    [Fact]
    public void ConfirmedControlledRestart_ReleasesKillSwitchImmediately()
    {
        using var monitor = Build(new[] { "new.exe" }, out var firewall);
        monitor.ReloadOutcomeHookForTests = _ => ConfigApplyState.Confirmed;

        var state = ApplyConfigWithRestart(monitor, "{}");

        Assert.Equal(ConfigApplyState.Confirmed, state);
        Assert.Equal(1, firewall.EnableCount);
        Assert.Equal(1, firewall.DisableCount);
        Assert.Equal(0, DeferredKillSwitchLift(monitor));
        Assert.Null(GetFieldOrNull<string>(monitor, "_pendingConfigConfirmation"));
        Assert.True(GetField<DateTime>(monitor, "_lastFullRestart") > DateTime.MinValue);
    }

    [Fact]
    public void RecoveryStartedButUnconfirmed_DefersKillSwitchLift()
    {
        using var monitor = Build(new[] { "new.exe" }, out var firewall);
        monitor.ReloadOutcomeHookForTests = _ => ConfigApplyState.StartedUnconfirmed;

        RunScheduledRestart(monitor);

        Assert.Equal(1, firewall.EnableCount);
        Assert.Equal(0, firewall.DisableCount);
        Assert.Equal(1, DeferredKillSwitchLift(monitor));
        Assert.NotNull(GetField<string?>(monitor, "_pendingConfigConfirmation"));
        Assert.True(GetField<DateTime>(monitor, "_lastFullRestart") > DateTime.MinValue);
        Assert.Equal(new[] { "new.exe" }, GetField<ScanResult>(monitor, "_lastScan").ProcessNames);
    }

    [Fact]
    public void FailoverRetirement_RechecksAdmissionInsideMonitorWorkAndKeepsTheSameChild()
    {
        var directory = Directory.CreateTempSubdirectory("vpnrouter-retire-admission-");
        try
        {
            var path = Path.Combine(directory.FullName, "config.yaml");
            var journal = new SubscriptionRejectionJournal(path);
            var feed = new SubscriptionEntry { Url = "https://fixture.invalid/failover" };
            bool Admitted() => !journal.IsCacheRevoked(feed.Url, null);
            using var handle = new FakeProcessHandle(18342);
            var runner = new FakeProcessRunner();
            using var manager = new SingBoxManager(new SingBoxSettings(), runner: runner);
            var firewall = new StubFirewall();
            using var monitor = new HealthMonitor(manager, new StubScanner(), firewall,
                new MonitoringSettings { HealthCheckInterval = 3600 }, api: new FakeSingBoxApi());
            monitor.Start(new Profile { Name = "test" }, Settings());
            SetField(manager, "_handle", handle);

            try
            {
                Assert.True(Admitted());
                Assert.Throws<TunnelLaunchRejectedException>(() => monitor.TryRetireForFailover(() =>
                {
                    new SubscriptionRejectionJournal(path).Record(new(feed, [], feed, true, "fixture"));
                    return manager.TryRetireForReplacement(expectedChild: null, CancellationToken.None, Admitted);
                }));
                Assert.True(monitor.IsMonitoring(manager));
                Assert.Same(handle, manager.OwnedProcessHandle);
                Assert.False(handle.HasExited);
                Assert.Equal(0, handle.KillCallCount);
                Assert.Empty(runner.StartCalls);
                Assert.Equal(0, firewall.DisableCount);
                Assert.Equal(0, firewall.DeleteCount);
            }
            finally
            {
                SetField(manager, "_handle", null);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void RefusedFallbackRestart_DoesNotAdvanceScanOrScheduleFirewallRelease()
    {
        var directory = Directory.CreateTempSubdirectory("vpnrouter-fallback-admission-");
        try
        {
            var path = Path.Combine(directory.FullName, "config.yaml");
            var journal = new SubscriptionRejectionJournal(path);
            var feed = new SubscriptionEntry { Url = "https://fixture.invalid/recovery" };
            var checks = 0;
            var admissions = 0;
            var runner = new FakeProcessRunner().OnRun(request => request.Arguments.FirstOrDefault() == "check", _ =>
            {
                var code = ++checks == 1 ? 0 : 1;
                if (code != 0) new SubscriptionRejectionJournal(path).Record(new(feed, [], feed, true, "fixture"));
                return Task.FromResult(new ProcessResult(code, "", "", TimeSpan.Zero, false));
            });
            using var monitor = Build(new[] { "new.exe" }, out var firewall, runner: runner);
            var manager = GetField<SingBoxManager>(monitor, "_singBox");
            var previousScan = new ScanResult { ProcessNames = ["old.exe"] };
            var spawnGeneration = manager.SpawnGeneration;
            var lastRestart = GetField<DateTime>(monitor, "_lastFullRestart");
            SetField(monitor, "_lastScan", previousScan);
            SetField(monitor, "_deferredBlockRuleDisable", 1);
            SetField(manager, "_ownsTunLock", true);
            monitor.AcceptedImportJson = """
                {"outbounds":[{"type":"vless","tag":"proxy","server":"example.invalid","server_port":443,"uuid":"fixture"}]}
                """;
            manager.MayRestartAcceptedTunnel = () =>
            {
                admissions++;
                return !journal.IsCacheRevoked(feed.Url, null);
            };

            try
            {
                RunScheduledRestart(monitor);
                Assert.Equal(2, checks);
                Assert.Equal(1, admissions);
                Assert.Equal(spawnGeneration, manager.SpawnGeneration);
                Assert.Empty(runner.StartCalls);
                Assert.Same(previousScan, GetField<ScanResult>(monitor, "_lastScan"));
                Assert.Equal(lastRestart, GetField<DateTime>(monitor, "_lastFullRestart"));
                Assert.Equal(1, firewall.EnableCount);
                Assert.Equal(0, firewall.DisableCount);
                Assert.Equal(0, firewall.DeleteCount);
                Assert.Equal(0, DeferredKillSwitchLift(monitor));
            }
            finally
            {
                SetField(manager, "_ownsTunLock", false);
                manager.Dispose();
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void UnstartedControlledRestart_KeepsKillSwitchArmedWhenPriorRuntimeIsNotConfirmed()
    {
        using var monitor = Build(new[] { "new.exe" }, out var firewall);
        monitor.ReloadOutcomeHookForTests = _ => ConfigApplyState.NotStarted;

        var state = ApplyConfigWithRestart(monitor, "{}");

        Assert.Equal(ConfigApplyState.NotStarted, state);
        Assert.Equal(1, firewall.EnableCount);
        Assert.Equal(0, firewall.DisableCount);
        Assert.Equal(0, DeferredKillSwitchLift(monitor));
    }

    [Fact]
    public void UnstartedControlledRestart_ReleasesKillSwitchWhenPriorRuntimeIsConfirmedLive()
    {
        var http = new FakeHttpClient().Setup("/configs", "{}");
        using var monitor = Build(new[] { "new.exe" }, out var firewall, http: http,
            configureSingBox: manager =>
            {
                var handle = new FakeProcessHandle(pid: 4242);
                SetField(manager, "_handle", handle);
                SetField(manager, "_macPrivilegeLaunchId", "fixture-launch");
                typeof(SingBoxManager).GetProperty(nameof(SingBoxManager.State))!
                    .GetSetMethod(nonPublic: true)!
                    .Invoke(manager, new object[] { SingBoxState.Running });
            });
        monitor.ReloadOutcomeHookForTests = _ => ConfigApplyState.NotStarted;

        var state = ApplyConfigWithRestart(monitor, "{}");

        Assert.Equal(ConfigApplyState.NotStarted, state);
        Assert.Equal(1, firewall.EnableCount);
        Assert.Equal(1, firewall.DisableCount);
        Assert.Equal(0, DeferredKillSwitchLift(monitor));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    public void RecoveryConfig_ReusesActiveControllerSecret(string configuredSecret)
    {
        const string activeSecret = "0123456789abcdef0123456789abcdef";
        var settings = Settings();
        settings.SingBox.ClashApiSecret = configuredSecret;
        using var monitor = Build(new[] { "new.exe" }, out _, settings: settings,
            clashApiSecret: activeSecret);

        var json = GenerateRecoveryConfig(monitor);

        using var document = JsonDocument.Parse(json);
        Assert.Equal(activeSecret, document.RootElement
            .GetProperty("experimental").GetProperty("clash_api").GetProperty("secret").GetString());
    }

    [Fact]
    public void RecoveryConfigPin_ReplacesBlankControllerSecretInRecoveredCustomDocument()
    {
        const string activeSecret = "0123456789abcdef0123456789abcdef";
        using var monitor = Build(new[] { "new.exe" }, out _, clashApiSecret: activeSecret);
        var pin = typeof(HealthMonitor)
            .GetMethod("PinActiveControllerSecret", BindingFlags.Instance | BindingFlags.NonPublic)!;

        var output = (string)pin.Invoke(monitor,
            new object?[] { """{"experimental":{"clash_api":{"secret":""}},"outbounds":[]}""" })!;

        using var document = JsonDocument.Parse(output);
        Assert.Equal(activeSecret, document.RootElement
            .GetProperty("experimental").GetProperty("clash_api").GetProperty("secret").GetString());
    }

    [Fact]
    public void AttemptRestart_NeverLiftsKillSwitchBlockRules()
    {
        var source = ReadHealthMonitorSource();
        var start = source.IndexOf("private void AttemptRestart()", StringComparison.Ordinal);
        Assert.True(start >= 0, "AttemptRestart is missing");
        var end = source.IndexOf("internal bool RunTunOrphanRecoveryCleanup", start, StringComparison.Ordinal);
        Assert.True(end > start, "AttemptRestart end marker is missing");
        var body = source[start..end];

        Assert.Contains("ApplyConfigWithProtection", body, StringComparison.Ordinal);
        Assert.DoesNotContain("DisableBlockRules", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ReloadConfigAsync", body, StringComparison.Ordinal);
    }

    private static string ReadHealthMonitorSource()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 10 && directory != null; depth++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "VPNRouter.Core", "Services", "HealthMonitor.cs");
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException("HealthMonitor.cs");
    }
}
