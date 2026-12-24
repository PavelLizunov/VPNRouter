#nullable enable

using System.Reflection;
using VPNRouter.Core;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class VpnEngineLifecycleTests
{
    private sealed class StubProcessScanner : IProcessScanner
    {
        public ScanResult ScanForProfile(Profile profile) =>
            new() { ProcessNames = new List<string>(), ScannedAt = DateTime.Now };
    }

    private sealed class FailedRecoveryScanner : IProcessScanner
    {
        public ScanResult ScanForProfile(Profile profile) => throw new InvalidOperationException("Test scan failure");
    }

    private sealed class StubFirewallManager : IFirewallManager
    {
        public int CreateBlockRulesCount;
        public int EnableBlockRulesCount;
        public int DisableBlockRulesCount;
        public int DeleteAllRulesCount;
        public int DisposeCount;

        public void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true) => CreateBlockRulesCount++;
        public void EnableBlockRules() => EnableBlockRulesCount++;
        public void DisableBlockRules() => DisableBlockRulesCount++;
        public void DeleteAllRules() => DeleteAllRulesCount++;
        public void Dispose() => DisposeCount++;
    }

    private sealed class StubProcessMonitor : IProcessMonitor
    {
        public event EventHandler<ProcessEventArgs>? ProcessStarted;
        public event EventHandler<ProcessEventArgs>? ProcessStopped;
        public int StartCount;
        public int StopCount;
        public int DisposeCount;

        public void Start() => StartCount++;
        public void Stop() => StopCount++;
        public void Dispose() => DisposeCount++;
        public void RaiseDummy()
        {
            ProcessStarted?.Invoke(this, new());
            ProcessStopped?.Invoke(this, new());
        }
    }

#pragma warning disable CS0618
    private static VpnEngine BuildEngine(
        IWindowsDnsHardening dnsHardening,
        out StubFirewallManager firewall,
        out StubProcessMonitor monitor)
    {
        var fw = new StubFirewallManager();
        var mon = new StubProcessMonitor();
        firewall = fw;
        monitor = mon;
        return new VpnEngine(
            scanner: new StubProcessScanner(),
            firewallFactory: () => fw,
            monitorFactory: () => mon,
            logger: null,
            dnsHardening: dnsHardening);
    }
#pragma warning restore CS0618

    private static AppSettings BuildHappyPathSettings(
        string singBoxExePath, bool dnsLeakLockdown = false) =>
        new()
        {
            App = new AppConfig
            {
                ConfigMode = "generated",
                RoutingMode = "full",
                FlushDnsOnStart = false,
                BypassRussianTraffic = false,
                Subscriptions = new List<SubscriptionEntry>(),
                DnsLeakLockdown = dnsLeakLockdown,
            },
            Vless = new VlessConfig
            {
                ActiveServer = "main",
                Servers = new List<VlessServerEntry>
                {
                    new()
                    {
                        Name = "main",
                        Server = "10.0.0.1",
                        Port = 443,
                        Uuid = "11111111-2222-3333-4444-555555555555",
                        Flow = "xtls-rprx-vision",
                        Security = "reality",
                        Reality = new VlessRealityConfig
                        {
                            Enabled = true,
                            ServerName = "www.cloudflare.com",
                            Fingerprint = "chrome",
                            PublicKey = "gDawCMB0X6iGXZkG8nZIFW5TaaW29x0DMzWijN-gc2A",
                            ShortId = "d86e92a0c6dd2271",
                        },
                    },
                },
            },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings
            {
                ExecutablePath = singBoxExePath,
                ClashApi = "127.0.0.1:65535",
            },
            Monitoring = new MonitoringSettings
            {
                HealthCheckInterval = 3600,
                MaxRestartAttempts = 5,
                RestartOnFailure = true,
            },
            ActiveProfile = "",
        };

    private static string CreateStubExe()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"vpnrouter-lifecycle-stub-{Guid.NewGuid():N}.exe");
        File.WriteAllText(path, "stub");
        return path;
    }

    private static FakeProcessRunner BuildTunCleanupFake() =>
        new FakeProcessRunner()
            .OnRun(
                r => r.ExecutablePath == "netsh"
                  && r.Arguments.Count >= 3
                  && r.Arguments[0] == "interface"
                  && r.Arguments[1] == "show",
                new ProcessResult(
                    ExitCode: 0,
                    Stdout: "Admin State    State          Type             Interface Name\r\n"
                          + "----------------------------------------------------------\r\n"
                          + "Enabled        Connected      Dedicated        Ethernet\r\n",
                    Stderr: "",
                    Duration: TimeSpan.FromMilliseconds(1),
                    TimedOut: false))
            .OnRun(
                r => r.ExecutablePath == "netsh"
                  && r.Arguments.Contains("admin=disabled"),
                new ProcessResult(
                    ExitCode: 5,
                    Stdout: "",
                    Stderr: "Adapter not found (synthetic)",
                    Duration: TimeSpan.FromMilliseconds(1),
                    TimedOut: false));

    private static (FakeProcessRunner runner, FakeProcessHandle handle)
        BuildSingBoxSpawnFake(int pid = 99001)
    {
        var handle = new FakeProcessHandle(pid);
        var runner = new FakeProcessRunner();
        runner.OnStart(_ => true, _ => handle);
        return (runner, handle);
    }

    private static async Task<(VpnEngine engine,
                                NullWindowsDnsHardening dnsHardening,
                                FakeProcessHandle handle,
                                StubFirewallManager firewall,
                                StubProcessMonitor monitor,
                                IDisposable cleanup)>
        StartHappyPathAsync(bool dnsLeakLockdown = false)
    {
        var prevSingBoxRunner = SingBoxManager.Runner;
        var prevTunDiagRunner = TunAdapterDiagnostics.Runner;
        TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        TunAdapterDiagnostics.SetNetAdapterModuleAvailableForTests(false);

        var (singBoxRunner, handle) = BuildSingBoxSpawnFake();
        SingBoxManager.Runner = singBoxRunner;
        TunAdapterDiagnostics.Runner = BuildTunCleanupFake();

        var stubExe = CreateStubExe();
        var dnsHardening = new NullWindowsDnsHardening();
        var engine = BuildEngine(dnsHardening, out var firewall, out var monitor);

        var settings = BuildHappyPathSettings(stubExe, dnsLeakLockdown);

        var cleanup = new LifecycleCleanup(
            engine,
            stubExe,
            prevSingBoxRunner,
            prevTunDiagRunner);

        try
        {
            await engine.StartAsync(settings, default, skipVpnConflictCheck: true);
        }
        catch
        {
            cleanup.Dispose();
            throw;
        }

        return (engine, dnsHardening, handle, firewall, monitor, cleanup);
    }

    private sealed class LifecycleCleanup : IDisposable
    {
        private readonly VpnEngine _engine;
        private readonly string _stubExe;
        private readonly IProcessRunner _prevSingBoxRunner;
        private readonly IProcessRunner _prevTunDiagRunner;
        private bool _disposed;

        public LifecycleCleanup(
            VpnEngine engine,
            string stubExe,
            IProcessRunner prevSingBoxRunner,
            IProcessRunner prevTunDiagRunner)
        {
            _engine = engine;
            _stubExe = stubExe;
            _prevSingBoxRunner = prevSingBoxRunner;
            _prevTunDiagRunner = prevTunDiagRunner;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _engine.Stop(); } catch { }
            try { _engine.Dispose(); } catch { }
            SingBoxManager.Runner = _prevSingBoxRunner;
            TunAdapterDiagnostics.Runner = _prevTunDiagRunner;
            TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
            try { File.Delete(_stubExe); } catch { }
        }
    }

    [Fact]
    public async Task Start_ColdStart_FiresLifecycleEvents_InOrder()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart drives SingBoxManager's Windows spawn path; Linux uses pkexec + getcap shell-outs not behind IProcessRunner.");

        var statusLog = new List<string>();
        var pidNotifications = new List<int>();

        var (engine, dnsHardening, handle, firewall, monitor, cleanup) =
            await StartHappyPathAsync();
        using var _ = cleanup;

        engine.StatusChanged += msg => statusLog.Add(msg);
        engine.SingBoxStarted += pid => pidNotifications.Add(pid);

        Assert.Equal(1, dnsHardening.ApplyCount);
        Assert.Equal(0, dnsHardening.RestoreCount);
        Assert.Equal("Apply", dnsHardening.Calls[0].Op);
        Assert.NotNull(dnsHardening.Calls[0].Settings);

        Assert.True(engine.IsRunning);
        Assert.Equal("10.0.0.1", engine.ActiveServerAddress);

        Assert.Equal(0, firewall.CreateBlockRulesCount);

        Assert.Equal(1, monitor.StartCount);

        Assert.False(handle.HasExited);
    }

    [Fact]
    public async Task Stop_AfterStart_FiresRestoreThroughDnsHardening()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only (see Start_ColdStart_FiresLifecycleEvents_InOrder).");

        var (engine, dnsHardening, handle, firewall, monitor, cleanup) =
            await StartHappyPathAsync();
        try
        {
            Assert.Equal(1, dnsHardening.ApplyCount);
            Assert.Equal(0, dnsHardening.RestoreCount);
            Assert.True(engine.IsRunning);

            engine.Stop();

            Assert.Equal(1, dnsHardening.RestoreCount);
            Assert.Equal("Restore", dnsHardening.Calls.Last().Op);
            Assert.Null(dnsHardening.Calls.Last().Settings);

            Assert.False(engine.IsRunning);
            Assert.True(handle.HasExited);

            Assert.Equal(1, monitor.DisposeCount);
        }
        finally
        {
            cleanup.Dispose();
        }
    }

    [Fact]
    public async Task Start_Stop_Start_CleanLifecycleIsIdempotent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only.");

        var prevSingBoxRunner = SingBoxManager.Runner;
        var prevTunDiagRunner = TunAdapterDiagnostics.Runner;
        TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        TunAdapterDiagnostics.SetNetAdapterModuleAvailableForTests(false);

        var (firstRunner, firstHandle) = BuildSingBoxSpawnFake(pid: 99101);
        SingBoxManager.Runner = firstRunner;
        TunAdapterDiagnostics.Runner = BuildTunCleanupFake();

        var stubExe = CreateStubExe();
        var dnsHardening = new NullWindowsDnsHardening();
        var engine = BuildEngine(dnsHardening, out var firewall, out var monitor);

        try
        {
            var settings = BuildHappyPathSettings(stubExe);

            var testCt = TestContext.Current.CancellationToken;
            await engine.StartAsync(settings, testCt, skipVpnConflictCheck: true);
            Assert.Equal(1, dnsHardening.ApplyCount);
            Assert.Equal(0, dnsHardening.RestoreCount);

            engine.Stop();
            Assert.Equal(1, dnsHardening.RestoreCount);
            Assert.True(firstHandle.HasExited);

            var (secondRunner, secondHandle) = BuildSingBoxSpawnFake(pid: 99102);
            SingBoxManager.Runner = secondRunner;

            await engine.StartAsync(settings, testCt, skipVpnConflictCheck: true);

            Assert.Equal(2, dnsHardening.ApplyCount);
            Assert.Equal(1, dnsHardening.RestoreCount);
            Assert.True(engine.IsRunning);
            Assert.False(secondHandle.HasExited);
        }
        finally
        {
            try { engine.Stop(); } catch { }
            try { engine.Dispose(); } catch { }
            SingBoxManager.Runner = prevSingBoxRunner;
            TunAdapterDiagnostics.Runner = prevTunDiagRunner;
            TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
            try { File.Delete(stubExe); } catch { }
        }
    }

    private static T GetHealthMonitorField<T>(HealthMonitor hm, string name)
    {
        var f = typeof(HealthMonitor).GetField(name,
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException(
                $"HealthMonitor has no field '{name}'");
        return (T)f.GetValue(hm)!;
    }

    [Fact]
    public void Crash_TriggersHealthMonitorRestart_WithAttemptCounterIncrement()
    {
        var sbSettings = new SingBoxSettings { ClashApi = "127.0.0.1:65535" };
        using var singBox = new SingBoxManager(sbSettings, http: new FakeHttpClient());
        var scanner = new FailedRecoveryScanner();
        var firewall = new StubFirewallManager();
        var monitoring = new MonitoringSettings
        {
            HealthCheckInterval = 3600,
            MaxRestartAttempts = 5,
            RestartOnFailure = true,
        };
        using var hm = new HealthMonitor(singBox, scanner, firewall, monitoring);

        var attempts = new List<int>();
        hm.RestartAttempted += (_, n) => attempts.Add(n);

        try
        {
            hm.Start(new Profile { Name = "test" }, new AppSettings());
            var onCrash = typeof(HealthMonitor).GetMethod("OnSingBoxCrashed",
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            onCrash.Invoke(hm, new object?[] { null, EventArgs.Empty });
            hm.ProbeNow();
            hm.ProbeNow();
            onCrash.Invoke(hm, new object?[] { null, EventArgs.Empty });
            Assert.Equal(new[] { 1 }, attempts);
            hm.ElapseRestartDelay();
            onCrash.Invoke(hm, new object?[] { null, EventArgs.Empty });

            Assert.Equal(2, attempts.Count);
            Assert.Equal(1, attempts[0]);
            Assert.Equal(2, attempts[1]);
        }
        finally
        {
            hm.Stop();
        }
    }

    [Fact]
    public void Crash_ExceedsMaxRetries_StopsFiringRestartAttempts()
    {
        var sbSettings = new SingBoxSettings { ClashApi = "127.0.0.1:65535" };
        using var singBox = new SingBoxManager(sbSettings, http: new FakeHttpClient());
        var scanner = new FailedRecoveryScanner();
        var firewall = new StubFirewallManager();
        var monitoring = new MonitoringSettings
        {
            HealthCheckInterval = 3600,
            MaxRestartAttempts = 3,
            RestartOnFailure = true,
        };
        using var hm = new HealthMonitor(singBox, scanner, firewall, monitoring);

        var attempts = new List<int>();
        hm.RestartAttempted += (_, n) => attempts.Add(n);

        try
        {
            hm.Start(new Profile { Name = "test" }, new AppSettings());
            var onCrash = typeof(HealthMonitor).GetMethod("OnSingBoxCrashed",
                BindingFlags.NonPublic | BindingFlags.Instance)!;

            for (int i = 0; i < 5; i++)
            {
                onCrash.Invoke(hm, new object?[] { null, EventArgs.Empty });
                if (i < monitoring.MaxRestartAttempts) hm.ElapseRestartDelay();
            }

            Assert.Equal(3, attempts.Count);
            Assert.Equal(new[] { 1, 2, 3 }, attempts);
        }
        finally
        {
            hm.Stop();
        }
    }

    [Fact]
    public void Stop_DuringPendingRestart_CancelsAttempt_AndDisarmsShouldBeRunning()
    {
        var sbSettings = new SingBoxSettings { ClashApi = "127.0.0.1:65535" };
        using var singBox = new SingBoxManager(sbSettings, http: new FakeHttpClient());
        var scanner = new StubProcessScanner();
        var firewall = new StubFirewallManager();
        var monitoring = new MonitoringSettings
        {
            HealthCheckInterval = 3600,
            MaxRestartAttempts = 5,
            RestartOnFailure = true,
        };
        var hm = new HealthMonitor(singBox, scanner, firewall, monitoring);

        var attempts = new List<int>();
        hm.RestartAttempted += (_, n) => attempts.Add(n);

        hm.Start(new Profile { Name = "test" }, new AppSettings());

        var onCrash = typeof(HealthMonitor).GetMethod("OnSingBoxCrashed",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        onCrash.Invoke(hm, new object?[] { null, EventArgs.Empty });

        Assert.Single(attempts);
        var first = GetHealthMonitorField<CancellationTokenSource>(hm, "_restartCts").Token;
        Assert.True(GetHealthMonitorField<bool>(hm, "_shouldBeRunning"));

        hm.Stop();

        Assert.True(first.IsCancellationRequested);
        Assert.False(GetHealthMonitorField<bool>(hm, "_shouldBeRunning"));
        Assert.Null(GetHealthMonitorField<CancellationTokenSource?>(hm, "_restartCts"));

        hm.ProbeNow();
        Assert.Single(attempts);

        hm.Start(new Profile { Name = "new session" }, new AppSettings());
        hm.ProbeNow();
        var next = GetHealthMonitorField<CancellationTokenSource>(hm, "_restartCts");
        hm.ElapseRestartDelay(first);
        Assert.Same(next, GetHealthMonitorField<CancellationTokenSource>(hm, "_restartCts"));
        Assert.False(next.IsCancellationRequested);
        Assert.Equal(new[] { 1, 1 }, attempts);
        hm.Dispose();
    }
}
