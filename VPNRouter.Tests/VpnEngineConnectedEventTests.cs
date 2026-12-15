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

    private static void InvokeSetSingBoxManager(object host, SingBoxManager manager)
    {
        var method = host.GetType().GetMethod("SetSingBoxManager",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            types: new[] { typeof(SingBoxManager) },
            modifiers: null)
            ?? throw new InvalidOperationException(
                "VpnEngineStartupHost.SetSingBoxManager(SingBoxManager) not found.");
        method.Invoke(host, new object?[] { manager });
    }

    private static void InvokeOnSingBoxStarted(object host, int pid)
    {
        var method = host.GetType().GetMethod("OnSingBoxStarted",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            types: new[] { typeof(int) },
            modifiers: null)
            ?? throw new InvalidOperationException(
                "VpnEngineStartupHost.OnSingBoxStarted(int) not found.");
        method.Invoke(host, new object?[] { pid });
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

    private static void InvokeOnConnected(object host, int pid)
    {
        var method = host.GetType().GetMethod("OnConnected",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            types: new[] { typeof(int) },
            modifiers: null)
            ?? throw new InvalidOperationException(
                "VpnEngineStartupHost.OnConnected(int) not found.");
        method.Invoke(host, new object?[] { pid });
    }

    [Fact]
    public void Connected_SuccessBranchOnly_FiresViaHostAdapter()
    {
        using var sessionCts = new CancellationTokenSource();
        using var engine = BuildIdleEngine();
        SetField(engine, "_sessionCts", sessionCts);

        var captured = new List<int>();
        engine.Connected += pid => captured.Add(pid);

        var host = BuildHostAdapter(engine);
        var (manager, handle) = CreateFakeManager(31415);
        InvokeSetSingBoxManager(host, manager);
        InvokeOnSingBoxStarted(host, 31415);

        InvokeOnConnected(host, pid: 31415);

        Assert.Single(captured);
        Assert.Equal(31415, captured[0]);
        Assert.Empty(GetFakeHttp(manager).SentRequests);

        SafeDetach(engine);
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

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsRetainedProbeReachesTheDispatcherAndRepeatsItsRequests(bool dnstt)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows subscribes to retained exit checks.");
        Assert.SkipUnless(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VPNROUTER_CONN_HEALTH")),
            "The synthetic start must not open an external telemetry stream.");
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        var engine = Assert.IsType<VpnEngine>(typeof(MainWindowViewModel)
            .GetField("_engine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm));
        using var session = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        session.CancelAfter(TimeSpan.FromSeconds(45));
        const int pid = 31415;
        var settings = new AppSettings();
        settings.Vless.Servers = [new() { Name = "fixture", Server = "exit.invalid", UseAsSingleOutbound = true,
            Dnstt = dnstt ? new DnsttProfile() : null }];
        var controller = (new Uri("http://127.0.0.1:9087"), "fixture-only");
        var tunnel = new AcceptedTunnelInfo(settings, "{}", "", controller, new Dictionary<string, VlessServerEntry>());
        static HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new StringContent("""{"delay":23}""") };
        static HttpResponseMessage Fail() => new(HttpStatusCode.ServiceUnavailable);
        using var handler = new ConfigSanityCheckTests.MockHandler([Ok, Fail, Fail, Fail, Ok]);
        using var client = new HttpClient(handler);
        using var sanity = new ConfigSanityCheck(httpClient: client);
        SetField(engine, "_sanityCheck", sanity);
        SetField(engine, "_sessionCts", session);
        var host = (IStartupHost)BuildHostAdapter(engine);
        var (manager, _) = CreateFakeManager(pid);
        host.SetSingBoxManager(manager);
        var direct = new FakeHttpClient();
        var previousWarmup = StartupPipeline.WarmupHttp;
        StartupPipeline.WarmupHttp = direct;
        try
        {
            host.OnSingBoxStarted(pid);
            host.CommitTunnelInfo(tunnel);
            var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            engine.ExitCheckUnverified += _ => reported.TrySetResult();
            var pipeline = new StartupPipeline(host, store, new NullWindowsDnsHardening());
            await pipeline.ScheduleStartupProbes(pid, settings, false, controller, session.Token);
            await reported.Task.WaitAsync(session.Token);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.ShowExitRecovery);
            Assert.Equal(3, handler.Calls);
            await vm.RetryExitCheckCommand.ExecuteAsync(null);
            Assert.False(vm.ShowExitRecovery);
            Assert.Same(tunnel, engine.AcceptedTunnel);
            Assert.Equal(5, handler.Calls);
            Assert.Equal(handler.Requests.GetRange(1, 2), handler.Requests.GetRange(3, 2));
            Assert.All(handler.BearerTokens, credential => Assert.Equal("fixture-only", credential));
            Assert.Empty(direct.SentRequests);
        }
        finally
        {
            session.Cancel();
            StartupPipeline.WarmupHttp = previousWarmup;
            SafeDetach(engine);
        }
    }

    [Fact]
    public void Connected_FiresOncePerLifecycle_TwoCallsTwoEvents()
    {
        using var sessionCts = new CancellationTokenSource();
        using var engine = BuildIdleEngine();
        SetField(engine, "_sessionCts", sessionCts);

        var captured = new List<int>();
        engine.Connected += pid => captured.Add(pid);

        var host1 = BuildHostAdapter(engine);
        var (manager1, handle1) = CreateFakeManager(11111);
        InvokeSetSingBoxManager(host1, manager1);
        InvokeOnSingBoxStarted(host1, 11111);
        InvokeOnConnected(host1, pid: 11111);

        var host2 = BuildHostAdapter(engine);
        var (manager2, handle2) = CreateFakeManager(22222);
        InvokeSetSingBoxManager(host2, manager2);
        InvokeOnSingBoxStarted(host2, 22222);
        InvokeOnConnected(host2, pid: 22222);

        Assert.Equal(2, captured.Count);
        Assert.Equal(11111, captured[0]);
        Assert.Equal(22222, captured[1]);
        Assert.Empty(GetFakeHttp(manager1).SentRequests);
        Assert.Empty(GetFakeHttp(manager2).SentRequests);

        SafeDetach(engine);
    }

    [Fact]
    public void Connected_NullSubscription_DoesNotThrow()
    {
        using var sessionCts = new CancellationTokenSource();
        using var engine = BuildIdleEngine();
        SetField(engine, "_sessionCts", sessionCts);

        var host = BuildHostAdapter(engine);
        var (manager, handle) = CreateFakeManager(99999);
        InvokeSetSingBoxManager(host, manager);
        InvokeOnSingBoxStarted(host, 99999);

        var ex = Record.Exception(() => InvokeOnConnected(host, pid: 99999));
        Assert.Null(ex);

        SafeDetach(engine);
    }

    [Fact]
    public void Connected_SameManagerSamePid_HandleReplacement_Suppressed()
    {
        using var sessionCts = new CancellationTokenSource();
        using var engine = BuildIdleEngine();
        SetField(engine, "_sessionCts", sessionCts);

        var captured = new List<int>();
        engine.Connected += pid => captured.Add(pid);

        var host = BuildHostAdapter(engine);
        var (manager, handle) = CreateFakeManager(44444);
        InvokeSetSingBoxManager(host, manager);
        InvokeOnSingBoxStarted(host, 44444);

        var replacementHandle = new FakeProcessHandle(44444);
        SetField(manager, "_handle", replacementHandle);

        InvokeOnConnected(host, pid: 44444);

        Assert.Empty(captured);

        SafeDetach(engine);
    }

    [Fact]
    public void Connected_FailStop_ActualEngineStop_UsesFakeSeams_SuppressedWithoutNetworking()
    {
        using var sessionCts = new CancellationTokenSource();
        using var engine = BuildIdleEngine();
        SetField(engine, "_sessionCts", sessionCts);

        var captured = new List<int>();
        engine.Connected += pid => captured.Add(pid);

        var host = BuildHostAdapter(engine);
        var (manager, handle) = CreateFakeManager(55555);
        InvokeSetSingBoxManager(host, manager);
        InvokeOnSingBoxStarted(host, 55555);
        using var childExit = sessionCts.Token.Register(() => handle.SignalExit(0));
        Assert.False(handle.HasExited);

        engine.Stop();

        Assert.True(sessionCts.IsCancellationRequested);
        Assert.True(handle.HasExited);
        Assert.Null(manager.OwnedProcessHandle);
        InvokeOnConnected(host, pid: 55555);

        Assert.Empty(captured);
        Assert.Empty(GetFakeHttp(manager).SentRequests);

        SafeDetach(engine);
    }

    [Fact]
    public void Connected_FailStop_HandleExitedOrStateNotRunning_SuppressedWithoutNetworking()
    {
        using var sessionCts = new CancellationTokenSource();
        using var engine = BuildIdleEngine();
        SetField(engine, "_sessionCts", sessionCts);

        var captured = new List<int>();
        engine.Connected += pid => captured.Add(pid);

        var host = BuildHostAdapter(engine);
        var (manager, handle) = CreateFakeManager(66666);
        InvokeSetSingBoxManager(host, manager);
        InvokeOnSingBoxStarted(host, 66666);

        handle.Kill();
        Assert.True(handle.HasExited);

        InvokeOnConnected(host, pid: 66666);
        Assert.Empty(captured);
        Assert.Empty(GetFakeHttp(manager).SentRequests);

        var (manager2, handle2) = CreateFakeManager(77777);
        InvokeSetSingBoxManager(host, manager2);
        InvokeOnSingBoxStarted(host, 77777);
        typeof(SingBoxManager).GetProperty("State", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(manager2, SingBoxState.Stopped);
        SetField(manager2, "State", SingBoxState.Stopped);

        InvokeOnConnected(host, pid: 77777);
        Assert.Empty(captured);
        Assert.Empty(GetFakeHttp(manager2).SentRequests);

        SafeDetach(engine);
    }

    private static string LocateStartupPipelineSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var slnCandidate = Path.Combine(dir.FullName, "VPNRouter.sln");
            if (File.Exists(slnCandidate))
            {
                var srcPath = Path.Combine(
                    dir.FullName,
                    "VPNRouter.Core", "Services", "StartupPipeline.cs");
                if (File.Exists(srcPath)) return srcPath;
                throw new FileNotFoundException(
                    $"Found repo root at {dir.FullName} but " +
                    $"StartupPipeline.cs missing: {srcPath}");
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException(
            "Could not locate repo root (no VPNRouter.sln found in " +
            $"any parent of {AppContext.BaseDirectory})");
    }

    private static int CountSubstring(string haystack, string needle)
    {
        if (string.IsNullOrEmpty(needle)) return 0;
        int count = 0;
        int idx = 0;
        while ((idx = haystack.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }
}
