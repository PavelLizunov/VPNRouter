using System.Net;
using System.Net.Sockets;
using Serilog;
using VPNRouter.Core;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class StartupPipelineTests : IDisposable
{
    private readonly InMemorySettingsStore _store = new();
    private readonly bool _wasSafeMode;

    public StartupPipelineTests()
    {
        _wasSafeMode = SafeMode.Enabled;
        SafeMode.Enabled = true;
    }

    public void Dispose()
    {
        SafeMode.Enabled = _wasSafeMode;
    }

    private static VlessServerEntry MakeServer(
        string name, string host, int port = 443) =>
        new()
        {
            Name = name,
            Server = host,
            Port = port,
            Uuid = "11111111-2222-3333-4444-" + host.GetHashCode().ToString("X").PadLeft(12, '0'),
            Flow = "xtls-rprx-vision",
            Security = "reality",
            Reality = new VlessRealityConfig
            {
                Enabled = true,
                ServerName = "www.microsoft.com",
                Fingerprint = "chrome",
                PublicKey = "gDawCMB0X6iGXZkG8nZIFW5TaaW29x0DMzWijN-gc2A",
                ShortId = "d86e92a0c6dd2271"
            }
        };

    private static AppSettings BuildBaseSettings(string configMode = "generated") =>
        new()
        {
            App = new AppConfig
            {
                LogLevel = "info",
                BypassRussianTraffic = false,
                ConfigMode = configMode,
                RoutingMode = "split",
                Subscriptions = new List<SubscriptionEntry>()
            },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings(),
            Vless = new VlessConfig(),
            ActiveProfile = "TestProfile"
        };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SubscriptionWarmup_BothHttpsProbesFail_NeverConnectsAndStopsOnCancellation(bool controllerError)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        lifetime.CancelAfter(TimeSpan.FromSeconds(15));
        var ct = lifetime.Token;
        using var server = new LoopbackDelayController("127.0.0.1", false, ct);
        var settings = BuildSubscriptionSettings("ordinary");
        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store, new NullWindowsDnsHardening());
        var direct = new FakeHttpClient().Setup("generate_204", "");
        var previousWarmup = StartupPipeline.WarmupHttp;
        StartupPipeline.WarmupHttp = direct;
        try
        {
            var tunnel = new AcceptedTunnelInfo(settings, "{}", "", server.Controller,
                new Dictionary<string, VlessServerEntry>());
            var warmup = pipeline.ScheduleStartupProbes(401, settings, false, server.Controller, ct, tunnel);
            Assert.Null(tunnel.ExactProxyHttpsWarmupSucceeded);

            await server.ServeDelayAsync(DeepVerifyConstants.ProbeUrl, fail: true, unauthorized: controllerError);
            Assert.Empty(host.ConnectedPids);
            await server.ServeDelayAsync(DeepVerifyConstants.NoContentProbeUrl, fail: true);
            Assert.Empty(host.ConnectedPids);
            await server.ServeDelayAsync(DeepVerifyConstants.ProbeUrl, fail: true);
            Assert.Empty(host.ConnectedPids);
            Assert.DoesNotContain(host.Statuses,
                status => status.StartsWith("Connected (", StringComparison.Ordinal));

            if (controllerError) Assert.Null(tunnel.ExactProxyHttpsWarmupSucceeded);
            else Assert.False(tunnel.ExactProxyHttpsWarmupSucceeded);
            lifetime.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => warmup.WaitAsync(TestContext.Current.CancellationToken));
            Assert.Empty(host.ConnectedPids);
            Assert.Empty(direct.SentRequests);
        }
        finally { StartupPipeline.WarmupHttp = previousWarmup; }
    }

    private static AppSettings BuildSubscriptionSettings(string selection)
    {
        var settings = BuildBaseSettings("subscribe");
        settings.App.RoutingMode = "split";
        var active = MakeServer("active", "active.invalid");
        var feed = new SubscriptionEntry { Enabled = true, Servers = [active] };
        settings.App.Subscriptions = [feed];
        settings.Vless.Servers = [active];
        settings.Vless.ActiveServer = active.Name;
        settings.SingBox.ClashApi = "127.0.0.1:0";
        settings.SingBox.ClashApiSecret = "unused-edit";
        switch (selection)
        {
            case "projected":
            case "ordinary":
                settings.App.ActiveSubscriptionServer = active.Name;
                break;
            case "manual-pin":
                settings.App.ActiveSubscriptionServer = active.Name;
                settings.App.SubscriptionPreference = new()
                {
                    FeedId = feed.Id,
                    RowKey = SubscriptionEntry.RowKey(active),
                };
                break;
            case "legacy-auto":
                settings.App.ActiveSubscriptionServer = active.Name;
                settings.Vless.AutoSelectBestServer = true;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(selection));
        }
        return settings;
    }

    private sealed class LoopbackDelayController : IDisposable
    {
        private readonly TcpListener _server;
        private readonly CancellationToken _ct;

        public (Uri Endpoint, string? Secret) Controller { get; }

        public LoopbackDelayController(string bind, bool ipv6, CancellationToken ct)
        {
            _ct = ct;
            _server = new TcpListener(ipv6 ? IPAddress.IPv6Loopback : IPAddress.Loopback, 0);
            if (ipv6) _server.Server.DualMode = false;
            _server.Start();
            var config = System.Text.Json.JsonSerializer.Serialize(new
            {
                experimental = new
                {
                    clash_api = new
                    {
                        external_controller = $"{bind}:{((IPEndPoint)_server.LocalEndpoint).Port}",
                        secret = "delay-fixture"
                    }
                }
            });
            Controller = ClashSingBoxApi.ReadLocalController(config);
        }

        public async Task ServeDelayAsync(string target, int timeoutMs = 5000, bool fail = false, bool unauthorized = false)
        {
            using var client = await _server.AcceptTcpClientAsync(_ct);
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, leaveOpen: true);
            var request = await reader.ReadLineAsync(_ct);
            Assert.StartsWith("GET /proxies/proxy/delay?", request);
            Assert.Contains("url=" + Uri.EscapeDataString(target), request);
            Assert.Contains($"&timeout={timeoutMs} ", request);
            var headers = new List<string>();
            while (await reader.ReadLineAsync(_ct) is { Length: > 0 } header) headers.Add(header);
            Assert.Contains($"Host: {Controller.Endpoint.Authority}", headers);
            Assert.Contains("Authorization: Bearer delay-fixture", headers);
            const string body = """{"delay":23}""";
            var status = unauthorized ? "401 Unauthorized" : fail ? "504 Gateway Timeout" : "200 OK";
            await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"), _ct);
        }

        public void Dispose() => _server.Dispose();
    }

    [Fact]
    public async Task SafeMode_ForcesFullTunnelRoutingIntoSettingsAndConfig()
    {
        var settings = BuildBaseSettings();
        settings.Vless.Servers = new List<VlessServerEntry>
        {
            MakeServer("main", "104.194.156.93", 443)
        };
        settings.Vless.ActiveServer = "main";
        settings.App.RoutingMode = "split";
        settings.ActiveProfile = "TestProfile";

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var result = await pipeline.ExecuteAsync(
            new StartupContext(settings, StartupMode.HotReload),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal("FullTunnel", result.Profile!.Name);
        Assert.Equal("full", settings.App.RoutingMode);

        using var doc = System.Text.Json.JsonDocument.Parse(result.ConfigJson!);
        var final = doc.RootElement.GetProperty("route").GetProperty("final").GetString();
        Assert.NotEqual("direct", final);
    }

    [Fact]
    public async Task SetupFirewall_FullTunnel_SelectedProfileBlockOnFail_ArmsKillSwitch()
    {
        var (thrown, host) = await RunFirewallWalkAsync("full", "Discord_Privacy");

        Assert.IsType<FirewallCapturedSentinelException>(thrown);
        Assert.Equal(1, host.CapturedFirewall.CreateBlockRulesCount);
        Assert.True(host.CapturedFirewall.LastIsFullTunnel);
    }

    [Fact]
    public async Task SetupFirewall_FullTunnel_NoBlockIntent_DoesNotArm()
    {
        var (thrown, host) = await RunFirewallWalkAsync("full", "Browsers");

        Assert.IsNotType<FirewallCapturedSentinelException>(thrown);
        Assert.Equal(0, host.CapturedFirewall.CreateBlockRulesCount);
    }

    private async Task<(Exception? Thrown, TestStartupHost Host)> RunFirewallWalkAsync(
        string routingMode, string? activeProfile)
    {
        var settings = BuildBaseSettings();
        settings.App.RoutingMode = routingMode;
        settings.App.FlushDnsOnStart = false;
        settings.App.BypassRussianTraffic = false;
        settings.ActiveProfile = activeProfile!;
        settings.Vless.Servers = new List<VlessServerEntry> { MakeServer("main", "104.194.156.93", 443) };
        settings.Vless.ActiveServer = "main";

        using var profile = new LocalProfileFixture(
            settings, activeProfile ?? "FirewallLifecycle", blockOnVpnFail: activeProfile == "Discord_Privacy");

        var fakeBin = OperatingSystem.IsWindows()
            ? Path.Combine(Path.GetTempPath(), $"vpnrouter-fake-singbox-{Guid.NewGuid():N}.exe")
            : AppPaths.SingBoxExePath;
        var createdFakeBin = !File.Exists(fakeBin);
        if (createdFakeBin)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fakeBin)!);
            File.WriteAllText(fakeBin, "fake");
        }
        settings.SingBox.ExecutablePath = fakeBin;

        var host = new TestStartupHost();
        host.CapturedFirewall.AbortAfterCapture = true;
        var pipeline = new StartupPipeline(host, _store);

        var prevSafeMode = SafeMode.Enabled;
        SafeMode.Enabled = false;
        try
        {
            var thrown = await Record.ExceptionAsync(async () =>
                await pipeline.ExecuteAsync(
                    new StartupContext(settings, StartupMode.ColdStart, SkipVpnConflictCheck: true),
                    TestContext.Current.CancellationToken));
            return (thrown, host);
        }
        finally
        {
            SafeMode.Enabled = prevSafeMode;
            if (createdFakeBin)
            {
                try { File.Delete(fakeBin); } catch { }
            }
        }
    }

    internal sealed class CapturingFirewall : IFirewallManager
    {
        public int CreateBlockRulesCount { get; private set; }
        public bool? LastIsFullTunnel { get; private set; }
        public bool AbortAfterCapture { get; set; }

        public void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true)
        {
            CreateBlockRulesCount++;
            LastIsFullTunnel = isFullTunnel;
            if (AbortAfterCapture)
                throw new FirewallCapturedSentinelException();
        }

        public void EnableBlockRules() { }
        public void DisableBlockRules() { }
        public void DeleteAllRules() { }
        public void Dispose() { }
    }

    internal sealed class FirewallCapturedSentinelException : Exception
    {
        public FirewallCapturedSentinelException()
            : base("sentinel: firewall CreateBlockRules captured (test abort)") { }
    }

    internal sealed class TestStartupHost : StartupHostInternal
    {
        private sealed class StubProcessScanner : IProcessScanner
        {
            public ScanResult ScanForProfile(Profile profile) =>
                new() { ProcessNames = new List<string>(), ScannedAt = DateTime.Now };
        }

        public ILogger? Logger { get; init; }
        public AutoFailoverEngine? Failover { get; init; }
        public IProcessScanner Scanner { get; } = new StubProcessScanner();
        public CapturingFirewall CapturedFirewall { get; } = new();
        public Func<IFirewallManager> FirewallFactory { get; }
        public Func<IProcessMonitor> MonitorFactory { get; } =
            () => throw new InvalidOperationException(
                "TestStartupHost: phase 8 should not run in HotReload tests");

        public TestStartupHost()
        {
            FirewallFactory = () => CapturedFirewall;
        }

        public SingBoxManager? SingBox => SetSingBox;
        public IFirewallManager? Firewall => SetFirewall;

        public List<string> Statuses { get; } = new();
        public List<string> Warnings { get; } = new();
        public string? ActiveServerAddress { get; private set; }
        public string? ActiveConfigMode { get; private set; }
        public string? ActiveRoutingMode { get; private set; }
        public string? TunFingerprint { get; private set; }
        public Profile? ActiveProfile { get; private set; }
        public ScanResult? ScanResultRecorded { get; private set; }
        public SingBoxManager? SetSingBox { get; private set; }
        public IFirewallManager? SetFirewall { get; private set; }
        public IProcessMonitor? SetEtw { get; private set; }
        public HealthMonitor? SetHealth { get; private set; }
        public bool SanityCheckEnsured { get; private set; }
        public string? FailoverMessage { get; private set; }
        public bool AutoFailoverInvoked => FailoverMessage != null;
        public StartupProxyProbe? PostStartProbe { get; private set; }

        public void OnStatus(string message) => Statuses.Add(message);
        public void OnWarning(string message) => Warnings.Add(message);
        public void OnSingBoxStarted(int pid) { }
        public List<int> ConnectedPids { get; } = new();
        public void OnConnected(int pid) => ConnectedPids.Add(pid);
        public bool IsCurrentStart(int pid) => true;
        public void OnRestartAttempted(int attempt, int max) { }
        public void OnFailoverRequested(string reason) { }
        public void OnAutoFailoverTriggered(string message) =>
            FailoverMessage = message;
        public void OnProcessDetected(string name, int pid) { }
        public void SetActiveServerAddress(string address) =>
            ActiveServerAddress = address;
        public void SetActiveModes(string configMode, string routingMode, string tunFingerprint)
        {
            ActiveConfigMode = configMode;
            ActiveRoutingMode = routingMode;
            TunFingerprint = tunFingerprint;
        }
        public void SetActiveProfile(Profile profile) => ActiveProfile = profile;
        public void SetScanResult(ScanResult result) => ScanResultRecorded = result;
        public void SetSingBoxManager(SingBoxManager manager) => SetSingBox = manager;
        public void SetFirewallManager(IFirewallManager firewall) => SetFirewall = firewall;
        public void SetProcessMonitor(IProcessMonitor etw) => SetEtw = etw;
        public void SetHealthMonitor(HealthMonitor monitor) => SetHealth = monitor;

        public void EnsureSanityCheckScaffolding(
            AppSettings settings, out ConfigSanityCheck sanityCheck)
        {
            SanityCheckEnsured = true;
            sanityCheck = new ConfigSanityCheck();
        }

        public AutoFailoverEngine WireFailover(ConfigSanityCheck sanityCheck) =>
            Failover ?? new(new AppSettings(), sanityCheck);

        public AutoFailoverEngine WireFailoverWithStop(ConfigSanityCheck sanityCheck) =>
            new(new AppSettings(), sanityCheck);

        public void SchedulePostStartProbe(
            AppSettings settings,
            ConfigSanityCheck sanityCheck,
            StartupProxyProbe probeProxy,
            CancellationToken ct)
        {
            PostStartProbe = probeProxy;
        }
    }
}
