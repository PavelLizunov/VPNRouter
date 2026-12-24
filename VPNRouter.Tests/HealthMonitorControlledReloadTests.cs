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
