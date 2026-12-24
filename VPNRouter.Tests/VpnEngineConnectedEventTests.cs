#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using VPNRouter.App.ViewModels;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class VpnEngineConnectedEventTests
{
    private sealed class StubProcessScanner : IProcessScanner
    {
        public ScanResult ScanForProfile(Profile profile) => new();
    }

    private sealed class StubFirewallManager : IFirewallManager
    {
        public void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true) { }
        public void EnableBlockRules() { }
        public void DisableBlockRules() { }
        public void DeleteAllRules() { }
        public void Dispose() { }
    }

    private sealed class StubProcessMonitor : IProcessMonitor
    {
        public event EventHandler<ProcessEventArgs>? ProcessStarted;
        public event EventHandler<ProcessEventArgs>? ProcessStopped;
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
        public void RaiseDummy()
        {
            ProcessStarted?.Invoke(this, new());
            ProcessStopped?.Invoke(this, new());
        }
    }

    private static void SetField(object target, string name, object? value)
    {
        var type = target.GetType();
        var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? type.GetField($"<{name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? (name.StartsWith('_') && name.Length > 1
                ? type.GetField($"<{char.ToUpperInvariant(name[1])}{name[2..]}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                : null);
        if (field is null)
            throw new InvalidOperationException($"Field '{name}' not found on {type.FullName}.");
        field.SetValue(target, value);
    }

#pragma warning disable CS0618
    private static VpnEngine BuildIdleEngine() =>
        new VpnEngine(
            scanner: new StubProcessScanner(),
            firewallFactory: () => new StubFirewallManager(),
            monitorFactory: () => new StubProcessMonitor(),
            logger: null,
            dnsHardening: new NullWindowsDnsHardening(),
            splitDriver: new FakeSplitTunnelDriver());
#pragma warning restore CS0618

    private static (SingBoxManager manager, FakeProcessHandle handle) CreateFakeManager(int pid)
    {
        var fakeRunner = new FakeProcessRunner();
        var fakeHandle = new FakeProcessHandle(pid);
        fakeRunner.OnStart(_ => true, _ => fakeHandle);

        var fakeHttp = new FakeHttpClient();

        var singBoxSettings = new SingBoxSettings { ClashApi = "127.0.0.1:9090" };
        var manager = new SingBoxManager(singBoxSettings, logger: null, http: fakeHttp, runner: fakeRunner);
        SetField(manager, "_handle", fakeHandle);
        typeof(SingBoxManager).GetProperty("State", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(manager, SingBoxState.Running);
        SetField(manager, "State", SingBoxState.Running);
        return (manager, fakeHandle);
    }

    private static FakeHttpClient GetFakeHttp(SingBoxManager manager)
    {
        var field = typeof(SingBoxManager).GetField("_http", BindingFlags.Instance | BindingFlags.NonPublic);
        return (FakeHttpClient)field!.GetValue(manager)!;
    }

    private static void SafeDetach(VpnEngine engine)
    {
        SetField(engine, "_singBox", null);
    }

    private static object BuildHostAdapter(VpnEngine engine)
    {
        var hostType = typeof(VpnEngine).GetNestedType(
            "VpnEngineStartupHost",
            BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                "VpnEngine.VpnEngineStartupHost nested type not found. " +
                "Has it been renamed in a refactor?");
        return Activator.CreateInstance(
            hostType,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
            binder: null,
            args: new object?[] { engine, null },
            culture: null)
            ?? throw new InvalidOperationException(
                "Could not construct VpnEngineStartupHost via reflection.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HealthReplacement_RequiresSameChildTagsAndWorkingProxy(bool deferred)
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "The macOS helper owns a separate launch identity.");
        using var session = new CancellationTokenSource();
        using var engine = BuildIdleEngine();
        SetField(engine, "_sessionCts", session);
        var host = (IStartupHost)BuildHostAdapter(engine);
        var (manager, original) = CreateFakeManager(32101);
        GetFakeHttp(manager).Setup("/configs", "{}");
        host.SetSingBoxManager(manager);
        host.OnSingBoxStarted(original.Pid);
        host.OnConnected(original.Pid);
        var originalReady = engine.CaptureReadinessGuard(original.Pid);
        Assert.True(originalReady());
        var api = new FakeSingBoxApi { ProxyDelayMs = null };
        using var monitor = new HealthMonitor(manager, new StubProcessScanner(), new StubFirewallManager(),
            new MonitoringSettings { HealthCheckInterval = 3600 }, api: api);
        var events = new List<int>();
        engine.ReplacementVerified += events.Add;
        host.SetHealthMonitor(monitor);
        monitor.Start(new Profile(), new AppSettings());
        using var child = new FakeProcessHandle(32102)
        {
            SnapshotStub = new ProcessSnapshot(1024, TimeSpan.Zero, DateTime.UtcNow)
        };
        monitor.ReloadOutcomeHookForTests = _ =>
        {
            SetField(manager, "_handle", child);
            host.OnSingBoxStarted(child.Pid);
            return deferred ? ConfigApplyState.StartedUnconfirmed : ConfigApplyState.Confirmed;
        };
        void Tick() => typeof(HealthMonitor).GetMethod("OnHealthTick", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(monitor, [null]);
        try
        {
            SetField(engine, "_warmupConfirmed", false);
            typeof(HealthMonitor).GetMethod("ApplyConfigWithRestart", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(monitor, ["{}"]);
            Assert.False(originalReady());
            Assert.Empty(events);
            Tick();
            Assert.Empty(events);
            var targets = new List<string>();
            api.ProxyDelayForUrl = target =>
            {
                targets.Add(target);
                return deferred && target == DeepVerifyConstants.ProbeUrl ? null : 54;
            };
            Tick();
            Assert.Equal(child.Pid, Assert.Single(events));
            Assert.Equal(deferred
                ? new[] { DeepVerifyConstants.ProbeUrl, DeepVerifyConstants.NoContentProbeUrl }
                : new[] { DeepVerifyConstants.ProbeUrl }, targets);
            Assert.True(engine.CaptureReadinessGuard(child.Pid)());
            Assert.False(host.IsCurrentStart(child.Pid));
            Tick();
            Assert.Single(events);
            session.Cancel();
            monitor.ReplacementVerified!.Invoke(child);
            Assert.Single(events);
            Assert.False(engine.CaptureReadinessGuard(child.Pid)());
        }
        finally
        {
            SetField(engine, "_healthMonitor", null);
            SafeDetach(engine);
            original.Dispose();
        }
    }
}
