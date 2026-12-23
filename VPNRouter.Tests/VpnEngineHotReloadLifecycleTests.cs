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

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task ServiceSettingsReceipt_Characterization_WaitsForReplacementAndRecoversAcceptedPolicy(
        bool ready, bool resumeFails, bool crashAfterAcceptance)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows service Apply uses the Windows restart path.");
        var previousWarmup = StartupPipeline.WarmupHttp;
        StartupPipeline.WarmupHttp = new FakeHttpClient().Setup("generate_204", "");
        try
        {
            var (engine, _, handles, _, _, initial, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
            using var fixture = cleanup;
            var previousJson = File.ReadAllText(AppPaths.CurrentConfigPath);
            var candidate = SettingsLoader.Copy(initial);
            candidate.Vless.Servers[0].Server = "192.0.2.42";
            candidate.SingBox.ClashApi = "0.0.0.0:39990";
            if (resumeFails) candidate.Monitoring.HealthCheckInterval = -2;
            bool accepted = ready && !resumeFails;
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var monitor = Assert.IsType<HealthMonitor>(typeof(VpnEngine).GetField("_healthMonitor", flags)!.GetValue(engine));
            var failoverSettings = typeof(VpnEngine).GetField("_failoverSettingsContext", flags)!;
            var originalSnapshot = Assert.IsType<AppSettings>(failoverSettings.GetValue(engine));
            Assert.NotSame(initial, originalSnapshot);
            var initialServer = initial.Vless.Servers[0].Server;
            var initialInfo = Assert.IsType<AcceptedTunnelInfo>(engine.AcceptedTunnel);
            Assert.Equal(initialServer, initialInfo.Server.Address);
            initial.App.ConfigMode = "custom";
            initial.App.CustomConfig = "unsaved-fixture.json";
            initial.Vless.Servers[0].Server = "unsaved.invalid";
            var recover = typeof(HealthMonitor).GetMethod("GenerateConfigJson", flags)!;
            var beforeApply = Assert.IsType<string>(recover.Invoke(monitor, [new List<string>(), null]));
            Assert.Contains(initialServer, beforeApply);
            Assert.DoesNotContain("unsaved.invalid", beforeApply);
            var deferredLift = typeof(HealthMonitor).GetField("_deferredBlockRuleDisable", flags)!;
            deferredLift.SetValue(monitor, 1);
            engine.StatusChanged += status =>
            {
                if (crashAfterAcceptance && status.StartsWith("Applied (restart", StringComparison.Ordinal))
                    handles[1].SignalExit(1);
            };
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            engine.ConfirmServiceReplacement = async (handle, json, ct) =>
            {
                Assert.Same(handles[1], handle);
                Assert.Contains("192.0.2.42", json);
                entered.TrySetResult();
                return await result.Task.WaitAsync(ct);
            };

            var apply = engine.ApplyAsync(candidate, TestContext.Current.CancellationToken);
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                Assert.False(apply.IsCompleted);
                Assert.Same(initialInfo, engine.AcceptedTunnel);
                Assert.Same(originalSnapshot, failoverSettings.GetValue(engine));
                candidate.App.ConfigMode = "custom";
                candidate.Vless.Servers[0].Server = "also-unsaved.invalid";
            }
            finally { result.TrySetResult(ready); }
            Assert.Equal(accepted, await apply);
            Assert.Equal(accepted ? "192.0.2.42" : initialServer, engine.AcceptedTunnel?.Server.Address);
            if (!accepted) Assert.Same(initialInfo, engine.AcceptedTunnel);
            var activeSnapshot = Assert.IsType<AppSettings>(failoverSettings.GetValue(engine));
            Assert.Equal(!accepted, ReferenceEquals(originalSnapshot, activeSnapshot));
            Assert.NotSame(candidate, activeSnapshot);
            Assert.Equal("generated", activeSnapshot.App.ConfigMode);
            Assert.Equal(1, Assert.IsType<int>(deferredLift.GetValue(monitor)));
            if (crashAfterAcceptance) Assert.True(handles[1].HasExited);
            if (!accepted) Assert.Equal(previousJson, File.ReadAllText(AppPaths.CurrentConfigPath));
            var recoveryJson = Assert.IsType<string>(recover.Invoke(monitor, [new List<string>(), null]));
            using var json = System.Text.Json.JsonDocument.Parse(recoveryJson);
            var proxies = json.RootElement.GetProperty("outbounds").EnumerateArray()
                .Where(outbound => outbound.GetProperty("type").GetString() == "vless").ToArray();
            Assert.Single(proxies, outbound => outbound.GetProperty("tag").GetString() == "proxy");
            var expectedServer = accepted ? "192.0.2.42" : initialServer;
            Assert.All(proxies, outbound => Assert.Equal(expectedServer, outbound.GetProperty("server").GetString()));
        }
        finally { StartupPipeline.WarmupHttp = previousWarmup; }
    }

    [Theory]
    [InlineData("external", true)]
    [InlineData("external", false)]
    [InlineData("desktop-picker", true)]
    [InlineData("desktop-picker", false)]
    [InlineData("legacy", true)]
    [InlineData("legacy", false)]
    public async Task ServiceSettingsReceipt_Characterization_RecoversAcceptedImport(string registration, bool acceptEdit)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Exercises the Windows replacement path with fake processes.");
        var previousWarmup = StartupPipeline.WarmupHttp;
        StartupPipeline.WarmupHttp = new FakeHttpClient().Setup("generate_204", "");
        try
        {
            var (engine, _, _, _, _, initial, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
            using var fixture = cleanup;
            var runner = Assert.IsType<FakeProcessRunner>(SingBoxManager.Runner);
            runner.OnRun(r => r.Arguments.SequenceEqual(["check", "-c", "stdin"]),
                new ProcessResult(0, "", "", TimeSpan.Zero, false));

            var directory = Directory.CreateDirectory(Path.Combine(AppPaths.DataDir, "imports")).FullName;
            var source = Path.Combine(directory, "source.json");
            var srs = Path.Combine(directory, "allowed.srs");
            File.WriteAllBytes(srs, RuleSetSamples.KeywordRule());
            const string first = """
                {"outbounds":[{"type":"socks","tag":"proxy","server":"192.0.2.41","server_port":1080},
                    {"type":"direct","tag":"direct"}],
                 "route":{"rule_set":[{"type":"local","tag":"allowed","format":"binary","path":"allowed.srs"}]}}
                """;
            File.WriteAllText(source, first);
            var normalizedFirst = CustomConfigInjector.ReadImport(source);
            var settings = SettingsLoader.Copy(initial);
            settings.App.ConfigMode = "custom";
            if (registration == "legacy")
            {
                settings.App.CustomConfig = source;
                settings.App.CustomConfigs = [];
            }
            else
            {
                if (registration == "desktop-picker")
                    source = CustomConfigInjector.CopyToProgramData(source, "desk");
                settings.App.CustomConfigs = [new CustomConfigEntry { Name = "desk", Path = source }];
                settings.App.ActiveCustomConfig = ""; // Fall back to the first named entry.
            }
            var acceptedPath = CustomConfigInjector.GetAcceptedImportPath(source, registration == "legacy" ? null : "desk");
            Assert.NotEqual(source, acceptedPath);
            SettingsLoader.Save(settings);
            Assert.True(await engine.ApplyAsync(settings, TestContext.Current.CancellationToken));
            Assert.Equal(normalizedFirst, File.ReadAllText(acceptedPath));

            File.WriteAllText(source, normalizedFirst.Replace("192.0.2.41", "192.0.2.42"));
            var normalizedEdit = CustomConfigInjector.ReadImport(source);
            string? copyBeforeConfirmation = null;
            string? candidateJson = null;
            engine.ConfirmServiceReplacement = (_, json, _) =>
            {
                copyBeforeConfirmation = File.ReadAllText(acceptedPath);
                candidateJson = json;
                File.WriteAllText(source, normalizedFirst.Replace("192.0.2.41", "192.0.2.43"));
                return Task.FromResult(acceptEdit);
            };
            Assert.Equal(acceptEdit, await engine.ApplyAsync(settings, TestContext.Current.CancellationToken));
            Assert.Equal(normalizedFirst, copyBeforeConfirmation);
            Assert.NotNull(candidateJson);
            Assert.Contains("192.0.2.42", candidateJson);
            var accepted = acceptEdit ? normalizedEdit : normalizedFirst;
            Assert.Equal(accepted, File.ReadAllText(acceptedPath));
            using var raw = System.Text.Json.JsonDocument.Parse(accepted);
            Assert.Equal(srs, raw.RootElement.GetProperty("route").GetProperty("rule_set")[0].GetProperty("path").GetString());

            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var monitor = Assert.IsType<HealthMonitor>(typeof(VpnEngine).GetField("_healthMonitor", flags)!.GetValue(engine));
            void CheckProxy(string json)
            {
                using var recovered = System.Text.Json.JsonDocument.Parse(json);
                var proxy = Assert.Single(recovered.RootElement.GetProperty("outbounds").EnumerateArray(),
                    ob => ob.GetProperty("tag").GetString() == "proxy");
                Assert.Equal(acceptEdit ? "192.0.2.42" : "192.0.2.41", proxy.GetProperty("server").GetString());
            }
            void CheckRecovery()
            {
                var recover = typeof(HealthMonitor).GetMethod("GenerateConfigJson", flags)!;
                CheckProxy(Assert.IsType<string>(recover.Invoke(monitor, [new List<string>(), null])));
            }
            CheckRecovery();
            Assert.Equal(source, VpnEngine.ResolveCustomConfigPath(settings));

            if (acceptEdit)
            {
                File.Delete(source);
                CheckRecovery();
            }
            engine.Stop();
            var reopened = SettingsLoader.Load();
            using var restored = BuildEngine(new NullWindowsDnsHardening(), out _, out _);
            await restored.StartAsync(reopened, TestContext.Current.CancellationToken,
                skipVpnConflictCheck: true, restoreAcceptedImport: true);
            CheckProxy(File.ReadAllText(AppPaths.CurrentConfigPath));
            if (!acceptEdit) File.Delete(source);
            Assert.Equal(acceptedPath, VpnEngine.ResolveCustomConfigPath(reopened));
            if (registration != "legacy")
            {
                var removed = Assert.Single(reopened.App.CustomConfigs);
                reopened.App.CustomConfigs.Clear();
                CustomConfigInjector.ForgetAcceptedImport(removed, reopened.App.CustomConfigs);
                Assert.False(File.Exists(acceptedPath));
                var activeMonitor = Assert.IsType<HealthMonitor>(typeof(VpnEngine).GetField("_healthMonitor", flags)!.GetValue(restored));
                var recover = typeof(HealthMonitor).GetMethod("GenerateConfigJson", flags)!;
                CheckProxy(Assert.IsType<string>(recover.Invoke(activeMonitor, [new List<string>(), null])));
                Assert.False(File.Exists(acceptedPath));
            }
        }
        finally { StartupPipeline.WarmupHttp = previousWarmup; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ServiceSettingsReceipt_Characterization_FailedStartupPublicationRetiresChildAndRetryRestoresRecovery(
        bool refuseFirstCleanup)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses the Windows lifecycle with fake children.");
        var previousWarmup = StartupPipeline.WarmupHttp;
        StartupPipeline.WarmupHttp = new FakeHttpClient().Setup("generate_204", "");
        try
        {
            var (engine, _, handles, _, _, settings, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
            using var fixture = cleanup;
            engine.Stop();
            var source = Path.Combine(AppPaths.DataDir, "fixture-import.json");
            File.WriteAllText(source, """
                {"outbounds":[{"type":"socks","tag":"proxy","server":"192.0.2.41","server_port":1080},
                              {"type":"direct","tag":"direct"}]}
                """);
            settings.App.ConfigMode = "custom";
            settings.App.CustomConfigs = [new CustomConfigEntry { Name = "fixture", Path = source }];
            var snapshot = VpnEngine.ResolveCustomConfigFiles(settings).AcceptedPath!;
            Directory.CreateDirectory(snapshot);
            var statuses = new List<string>();
            engine.StatusChanged += statuses.Add;
            engine.ConfirmServiceReplacement = (_, _, _) => Task.FromResult(true);
            void ConfigureChild(int _) => handles[^1].RefuseKill = refuseFirstCleanup;
            engine.SingBoxStarted += ConfigureChild;
            var failure = await Record.ExceptionAsync(() => engine.StartAsync(settings, TestContext.Current.CancellationToken,
                skipVpnConflictCheck: true));
            engine.SingBoxStarted -= ConfigureChild;
            try
            {
                if (refuseFirstCleanup)
                    Assert.IsType<InvalidOperationException>(failure);
                else
                    Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
                Assert.Equal(2, handles.Count);
                Assert.Equal(!refuseFirstCleanup, handles[^1].HasExited);
                Assert.Equal(refuseFirstCleanup, engine.HasActiveTunnel);
                Assert.DoesNotContain("Warming up network...", statuses);
                Assert.DoesNotContain("VPN Router is running", statuses);
                Assert.False(await engine.ApplyAsync(settings, TestContext.Current.CancellationToken));
                if (refuseFirstCleanup)
                {
                    await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync(settings,
                        TestContext.Current.CancellationToken, skipVpnConflictCheck: true));
                    Assert.Equal(2, handles.Count);
                }
            }
            finally { handles[^1].RefuseKill = false; }
            Directory.Delete(snapshot);
            await engine.StartAsync(settings, TestContext.Current.CancellationToken, skipVpnConflictCheck: true);
            Assert.Equal(3, handles.Count);
            Assert.True(engine.HasActiveTunnel);
            Assert.Equal(CustomConfigInjector.ReadImport(source), File.ReadAllText(snapshot));

            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var monitor = Assert.IsType<HealthMonitor>(typeof(VpnEngine).GetField("_healthMonitor", flags)!.GetValue(engine));
            monitor.Stop();
            Assert.False(await engine.ApplyAsync(settings, TestContext.Current.CancellationToken));
            Assert.Equal(3, handles.Count);
            await engine.StartAsync(settings, TestContext.Current.CancellationToken, skipVpnConflictCheck: true);
            Assert.Equal(4, handles.Count);
            Assert.True(handles[2].HasExited);
            Assert.False(handles[3].HasExited);
            var restored = Assert.IsType<HealthMonitor>(typeof(VpnEngine).GetField("_healthMonitor", flags)!.GetValue(engine));
            var manager = Assert.IsType<SingBoxManager>(typeof(VpnEngine).GetField("_singBox", flags)!.GetValue(engine));
            Assert.True(restored.IsMonitoring(manager));
        }
        finally { StartupPipeline.WarmupHttp = previousWarmup; }
    }

    [Fact]
    public async Task Characterization_ChildExitReturnsWhileMonitorIsLockedAndStaleRecoveryIsDiscarded()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture uses the Windows lifecycle with fake children.");
        var previousWarmup = StartupPipeline.WarmupHttp;
        StartupPipeline.WarmupHttp = new FakeHttpClient().Setup("generate_204", "");
        try
        {
            var (engine, _, handles, firewall, _, settings, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
            using var fixture = cleanup;
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var monitor = Assert.IsType<HealthMonitor>(typeof(VpnEngine).GetField("_healthMonitor", flags)!.GetValue(engine));
            var gate = typeof(HealthMonitor).GetField("_settingsWork", flags)!.GetValue(monitor)!;
            using var returned = new ManualResetEventSlim();
            Task signal;
            Task stale;
            lock (gate)
            {
                signal = Task.Run(() => { handles[0].SignalExit(1); returned.Set(); });
                Assert.True(returned.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
                stale = monitor.QueueCrashRecoveryAsync(handles[0]);
                monitor.PauseForApply();
                monitor.ResumeAfterApply(new Profile { Name = "Receipt" }, settings, scan: null);
            }
            await Task.WhenAll(signal, stale);
            Assert.Equal(0, firewall.EnableBlockRulesCount);
            using var differentChild = new FakeProcessHandle(handles[0].Pid);
            await monitor.QueueCrashRecoveryAsync(differentChild);
            Assert.Equal(0, firewall.EnableBlockRulesCount);
            await monitor.QueueCrashRecoveryAsync(handles[0]);
            Assert.Equal(1, firewall.EnableBlockRulesCount);
        }
        finally { StartupPipeline.WarmupHttp = previousWarmup; }
    }

    [Fact]
    public async Task Apply_OnRunningEngine_RunsHotReloadFallbackToRestart()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite + SingBoxManager.Restart's Windows-specific TUN cleanup are Windows-only.");

        var (engine, dnsHardening, spawnedHandles, firewall, monitor, settings, cleanup) =
            await StartHappyPathAsync();
        using var _ = cleanup;

        Assert.True(engine.IsRunning);
        Assert.Single(spawnedHandles);
        var initialHandle = spawnedHandles[0];
        Assert.False(initialHandle.HasExited);

        var ok = await engine.ApplyAsync(settings, TestContext.Current.CancellationToken);

        Assert.True(ok);

        Assert.True(initialHandle.HasExited);

        Assert.True(spawnedHandles.Count >= 2,
            $"Expected at least 2 spawned handles (Start + Restart), got {spawnedHandles.Count}");

        var latestHandle = spawnedHandles[^1];
        Assert.False(latestHandle.HasExited);
        Assert.True(engine.IsRunning);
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
    public async Task Apply_RetiredDnsTunnelRetainsCurrentProcessAndAcceptedSettings()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture starts a Windows engine.");
        var (engine, _, spawnedHandles, _, _, settings, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
        using var fixture = cleanup;
        var initialHandle = Assert.Single(spawnedHandles);
        var previouslyAccepted = engine.AcceptedTunnel;
        var candidate = SettingsLoader.Copy(settings);
        var server = candidate.Vless.Servers[0];
        server.Protocol = "dns-tunnel";
        server.DnsDomain = "fixture.invalid";
        server.DnsResolvers = ["192.0.2.53:53"];
        server.DnsLeafCertPem = "fixture";
        var statuses = new List<string>();
        engine.StatusChanged += statuses.Add;

        Assert.False(await engine.ApplyAsync(candidate, TestContext.Current.CancellationToken));
        Assert.Contains(statuses, status => status.Contains("dns-tunnel", StringComparison.OrdinalIgnoreCase));
        Assert.False(initialHandle.HasExited);
        Assert.Single(spawnedHandles);
        Assert.Same(previouslyAccepted, engine.AcceptedTunnel);
    }

    [Fact]
    public async Task Apply_WhenTunPreparationFailsAfterStop_RollsBackWhenPreparationRecovers()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture exercises the Windows TUN preparation gate.");
        var (engine, _, spawnedHandles, _, _, settings, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
        using var fixture = cleanup;
        var initialHandle = Assert.Single(spawnedHandles);
        var previousJson = File.ReadAllText(AppPaths.CurrentConfigPath);
        var previouslyAccepted = engine.AcceptedTunnel;
        var manager = ReadEngineField<SingBoxManager>(engine, "_singBox");
        var health = ReadEngineField<HealthMonitor>(engine, "_healthMonitor");
        var lookup = TunAdapterDiagnostics.ResolveNativePnpDeviceIds;
        var useNativePnp = TunAdapterDiagnostics.RequiresNativePnpApi;
        var previousRunner = TunAdapterDiagnostics.Runner;
        var preparationAttempts = 0;
        TunAdapterDiagnostics.RequiresNativePnpApi = () => true;
        TunAdapterDiagnostics.ResolveNativePnpDeviceIds = _ => new NativePnpLookupResult(true, [], null);
        TunAdapterDiagnostics.Runner = new FakeProcessRunner()
            .OnRun(request => request.ExecutablePath == "netsh" && request.Arguments.Contains("show"), _ =>
            {
                // The first enumeration names a stale adapter without an exact PnP identity.
                var output = Interlocked.Increment(ref preparationAttempts) == 1
                    ? "Enabled  Connected  Dedicated  VPNRouter-TUN" : "";
                return Task.FromResult(new ProcessResult(0, output, "", TimeSpan.Zero, false));
            });

        try
        {
            var outcome = await engine.ApplyWithOutcomeAsync(settings, TestContext.Current.CancellationToken);
            Assert.Equal(TunnelApplyOutcome.RolledBack, outcome);
            Assert.Equal(2, preparationAttempts);
            Assert.True(initialHandle.HasExited);
            Assert.Equal(2, spawnedHandles.Count);
            Assert.Same(previouslyAccepted, engine.AcceptedTunnel);
            Assert.Same(spawnedHandles[1], manager.OwnedProcessHandle);
            Assert.True(health.IsMonitoring(manager));
            Assert.Equal(previousJson, File.ReadAllText(AppPaths.CurrentConfigPath));
        }
        finally
        {
            TunAdapterDiagnostics.ResolveNativePnpDeviceIds = lookup;
            TunAdapterDiagnostics.RequiresNativePnpApi = useNativePnp;
            TunAdapterDiagnostics.Runner = previousRunner;
        }
    }

    [Theory]
    [InlineData("before-retirement", true, false, TunnelApplyOutcome.RejectedPreviousRuntimeLive)]
    [InlineData("before-publish", true, false, TunnelApplyOutcome.RolledBack)]
    [InlineData("at-spawn-admission", true, false, TunnelApplyOutcome.RolledBack)]
    [InlineData("before-spawn-returns", true, false, TunnelApplyOutcome.RolledBack)]
    [InlineData("at-spawn-admission", false, false, TunnelApplyOutcome.TunnelUnavailable)]
    [InlineData("before-spawn-returns", true, true, TunnelApplyOutcome.TunnelUnavailable)]
    public async Task Apply_UsesConfirmedRetirementAndIndependentRollbackAdmission(string failure,
        bool rollbackAdmitted, bool rollbackSpawnFails, TunnelApplyOutcome expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture drives the Windows launch path with a fake process runner.");
        var events = new List<string>();
        var (engine, dns, handles, firewall, _, settings, cleanup) = await StartHappyPathAsync(
            isolatedProfile: true, blockOnVpnFail: true, dnsLockdown: true, beforeSpawn: attempt =>
            {
                if (attempt == 1) return;
                using var probe = new TunOwnershipLock();
                events.Add(probe.TryReserveForCleanup() ? "lease-lost" : "lease-held");
                events.Add("launch-attempt");
                if (failure == "before-spawn-returns" && (attempt == 2 || rollbackSpawnFails))
                    throw new IOException("Synthetic spawn failure.");
            });
        using var fixture = cleanup;
        var original = Assert.Single(handles);
        var currentJson = File.ReadAllText(AppPaths.CurrentConfigPath);
        var manager = ReadEngineField<SingBoxManager>(engine, "_singBox");
        var health = ReadEngineField<HealthMonitor>(engine, "_healthMonitor");
        var originalGeneration = manager.SpawnGeneration;
        var originalRetirement = manager.RetirementGeneration;
        var accepted = engine.AcceptedTunnel;
        var checks = 0;
        var deniedAt = failure switch
        {
            "before-retirement" => 2,
            "before-publish" => 3,
            "at-spawn-admission" => 4,
            _ => int.MaxValue
        };

        firewall.OnEnable = () => events.Add(original.HasExited ? "protection-late" : "protection-armed");
        manager.MayRestartAcceptedTunnel = () =>
        {
            events.Add(original.HasExited ? "rollback-admission" : "rollback-too-early");
            return rollbackAdmitted;
        };
        bool AdmitCandidate()
        {
            if (++checks != deniedAt) return true;
            events.Add(original.HasExited ? "candidate-denied-after-stop" : "candidate-denied-before-stop");
            return false;
        }
        var candidate = SettingsLoader.Copy(settings);
        candidate.App.DnsLeakLockdown = false;
        candidate.Vless.Servers[0].Server = "192.0.2.42";

        var outcome = await engine.ApplyWithOutcomeAsync(candidate, TestContext.Current.CancellationToken,
            mayReplaceTunnel: AdmitCandidate);

        Assert.Equal(expected, outcome);
        Assert.Equal("protection-armed", events[0]);
        Assert.DoesNotContain("lease-lost", events);
        Assert.DoesNotContain("rollback-too-early", events);
        Assert.Empty(dns.ReconcileCalls);
        Assert.Equal(expected != TunnelApplyOutcome.TunnelUnavailable, health.IsMonitoring(manager));
        Assert.Equal(expected == TunnelApplyOutcome.RolledBack ? originalGeneration + 1 : originalGeneration,
            manager.SpawnGeneration);
        if (expected == TunnelApplyOutcome.RejectedPreviousRuntimeLive)
        {
            Assert.Equal(new[] { "protection-armed", "candidate-denied-before-stop" }, events);
            Assert.Equal(originalRetirement, manager.RetirementGeneration);
            Assert.Equal(0, original.KillCallCount);
        }
        else
        {
            Assert.True(original.HasExited);
            Assert.True(manager.RetirementGeneration > originalRetirement);
            Assert.Contains("rollback-admission", events);
            Assert.DoesNotContain("candidate-denied-before-stop", events);
        }

        if (expected == TunnelApplyOutcome.TunnelUnavailable)
        {
            Assert.Null(engine.AcceptedTunnel);
            Assert.Null(engine.SingBoxPid);
            Assert.Equal(0, firewall.DisableBlockRulesCount);
        }
        else
        {
            Assert.Same(accepted, engine.AcceptedTunnel);
            Assert.Equal(currentJson, File.ReadAllText(AppPaths.CurrentConfigPath));
            Assert.Equal(handles[^1].Pid, engine.SingBoxPid);
            Assert.Equal(1, firewall.DisableBlockRulesCount);
        }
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

    [Fact]
    public async Task Apply_CommitsDnsLockdownDisableBeforePublishingSuccess()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture starts a Windows engine.");
        var (engine, dns, handles, _, _, settings, cleanup) = await StartHappyPathAsync(dnsLockdown: true);
        using var fixture = cleanup;
        var original = Assert.Single(handles);
        var candidate = SettingsLoader.Copy(settings);
        candidate.App.DnsLeakLockdown = false;
        var published = false;
        engine.StatusChanged += status =>
        {
            if (!status.StartsWith("Applied (", StringComparison.Ordinal)) return;
            var reconcile = Assert.Single(dns.ReconcileCalls);
            Assert.False(reconcile.Settings!.App.DnsLeakLockdown);
            Assert.True(original.HasExited);
            Assert.Equal(handles[1].Pid, engine.SingBoxPid);
            published = true;
        };

        Assert.Equal(TunnelApplyOutcome.Applied,
            await engine.ApplyWithOutcomeAsync(candidate, TestContext.Current.CancellationToken));
        Assert.True(published);
        Assert.Equal(0, dns.RestoreCount);
    }

    [Fact]
    public async Task Failover_RevokedBeforeRetirementKeepsOriginalHandleAndFirewall()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture exercises Windows firewall continuity.");
        var (engine, _, spawnedHandles, firewall, _, _, cleanup) =
            await StartHappyPathAsync(isolatedProfile: true, blockOnVpnFail: true);
        using var fixture = cleanup;
        var original = Assert.Single(spawnedHandles);
        var accepted = Assert.IsType<AcceptedTunnelInfo>(engine.AcceptedTunnel);
        var (failover, captured, generation, store, revoke) = CaptureSubscriptionFailover(engine);
        var manager = ReadEngineField<SingBoxManager>(engine, "_singBox");
        var health = ReadEngineField<HealthMonitor>(engine, "_healthMonitor");
        var revoked = false;
        engine.StatusChanged += status =>
        {
            if (status != "Scanning processes..." || revoked) return;
            revoked = true;
            revoke();
        };

        var outcome = await engine.HandlePostStartFailureAsync(failover, "fixture", captured, generation,
            probeChild: null, TestContext.Current.CancellationToken);

        Assert.True(revoked);
        Assert.False(Assert.IsType<FailoverOutcome>(outcome).Switched);
        Assert.Same(original, manager.OwnedProcessHandle);
        Assert.False(original.HasExited);
        Assert.Equal(0, original.KillCallCount);
        Assert.Single(spawnedHandles);
        Assert.Same(accepted, engine.AcceptedTunnel);
        Assert.True(health.IsMonitoring(manager));
        Assert.Equal(1, firewall.CreateBlockRulesCount);
        Assert.Equal(0, firewall.EnableBlockRulesCount);
        Assert.Equal(0, firewall.DisableBlockRulesCount);
        Assert.Equal(0, firewall.DeleteAllRulesCount);
        Assert.Equal(0, firewall.DisposeCount);
        Assert.Equal("main", store.Load().Vless.ActiveServer);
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
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public async Task SubscriptionReconnectRequiresProxyTrafficBeforeCommit(bool pinned, bool backupResponds, bool projected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fake process runner drives the Windows lifecycle.");
        var (engine, _, handles, _, _, settings, cleanup) = await StartHappyPathAsync(isolatedProfile: true);
        using var fixture = cleanup;
        var original = Assert.IsType<AcceptedTunnelInfo>(engine.AcceptedTunnel);
        var backup = Assert.Single(SettingsLoader.Copy(settings).Vless.Servers);
        backup.Name = "backup";
        backup.Server = "10.0.0.2";
        var feed = new SubscriptionEntry { Url = "https://fixture.invalid/reconnect", Servers = [backup] };
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [feed];
        settings.App.ActiveSubscriptionId = feed.Id;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(backup);
        settings.App.ActiveSubscriptionServer = backup.Name;
        if (pinned)
            settings.App.SubscriptionPreference = new() { FeedId = feed.Id, RowKey = settings.App.ActiveSubscriptionRow };
        if (projected)
        {
            Assert.Equal(1, await SubscriptionResolver.ResolveAsync(settings, false, ct: TestContext.Current.CancellationToken));
            Assert.Equal("generated", settings.App.ConfigMode);
        }
        else VlessServersResolver.Resolve(settings);

        using var handler = new ConfigSanityCheckTests.MockHandler([
            () => new HttpResponseMessage(System.Net.HttpStatusCode.GatewayTimeout),
            () => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(backupResponds ? """{"delay":18}""" : """{"delay":0}""")
            }]);
        using var http = new HttpClient(handler);
        var field = typeof(VpnEngine).GetField("_sanityCheck",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        using var previous = (ConfigSanityCheck?)field.GetValue(engine);
        field.SetValue(engine, new ConfigSanityCheck(httpClient: http));
        var result = await engine.ApplyWithOutcomeAsync(settings, TestContext.Current.CancellationToken, forceRestart: true);

        Assert.Equal(backupResponds ? TunnelApplyOutcome.Applied : TunnelApplyOutcome.RolledBack, result);
        Assert.Equal(2, handler.Calls);
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("/proxies/proxy/delay", request.AbsolutePath);
            Assert.Contains("url=https://", Uri.UnescapeDataString(request.Query), StringComparison.Ordinal);
        });
        Assert.True(engine.HasActiveTunnel);
        Assert.False(handles[^1].HasExited);
        if (backupResponds) Assert.Equal(backup.Name, engine.AcceptedTunnel!.Server.Name);
        else Assert.Same(original, engine.AcceptedTunnel);
    }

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
    public void Apply_PausesRecoveryBeforeCapturingReplacementIdentityAndSnapshot()
    {
        var source = ReadVpnEngineSource();
        var start = source.IndexOf("private async Task<TunnelApplyOutcome> ApplyGatedAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "ApplyGatedAsync is missing");
        var end = source.IndexOf("private void ReconcileCommittedProtection", start, StringComparison.Ordinal);
        Assert.True(end > start, "ApplyGatedAsync end marker is missing");
        var body = source[start..end];

        var pause = body.IndexOf("_healthMonitor.PauseForApply()", StringComparison.Ordinal);
        var identity = body.IndexOf("replacementRuntimeIdentity = _singBox.CaptureRuntimeIdentity()", StringComparison.Ordinal);
        var snapshot = body.IndexOf("lastGoodJson = File.ReadAllText(snapshotPath)", StringComparison.Ordinal);
        var replacement = body.IndexOf("ReloadConfigJsonWithOutcome(configJson", StringComparison.Ordinal);

        Assert.True(pause >= 0 && pause < identity,
            "Recovery must be paused before the replaced runtime identity is captured.");
        Assert.True(identity >= 0 && identity < snapshot,
            "The replaced runtime identity must be captured before its rollback document.");
        Assert.True(snapshot >= 0 && snapshot < replacement,
            "The rollback document must be read before the runtime is replaced.");
        Assert.Contains("_singBox.RetirementGeneration != baselineRetirementGeneration", body, StringComparison.Ordinal);
        Assert.Contains("_singBox.IsRuntimeIdentityLive(BaselineIdentity())", body, StringComparison.Ordinal);
        var commit = body.IndexOf("CommitTunnelInfo(tunnelInfo)", StringComparison.Ordinal);
        var policy = body.IndexOf("ReconcileCommittedProtection(configJson", StringComparison.Ordinal);
        Assert.True(replacement < commit && commit < policy);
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
    public async Task Apply_WithoutRollbackSnapshot_IsRefusedBeforeReplacement()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite + SingBoxManager.Restart's Windows-specific TUN cleanup are Windows-only.");

        var (engine, _, spawnedHandles, firewall, _, settings, cleanup) = await StartHappyPathAsync();
        using var fixture = cleanup;

        var initialInfo = engine.AcceptedTunnel;
        Assert.NotNull(initialInfo);
        Assert.Equal(1, spawnedHandles.Count);
        File.Delete(AppPaths.CurrentConfigPath);

        var applied = await engine.ApplyAsync(settings, TestContext.Current.CancellationToken);

        Assert.False(applied);
        Assert.Equal(1, spawnedHandles.Count);
        Assert.Same(initialInfo, engine.AcceptedTunnel);
        Assert.True(engine.IsRunning);
        Assert.Equal(0, firewall.EnableBlockRulesCount);
    }

    [Fact]
    public async Task Apply_WhenReplacementCannotStart_ReleasesProtectionForTheUnchangedRuntime()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture starts a Windows engine.");
        var (engine, _, spawnedHandles, firewall, _, settings, cleanup) =
            await StartHappyPathAsync(isolatedProfile: true, blockOnVpnFail: true);
        using var fixture = cleanup;
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var manager = Assert.IsType<SingBoxManager>(typeof(VpnEngine).GetField("_singBox", flags)!.GetValue(engine));
        var lease = typeof(SingBoxManager).GetField("_ownsTunLock", flags)!;
        var previous = engine.AcceptedTunnel;
        var releasedBefore = firewall.DisableBlockRulesCount;

        lease.SetValue(manager, false);
        try
        {
            Assert.False(await engine.ApplyAsync(settings, TestContext.Current.CancellationToken));
            Assert.Single(spawnedHandles);
            Assert.Same(previous, engine.AcceptedTunnel);
            Assert.Equal(1, firewall.EnableBlockRulesCount);
            Assert.Equal(releasedBefore + 1, firewall.DisableBlockRulesCount);
        }
        finally { lease.SetValue(manager, true); }
    }

    [Fact]
    public async Task Apply_DesktopRollbackNotConfirmed_DoesNotPresentOldBaselineAsActive()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite + SingBoxManager.Restart's Windows-specific TUN cleanup are Windows-only.");

        var (engine, _, spawnedHandles, firewall, _, settings, cleanup) =
            await StartHappyPathAsync(isolatedProfile: true, blockOnVpnFail: true,
                controllerTransport: new SecretRoutingHttpClient(rejectAllProxies: true));
        using var fixture = cleanup;

        var previousJson = File.ReadAllText(AppPaths.CurrentConfigPath);
        Assert.NotNull(engine.AcceptedTunnel);

        var candidate = SettingsLoader.Copy(settings);
        candidate.Vless.Servers[0].Server = "192.0.2.43";

        var applied = await engine.ApplyAsync(candidate, TestContext.Current.CancellationToken);

        Assert.False(applied);
        Assert.Null(engine.AcceptedTunnel);
        Assert.Equal(previousJson, File.ReadAllText(AppPaths.CurrentConfigPath));
        Assert.Equal(3, spawnedHandles.Count);
        Assert.True(spawnedHandles[^1].HasExited);
        Assert.False(engine.IsRunning);
        Assert.Equal(1, firewall.EnableBlockRulesCount);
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
    public async Task Apply_OnRunningEngine_DoesNotMutateDnsHardening()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only.");

        var (engine, dnsHardening, spawnedHandles, firewall, monitor, settings, cleanup) =
            await StartHappyPathAsync();
        using var _ = cleanup;

        Assert.Equal(1, dnsHardening.ApplyCount);
        Assert.Equal(0, dnsHardening.RestoreCount);

        var ok = await engine.ApplyAsync(settings, TestContext.Current.CancellationToken);
        Assert.True(ok);

        Assert.Equal(1, dnsHardening.ApplyCount);
        Assert.Equal(0, dnsHardening.RestoreCount);
    }

    [Fact]
    public async Task Apply_AfterStop_ReturnsFalse_AndDoesNotRespawn()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only.");

        var (engine, dnsHardening, spawnedHandles, firewall, monitor, settings, cleanup) =
            await StartHappyPathAsync();
        using var _ = cleanup;

        Assert.NotNull(engine.AcceptedTunnel);
        engine.Stop();
        Assert.Null(engine.AcceptedTunnel);
        var handlesAfterStop = spawnedHandles.Count;

        var ok = await engine.ApplyAsync(settings, TestContext.Current.CancellationToken);

        Assert.False(ok);
        Assert.Equal(handlesAfterStop, spawnedHandles.Count);
        Assert.False(engine.IsRunning);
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

    [Fact]
    public async Task Apply_OnRunningEngine_PreservesFirewallAndMonitorReferences()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only.");

        var (engine, dnsHardening, spawnedHandles, firewall, monitor, settings, cleanup) =
            await StartHappyPathAsync();
        using var _ = cleanup;

        Assert.Equal(1, monitor.StartCount);

        Assert.Equal(0, firewall.CreateBlockRulesCount);

        var ok = await engine.ApplyAsync(settings, TestContext.Current.CancellationToken);
        Assert.True(ok);

        Assert.Equal(1, monitor.StartCount);
        Assert.Equal(0, monitor.StopCount);
        Assert.Equal(0, firewall.CreateBlockRulesCount);
        Assert.Equal(0, firewall.DeleteAllRulesCount);
    }

    private static string ReadVpnEngineSource()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 10 && directory != null; depth++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "VPNRouter.Core", "Services", "VpnEngine.cs");
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException("VpnEngine.cs");
    }
}
