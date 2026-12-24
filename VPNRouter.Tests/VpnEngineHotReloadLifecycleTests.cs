#nullable enable

using System.Net.Http;
using System.Text;
using VPNRouter.Core;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class VpnEngineHotReloadLifecycleTests
{
    private sealed class StubProcessScanner : IProcessScanner
    {
        public ScanResult ScanForProfile(Profile profile) =>
            new() { ProcessNames = new List<string>(), ScannedAt = DateTime.Now };
    }

    private sealed class StubFirewallManager : IFirewallManager, ISuperStrictFirewall
    {
        public int CreateBlockRulesCount;
        public int EnableBlockRulesCount;
        public int DisableBlockRulesCount;
        public int DeleteAllRulesCount;
        public int DisposeCount;
        public Action? OnEnable;
        public Func<bool>? AllowStrictRelease;
        public bool StrictActive { get; private set; }

        public bool SupportsSuperStrict() => true;
        public bool IsSuperStrictActive() => StrictActive;
        public bool VerifySuperStrictActive() => StrictActive;
        public SuperStrictGuardResult ApplySuperStrict(SuperStrictGuardSpec spec)
        {
            StrictActive = true;
            return new(true, true);
        }
        public bool ReleaseSuperStrict()
        {
            if (AllowStrictRelease?.Invoke() == false) return false;
            StrictActive = false;
            return true;
        }

        public void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true) => CreateBlockRulesCount++;
        public void EnableBlockRules()
        {
            EnableBlockRulesCount++;
            OnEnable?.Invoke();
        }
        public void DisableBlockRules() => DisableBlockRulesCount++;
        public void DeleteAllRules() => DeleteAllRulesCount++;
        public void Dispose() => DisposeCount++;
    }

    private sealed class StubProcessMonitor : IProcessMonitor
    {
#pragma warning disable CS0067 // stub implements the interface; the events are never raised
        public event EventHandler<ProcessEventArgs>? ProcessStarted;
        public event EventHandler<ProcessEventArgs>? ProcessStopped;
#pragma warning restore CS0067
        public int StartCount;
        public int StopCount;
        public int DisposeCount;

        public void Start() => StartCount++;
        public void Stop() => StopCount++;
        public void Dispose() => DisposeCount++;
    }

    private sealed class SecretRoutingHttpClient : IDirectHttpClient
    {
        private readonly HashSet<string> _rejectedSecrets;
        private readonly bool _rejectAllProxies;

        public SecretRoutingHttpClient(params string[] rejectedSecrets) =>
            _rejectedSecrets = new HashSet<string>(rejectedSecrets, StringComparer.Ordinal);

        public SecretRoutingHttpClient(bool rejectAllProxies) => _rejectAllProxies = rejectAllProxies;

        public Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (request.Uri.AbsolutePath.EndsWith("/proxies", StringComparison.Ordinal))
            {
                var secret = ReadSecret(request);
                if (_rejectAllProxies || (secret != null && _rejectedSecrets.Contains(secret)))
                    return Task.FromResult(Response(401, "{}"));
            }

            return Task.FromResult(Response(200,
                """{"proxies":{"proxy":{},"proxy-udp":{},"chain-entry":{},"custom-proxy":{}}}"""));
        }

        public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException("The lifecycle fixture does not use streaming controller requests.");

        private static string? ReadSecret(HttpRequest request)
        {
            if (request.Headers is null ||
                !request.Headers.TryGetValue("Authorization", out var header) ||
                !header.StartsWith("Bearer ", StringComparison.Ordinal))
                return null;
            return header["Bearer ".Length..];
        }

        private static HttpResponse Response(int status, string body) => new(
            status,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            Encoding.UTF8.GetBytes(body),
            TimeSpan.Zero);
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

    private static AppSettings BuildHappyPathSettings(string singBoxExePath) =>
        new()
        {
            App = new AppConfig
            {
                ConfigMode = "generated",
                RoutingMode = "full",
                FlushDnsOnStart = false,
                BypassRussianTraffic = false,
                Subscriptions = new List<SubscriptionEntry>(),
                DnsLeakLockdown = false,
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
            $"vpnrouter-hot-reload-stub-{Guid.NewGuid():N}.exe");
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

    private static (FakeProcessRunner runner, List<FakeProcessHandle> spawnedHandles)
        BuildFreshHandleSpawnFake(int startPid = 99301, Action<int>? beforeSpawn = null)
    {
        var spawnedHandles = new List<FakeProcessHandle>();
        var runner = new FakeProcessRunner();
        var nextPid = startPid;
        var attempts = 0;
        runner.OnStart(_ => true, _ =>
        {
            beforeSpawn?.Invoke(++attempts);
            var handle = new FakeProcessHandle(pid: nextPid++);
            spawnedHandles.Add(handle);
            return handle;
        });
        return (runner, spawnedHandles);
    }

    private static async Task<(VpnEngine engine,
                                NullWindowsDnsHardening dnsHardening,
                                List<FakeProcessHandle> spawnedHandles,
                                StubFirewallManager firewall,
                                StubProcessMonitor monitor,
                                AppSettings settings,
                                IDisposable cleanup)>
        StartHappyPathAsync(bool isolatedProfile = false, bool blockOnVpnFail = false,
            IHttpClient? controllerTransport = null, Action<int>? beforeSpawn = null, bool dnsLockdown = false)
    {
        var previousDataDir = AppPaths.DataDir;
        var tempDataDir = Path.Combine(
            Path.GetTempPath(),
            $"vpnrouter-hot-reload-data-{Guid.NewGuid():N}");
        AppPaths.OverrideDataDir(tempDataDir);
        AppPaths.EnsureDirectories();

        var prevSingBoxRunner = SingBoxManager.Runner;
        var prevTunDiagRunner = TunAdapterDiagnostics.Runner;
        TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        TunAdapterDiagnostics.SetNetAdapterModuleAvailableForTests(false);

        var (singBoxRunner, spawnedHandles) = BuildFreshHandleSpawnFake(beforeSpawn: beforeSpawn);
        SingBoxManager.Runner = singBoxRunner;
        TunAdapterDiagnostics.Runner = BuildTunCleanupFake();

        var stubExe = CreateStubExe();
        var dnsHardening = new NullWindowsDnsHardening();
        var engine = BuildEngine(dnsHardening, out var firewall, out var monitor);

        var settings = BuildHappyPathSettings(stubExe);
        settings.App.DnsLeakLockdown = dnsLockdown;
        if (isolatedProfile)
        {
            var profile = Path.Combine(tempDataDir, "receipt-profile.json");
            File.WriteAllText(profile, blockOnVpnFail
                ? """{"profiles":[{"name":"Receipt","dns_mode":"vpn_only","block_on_vpn_fail":true,"processes":[]}]}"""
                : """{"profiles":[{"name":"Receipt","dns_mode":"vpn_only","processes":[]}]}""");
            settings.ProfileSources = [new ProfileSource { Type = "local", Path = profile }];
            settings.ActiveProfile = "Receipt";
            settings.SingBox.ClashApi = "127.0.0.1:0";
        }

        var previousControllerTransport = SingBoxManager.ControllerTransportForTests;
        SingBoxManager.ControllerTransportForTests = controllerTransport ?? new FakeHttpClient()
            .Setup("/proxies", """{"proxies":{"proxy":{},"proxy-udp":{},"chain-entry":{},"custom-proxy":{}}}""");

        var cleanup = new HotReloadCleanup(
            engine,
            stubExe,
            previousDataDir,
            tempDataDir,
            prevSingBoxRunner,
            prevTunDiagRunner,
            previousControllerTransport);

        try
        {
            await engine.StartAsync(settings, default, skipVpnConflictCheck: true);
        }
        catch
        {
            cleanup.Dispose();
            throw;
        }

        return (engine, dnsHardening, spawnedHandles, firewall, monitor, settings, cleanup);
    }

    private sealed class HotReloadCleanup : IDisposable
    {
        private readonly VpnEngine _engine;
        private readonly string _stubExe;
        private readonly string _previousDataDir;
        private readonly string _tempDataDir;
        private readonly IProcessRunner _prevSingBoxRunner;
        private readonly IProcessRunner _prevTunDiagRunner;
        private readonly IHttpClient? _prevControllerTransport;
        private bool _disposed;

        public HotReloadCleanup(
            VpnEngine engine,
            string stubExe,
            string previousDataDir,
            string tempDataDir,
            IProcessRunner prevSingBoxRunner,
            IProcessRunner prevTunDiagRunner,
            IHttpClient? prevControllerTransport)
        {
            _engine = engine;
            _stubExe = stubExe;
            _previousDataDir = previousDataDir;
            _tempDataDir = tempDataDir;
            _prevSingBoxRunner = prevSingBoxRunner;
            _prevTunDiagRunner = prevTunDiagRunner;
            _prevControllerTransport = prevControllerTransport;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _engine.Stop(); } catch { }
            try { _engine.Dispose(); } catch { }
            SingBoxManager.Runner = _prevSingBoxRunner;
            SingBoxManager.ControllerTransportForTests = _prevControllerTransport;
            TunAdapterDiagnostics.Runner = _prevTunDiagRunner;
            TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
            AppPaths.OverrideDataDir(_previousDataDir);
            try { Directory.Delete(_tempDataDir, recursive: true); } catch { }
            try { File.Delete(_stubExe); } catch { }
        }
    }

    [Fact]
    public async Task Apply_DesktopReplacementNotConfirmed_RollsBackToPreviousAppliedConfig()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite + SingBoxManager.Restart's Windows-specific TUN cleanup are Windows-only.");

        const string candidateSecret = "0123456789abcdef0123456789abcdef";
        var (engine, _, spawnedHandles, _, _, settings, cleanup) =
            await StartHappyPathAsync(controllerTransport: new SecretRoutingHttpClient(candidateSecret));
        using var fixture = cleanup;

        var previousJson = File.ReadAllText(AppPaths.CurrentConfigPath);
        var initialInfo = engine.AcceptedTunnel;
        Assert.NotNull(initialInfo);
        Assert.Equal(1, spawnedHandles.Count);

        var candidate = SettingsLoader.Copy(settings);
        candidate.Vless.Servers[0].Server = "192.0.2.42";
        candidate.SingBox.ClashApiSecret = candidateSecret;

        var applied = await engine.ApplyAsync(candidate, TestContext.Current.CancellationToken);

        Assert.False(applied, "A candidate whose controller cannot serve its tags is not an accepted apply.");
        Assert.Equal(previousJson, File.ReadAllText(AppPaths.CurrentConfigPath));
        Assert.Same(initialInfo, engine.AcceptedTunnel);
        Assert.Equal(3, spawnedHandles.Count);
        Assert.True(spawnedHandles[1].HasExited, "The rejected candidate runtime must be replaced by the rollback.");
        Assert.False(spawnedHandles[^1].HasExited);
        Assert.True(engine.IsRunning);
    }

    [Fact]
    public async Task Apply_WhenStopIsUnconfirmed_RetainsHandleAndLeaseWithoutStartingRollback()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture exercises the Windows exact-stop path.");
        var (engine, _, handles, firewall, _, settings, cleanup) =
            await StartHappyPathAsync(isolatedProfile: true, blockOnVpnFail: true);
        using var fixture = cleanup;
        var original = Assert.Single(handles);
        var manager = ReadEngineField<SingBoxManager>(engine, "_singBox");
        var health = ReadEngineField<HealthMonitor>(engine, "_healthMonitor");
        var retirement = manager.RetirementGeneration;
        var accepted = engine.AcceptedTunnel;
        var checks = 0;
        var rollbackChecks = 0;
        manager.MayRestartAcceptedTunnel = () => { rollbackChecks++; return true; };
        bool AdmitCandidate()
        {
            if (++checks == 2) original.ExitQueryUnavailable = true;
            return true;
        }

        try
        {
            Assert.Equal(TunnelApplyOutcome.TunnelUnavailable, await engine.ApplyWithOutcomeAsync(settings,
                TestContext.Current.CancellationToken, mayReplaceTunnel: AdmitCandidate));
            Assert.Equal(2, checks);
            Assert.Same(original, manager.OwnedProcessHandle);
            Assert.Same(accepted, engine.AcceptedTunnel);
            Assert.True(manager.ExactStopUnconfirmed);
            Assert.True(health.IsMonitoring(manager));
            Assert.Equal(retirement, manager.RetirementGeneration);
            Assert.Equal(0, rollbackChecks);
            Assert.Equal(0, original.KillCallCount);
            Assert.Single(handles);
            Assert.Equal(0, firewall.DisableBlockRulesCount);
            using var contender = new TunOwnershipLock();
            Assert.False(contender.TryReserveForCleanup());
        }
        finally { original.ExitQueryUnavailable = false; }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Failover_RevokedAfterRetirementKeepsFirewallUntilRecoveryOrExplicitStop(
        bool retry, bool dispose)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture exercises Windows firewall continuity.");
        var (engine, _, spawnedHandles, firewall, _, settings, cleanup) =
            await StartHappyPathAsync(isolatedProfile: true, blockOnVpnFail: true);
        using var fixture = cleanup;
        var original = Assert.Single(spawnedHandles);
        var (failover, captured, generation, store, revoke) = CaptureSubscriptionFailover(engine);
        var armedWithOriginalAlive = false;
        var revoked = false;
        firewall.OnEnable = () => armedWithOriginalAlive = !original.HasExited;
        engine.StatusChanged += status =>
        {
            if (status != "Stopping..." || revoked) return;
            Assert.True(original.HasExited);
            revoked = true;
            revoke();
        };

        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<TunnelLaunchRejectedException>(() => engine.HandlePostStartFailureAsync(failover,
            "fixture", captured, generation, probeChild: null, token));
        await Assert.ThrowsAsync<TunnelLaunchRejectedException>(() => engine.StartAsync(captured, token,
            skipVpnConflictCheck: true));

        Assert.True(revoked);
        Assert.True(armedWithOriginalAlive);
        Assert.Single(spawnedHandles);
        Assert.Null(engine.SingBoxPid);
        Assert.Null(engine.AcceptedTunnel);
        Assert.Equal("main", store.Load().Vless.ActiveServer);
        Assert.Equal(1, firewall.EnableBlockRulesCount);
        Assert.Equal(1, firewall.CreateBlockRulesCount);
        Assert.Equal(0, firewall.DisableBlockRulesCount);
        Assert.Equal(0, firewall.DeleteAllRulesCount);
        Assert.Equal(0, firewall.DisposeCount);

        if (retry)
        {
            var reachedSpawn = false;
            engine.StatusChanged += status =>
            {
                if (status != "Starting sing-box...") return;
                reachedSpawn = true;
                Assert.Equal(1, firewall.CreateBlockRulesCount);
                Assert.Equal(0, firewall.DisableBlockRulesCount);
                Assert.Equal(0, firewall.DeleteAllRulesCount);
            };
            await engine.StartAsync(settings, token, skipVpnConflictCheck: true);
            Assert.True(reachedSpawn);
            Assert.Equal(2, spawnedHandles.Count);
            Assert.Same(spawnedHandles[1], ReadEngineField<SingBoxManager>(engine, "_singBox").OwnedProcessHandle);
            Assert.NotNull(engine.AcceptedTunnel);
            Assert.Equal(2, firewall.CreateBlockRulesCount);
            Assert.Equal(0, firewall.DisposeCount);
        }

        if (dispose) engine.Dispose();
        else engine.Stop();
        Assert.Equal(1, firewall.DisableBlockRulesCount);
        Assert.Equal(1, firewall.DeleteAllRulesCount);
        Assert.Equal(1, firewall.DisposeCount);
    }

    private static (AutoFailoverEngine Failover, AppSettings Settings, long Generation, InMemorySettingsStore Store,
        Action Revoke) CaptureSubscriptionFailover(VpnEngine engine)
    {
        var captured = ReadEngineField<AppSettings>(engine, "_failoverSettingsContext");
        var main = Assert.Single(captured.Vless.Servers);
        var standby = Assert.Single(SettingsLoader.Copy(captured).Vless.Servers);
        standby.Name = "standby";
        standby.Server = "10.0.0.2";
        var alternate = Assert.Single(SettingsLoader.Copy(captured).Vless.Servers);
        alternate.Name = "alternate";
        alternate.Server = "10.0.0.3";
        var feed = new SubscriptionEntry
        {
            Id = "receipt", Url = "https://fixture.invalid/subscription",
            LastRefreshedAt = DateTimeOffset.UnixEpoch.AddDays(1), Servers = [main, standby, alternate],
        };
        captured.App.ConfigMode = "subscribe";
        captured.App.Subscriptions = [feed];
        captured.App.ActiveSubscriptionServer = main.Name;
        captured.App.ActiveSubscriptionId = feed.Id;
        captured.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(main);

        var settingsPath = Path.Combine(AppPaths.DataDir, "settings.yaml");
        engine.LaunchJournal = new SubscriptionRejectionJournal(settingsPath);
        var writer = new SubscriptionRejectionJournal(settingsPath);
        var store = new InMemorySettingsStore();
        store.Save(SettingsLoader.Copy(captured));
        var failover = new AutoFailoverEngine(captured, new ConfigSanityCheck(), store: store)
        {
            IsCurrentIntent = () => true,
            ProbeCandidate = (server, _) => Task.FromResult(new ServerProbeResult(ServerProbeStatus.Ok,
                server.Name == standby.Name ? 20 : 40, null)),
        };
        return (failover, captured, ReadEngineField<long>(engine, "_failoverGeneration"), store,
            () => writer.Record(new(feed, feed.Servers, feed, true, "Hysteria2 pinSHA256", feed.LastRefreshedAt)));
    }

    private static T ReadEngineField<T>(VpnEngine engine, string name) =>
        Assert.IsType<T>(typeof(VpnEngine).GetField(name, System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.GetValue(engine));

    [Theory]
    [InlineData("confirmed", 4)]
    [InlineData("rollback", 5)]
    [InlineData("pinned", 1)]
    [InlineData("busy", 3)]
    public async Task AutomaticExit_LiveProcessLosesTraffic_RequiresVerifiedReplacement(string scenario, int requests)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fake process runner drives the Windows lifecycle.");
        var (engine, _, handles, _, _, settings, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
        using var fixture = cleanup;
        var ct = TestContext.Current.CancellationToken;
        var runner = Assert.IsType<FakeProcessRunner>(SingBoxManager.Runner);
        runner.OnRun(r => r.Arguments.SequenceEqual(new[] { "check", "-c", "stdin" }) && r.StdinInput != null,
            new ProcessResult(0, "", "", TimeSpan.Zero, false));

        var primary = Assert.Single(settings.Vless.Servers);
        var backup = Assert.Single(SettingsLoader.Copy(settings).Vless.Servers);
        backup.Name = "backup";
        backup.Server = "10.0.0.2";
        var feed = new SubscriptionEntry { Id = "fixture", Url = "https://fixture.invalid/sub", Servers = [primary, backup] };
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.Vless.AutoSelectBestServer = false;
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(primary)
        };
        VlessServersResolver.Resolve(settings);

        static HttpResponseMessage Delay(bool ok) => new(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(ok ? """{"delay":24}""" : """{"delay":0}""")
        };
        // Initial Apply, both destinations on the old exit, then the installed replacement.
        using var handler = new ConfigSanityCheckTests.MockHandler([
            () => Delay(true), () => Delay(false), () => Delay(false),
            () => Delay(scenario == "confirmed"), () => Delay(false)]);
        using var http = new HttpClient(handler);
        var sanityField = typeof(VpnEngine).GetField("_sanityCheck",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        using var previousSanity = (ConfigSanityCheck?)sanityField.GetValue(engine);
        sanityField.SetValue(engine, new ConfigSanityCheck(httpClient: http));
        Assert.True(await engine.ApplyGuardedSettingsAsync(settings, () => true, ct, forceRestart: true));
        Assert.Equal(1, handler.Calls);
        var selected = Assert.IsType<AcceptedTunnelInfo>(engine.AcceptedTunnel);
        Assert.Equal(primary.Name, selected.Server.Name);
        var manager = ReadEngineField<SingBoxManager>(engine, "_singBox");
        var health = ReadEngineField<HealthMonitor>(engine, "_healthMonitor");
        var captured = ReadEngineField<AppSettings>(engine, "_failoverSettingsContext");
        var live = handles[^1];
        var automatic = true;
        engine.StillWantsAutomaticExit = _ => automatic;
        engine.AutomaticExitUplink = _ => new NicSnapshot("Ethernet", null,
            System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, true, true, null, null);
        var probed = new List<(string, string?)>();
        engine.AutomaticExitProbe = (row, _, nic, _) =>
        {
            probed.Add((row.Server, nic));
            if (scenario == "pinned") automatic = false;
            return Task.FromResult(new DeepVerifyResult(true, 24, null, null));
        };
        var published = new List<AcceptedTunnelInfo>();
        var rejected = new List<TunnelApplyOutcome>();
        engine.AutomaticExitChanged += (tunnel, _) => published.Add(tunnel);
        engine.AutomaticExitRejected += rejected.Add;
        using var operation = new System.IO.MemoryStream();
        engine.TryBeginAutomaticExitApply = () => scenario == "busy" ? null : operation;
        Assert.False(live.HasExited);
        await health.AutomaticExitChecked!(captured, manager.CaptureRuntimeIdentity(), false, ct);

        Assert.Equal((backup.Server, "Ethernet"), Assert.Single(probed));
        Assert.Equal(requests, handler.Calls);
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("/proxies/proxy/delay", request.AbsolutePath);
            Assert.Contains("url=https://", Uri.UnescapeDataString(request.Query), StringComparison.Ordinal);
        });
        Assert.True(health.IsMonitoring(manager));
        Assert.True(engine.HasActiveTunnel);
        Assert.Equal(scenario is "confirmed" or "rollback", live.HasExited);
        Assert.Equal(scenario is "pinned" or "busy", operation.CanRead);
        if (scenario == "rollback")
            Assert.Equal(TunnelApplyOutcome.RolledBack, Assert.Single(rejected));
        else
            Assert.Empty(rejected);
        if (scenario == "confirmed")
        {
            Assert.Same(engine.AcceptedTunnel, Assert.Single(published));
            Assert.Equal(backup.Name, engine.AcceptedTunnel!.Server.Name);
            Assert.True(engine.AcceptedTunnel.MatchesSubscription(ReadEngineField<AppSettings>(engine, "_failoverSettingsContext")));
        }
        else
        {
            Assert.Empty(published);
            Assert.Same(selected, engine.AcceptedTunnel);
            Assert.Same(captured, ReadEngineField<AppSettings>(engine, "_failoverSettingsContext"));
        }
    }

    [Fact]
    public async Task Apply_FailedStrictReleaseRestoresAcceptedTunnelAndAllowsRetry()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture drives the Windows launch path with a fake process runner.");
        var (engine, _, _, firewall, _, settings, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
        using var fixture = cleanup;
        var ct = TestContext.Current.CancellationToken;
        var strict = SettingsLoader.Copy(settings);
        strict.App.RoutingMode = "split";
        strict.App.RoutingAppsInclude = ["EpicGamesLauncher.exe"];
        strict.App.RoutingAppsIncludeInitialized = true;
        strict.App.SuperStrictMode = true;
        Assert.Equal(TunnelApplyOutcome.Applied, await engine.ApplyWithOutcomeAsync(strict, ct));
        var accepted = Assert.IsType<AcceptedTunnelInfo>(engine.AcceptedTunnel);
        Assert.Equal("full", accepted.RoutingMode);
        Assert.Equal("split", strict.App.RoutingMode);
        Assert.True(firewall.StrictActive);

        var ordinary = SettingsLoader.Copy(strict);
        ordinary.App.SuperStrictMode = false;
        AcceptedTunnelInfo? seenAtRelease = null;
        firewall.AllowStrictRelease = () =>
        {
            seenAtRelease = engine.AcceptedTunnel;
            return false;
        };
        Assert.Equal(TunnelApplyOutcome.RolledBack, await engine.ApplyWithOutcomeAsync(ordinary, ct));
        Assert.Equal("split", Assert.IsType<AcceptedTunnelInfo>(seenAtRelease).RoutingMode);
        Assert.Same(accepted, engine.AcceptedTunnel);
        Assert.True(firewall.StrictActive);
        Assert.Equal("full", engine.ActiveRoutingMode);

        firewall.AllowStrictRelease = null;
        Assert.Equal(TunnelApplyOutcome.Applied, await engine.ApplyWithOutcomeAsync(ordinary, ct));
        Assert.False(firewall.StrictActive);
        Assert.Equal("split", engine.ActiveRoutingMode);
        Assert.Equal(SuperStrictStatus.Off, engine.SuperStrictState);
    }

    [Fact]
    public async Task StartAsync_WhenAlreadyRunning_IsNoOp_NotSecondSpawn()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only.");

        var (engine, dnsHardening, spawnedHandles, firewall, monitor, settings, cleanup) =
            await StartHappyPathAsync();
        using var _ = cleanup;

        Assert.True(engine.IsRunning);
        Assert.Single(spawnedHandles);
        var initialHandle = spawnedHandles[0];
        Assert.False(initialHandle.HasExited);

        await engine.StartAsync(settings, TestContext.Current.CancellationToken, skipVpnConflictCheck: true);

        Assert.Single(spawnedHandles);
        Assert.False(initialHandle.HasExited);
        Assert.True(engine.IsRunning);
    }

    [Fact]
    public async Task Apply_ConcurrentWithStop_NeverResurrectsTunnel()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only.");

        var (engine, dnsHardening, spawnedHandles, firewall, monitor, settings, cleanup) =
            await StartHappyPathAsync();
        using var _ = cleanup;

        var applyTask = Task.Run(() => engine.ApplyAsync(settings, CancellationToken.None));
        var stopTask = Task.Run(() => engine.Stop(), TestContext.Current.CancellationToken);
        await stopTask;
        await applyTask;

        Assert.False(engine.IsRunning);
        Assert.True(spawnedHandles[^1].HasExited,
            "no sing-box handle may remain alive after Stop has completed");
    }
}
