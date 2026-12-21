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
    [InlineData("[::1]", true, false)]
    [InlineData("[::]", true, false)]
    [InlineData("localhost", true, false)]
    [InlineData("localhost", false, false)]
    [InlineData("127.0.0.1", false, true)]
    [InlineData("127.0.0.1", false, false, true)]
    public async Task StartupProbes_UseAcceptedControllerForSingleOutboundWarmupAndDelay(
        string bind, bool ipv6, bool dnstt, bool automatic = false)
    {
        Assert.SkipUnless(!ipv6 || Socket.OSSupportsIPv6, "IPv6 loopback is required.");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        lifetime.CancelAfter(TimeSpan.FromSeconds(15));
        var ct = lifetime.Token;
        using var server = new LoopbackDelayController(bind, ipv6, ct);
        var controller = server.Controller;
        const string googleProbe = "http://www.gstatic.com/generate_204";

        var settings = BuildBaseSettings(configMode: ipv6 ? "generated" : "Generated");
        settings.SingBox.ClashApi = "127.0.0.1:0";
        settings.SingBox.ClashApiSecret = "unused-edit";
        var active = MakeServer("active", "active.invalid");
        active.UseAsSingleOutbound = !dnstt && !automatic;
        if (automatic)
        {
            settings.App.ConfigMode = "subscribe";
            settings.App.RoutingMode = "split";
            settings.App.Subscriptions = [new() { Enabled = true, Servers = [active] }];
            settings.App.SubscriptionPreference = new() { Automatic = true };
        }
        if (dnstt)
        {
            settings.App.ConfigMode = "subscribe";
            active.Protocol = "dnstt";
            active.Dnstt = new DnsttProfile();
        }
        settings.Vless.Servers = [active];
        settings.Vless.ActiveServer = active.Name;
        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store, new NullWindowsDnsHardening());
        var previousWarmup = StartupPipeline.WarmupHttp;
        StartupPipeline.WarmupHttp = new FakeHttpClient();
        try
        {
            var warmup = pipeline.ScheduleStartupProbes(401, settings, false, controller, ct);
            if (dnstt) await server.ServeDelayAsync(DeepVerifyConstants.ProbeUrl, timeoutMs: 8000);
            else if (automatic)
            {
                await server.ServeDelayAsync(DeepVerifyConstants.ProbeUrl, fail: true);
                Assert.Empty(host.ConnectedPids);
                await server.ServeDelayAsync(DeepVerifyConstants.NoContentProbeUrl);
            }
            else await server.ServeDelayAsync(googleProbe);
            await warmup.WaitAsync(ct);
            Assert.Equal(401, Assert.Single(host.ConnectedPids));

            Assert.NotNull(host.PostStartProbe);
            var delayed = host.PostStartProbe(ct, () => true);
            if (dnstt) await server.ServeDelayAsync(DeepVerifyConstants.ProbeUrl, timeoutMs: 8000, fail: true);
            await server.ServeDelayAsync(automatic ? DeepVerifyConstants.ProbeUrl : googleProbe, timeoutMs: dnstt ? 6000 : 5000);
            var result = await delayed;
            Assert.False(result.IsDead);
            Assert.Equal(23, result.LastDelayMs);
        }
        finally { StartupPipeline.WarmupHttp = previousWarmup; }
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("manual-pin")]
    [InlineData("legacy-auto")]
    [InlineData("projected")]
    public async Task SubscriptionWarmup_UsesAcceptedControllerHttpsProbe(string selection)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        lifetime.CancelAfter(TimeSpan.FromSeconds(15));
        var ct = lifetime.Token;
        using var server = new LoopbackDelayController("127.0.0.1", false, ct);
        var settings = BuildSubscriptionSettings(selection);
        if (selection == "projected")
        {
            Assert.Equal(1, await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: false, ct: ct));
            settings = VpnEngine.CopySessionSettings(settings);
            Assert.Equal("generated", settings.App.ConfigMode);
            VlessServersResolver.Resolve(settings);
        }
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

            await server.ServeDelayAsync(DeepVerifyConstants.ProbeUrl, fail: true);
            Assert.Empty(host.ConnectedPids);
            Assert.DoesNotContain(host.Statuses,
                status => status.StartsWith("Connected (", StringComparison.Ordinal));

            await server.ServeDelayAsync(DeepVerifyConstants.NoContentProbeUrl);
            await warmup.WaitAsync(ct);

            Assert.Equal(401, Assert.Single(host.ConnectedPids));
            if (selection == "projected") Assert.Null(tunnel.ExactProxyHttpsWarmupSucceeded);
            else Assert.True(tunnel.ExactProxyHttpsWarmupSucceeded);
            Assert.Empty(direct.SentRequests);
        }
        finally { StartupPipeline.WarmupHttp = previousWarmup; }
    }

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
    public async Task PreStartFailover_LogsFieldAndOutcomeWithoutReasonOrReplacementName()
    {
        const string config = """{"outbounds":[]}""";
        var sink = new CapturingSink();
        using var logger = sink.CreateLogger();
        var settings = BuildBaseSettings();
        settings.Vless.Servers = [new VlessServerEntry
        {
            Name = "fixture-replacement", Server = "fixture-replacement.invalid", Port = 443, Uuid = "fixture",
        }];
        var sanity = new ConfigSanityCheck(logger);
        var host = new TestStartupHost
        {
            Logger = logger,
            Failover = new AutoFailoverEngine(settings, sanity, logger: logger, store: _store),
        };

        var pipeline = new StartupPipeline(host, _store);
        var switched = await pipeline.PreStartChecksPhaseAsync(settings, config, TestContext.Current.CancellationToken);

        Assert.True(switched);
        Assert.True(host.AutoFailoverInvoked);
        Assert.Equal("fixture-replacement", settings.Vless.ActiveServer);
        Assert.Contains(sink.Events, e => e.Properties.ContainsKey("Field") && e.RenderMessage().Contains("outbounds"));
        Assert.Contains(sink.Events, e => e.RenderMessage().Contains("switched servers"));
        sink.AssertExcludes("fixture-replacement", sanity.CheckBeforeStart(config).Reason!);
    }

    [Fact]
    public async Task PreStartCheck_DeferredReplacementSelectionKeepsTheCallerSelectedExit()
    {
        const string config = """{"outbounds":[]}""";
        const string diagnostic = "VPN startup rejected: check the selected server or choose another (pre_start_check_failed).";
        var selected = MakeServer("caller-selected", "selected.invalid");
        var alternative = MakeServer("caller-alternative", "alternative.invalid");
        var settings = BuildBaseSettings("subscribe");
        settings.App.Subscriptions = [new SubscriptionEntry
        {
            Enabled = true,
            Url = "https://feed.invalid/replacement-ownership",
            Servers = [selected, alternative],
        }];
        settings.App.ActiveSubscriptionId = settings.App.Subscriptions[0].Id;
        settings.App.ActiveSubscriptionServer = selected.Name;
        settings.Vless.ActiveServer = selected.Name;
        var host = new TestStartupHost
        {
            Failover = new AutoFailoverEngine(settings, new ConfigSanityCheck())
            {
                ReplacementSelectionDeferred = () => true,
            },
        };
        var pipeline = new StartupPipeline(host, _store);

        var failure = await Assert.ThrowsAsync<SelectedOutboundRejectedException>(() =>
            pipeline.PreStartChecksPhaseAsync(settings, config, TestContext.Current.CancellationToken));

        Assert.Equal(diagnostic, failure.Message);
        Assert.False(host.AutoFailoverInvoked);
        Assert.Equal(selected.Name, settings.Vless.ActiveServer);
        Assert.Equal(selected.Name, settings.App.ActiveSubscriptionServer);
        Assert.Equal(0, _store.SaveCount);
    }

    [Fact]
    public async Task RejectedManualServer_DetailsReachOnlyTheFailoverUi()
    {
        const string manualName = "fixture-manual-selection";
        const string config = """{"outbounds":[{"tag":"proxy","type":"vless","server":"fixture-manual.invalid","server_port":443}]}""";
        const string diagnostic = "VPN startup rejected: check the selected server or choose another (pre_start_check_failed).";
        var sink = new CapturingSink();
        using var logger = sink.CreateLogger();
        var settings = BuildBaseSettings();
        settings.Vless.ActiveServer = manualName;
        settings.Vless.Servers = [new VlessServerEntry { Name = manualName, Server = "fixture-manual.invalid" }];
        settings.App.Subscriptions = [new SubscriptionEntry
        {
            Enabled = true,
            Servers = [new VlessServerEntry { Name = "fixture-backup", Server = "fixture-backup.invalid" }],
        }];
        var sanity = new ConfigSanityCheck(logger);
        var reason = sanity.CheckBeforeStart(config).Reason!;
        var host = new TestStartupHost
        {
            Logger = logger,
            Failover = new AutoFailoverEngine(settings, sanity, logger: logger, store: _store),
        };
        var pipeline = new StartupPipeline(host, _store);
        var retrySink = new CapturingSink();
        using var retryLogger = retrySink.CreateLogger();

        var started = await ResilientStarter.StartWithBackoffAsync("VPN",
            ct => pipeline.PreStartChecksPhaseAsync(settings, config, ct), backoffSeconds: [],
            logger: retryLogger, ct: TestContext.Current.CancellationToken);

        Assert.False(started);
        Assert.Equal(manualName, settings.Vless.ActiveServer);
        Assert.Contains(manualName, host.FailoverMessage!);
        Assert.Contains(reason, host.FailoverMessage!);
        Assert.Equal(diagnostic, Assert.Single(host.Warnings));
        var failure = Assert.IsType<InvalidOperationException>(Assert.Single(retrySink.Events, e => e.Exception != null).Exception);
        Assert.Equal(diagnostic, failure.Message);
        Assert.Null(failure.InnerException);
        retrySink.AssertNoPrivateValues(manualName, reason, "fixture-manual.invalid");
        sink.AssertExcludes(manualName, reason, "fixture-manual.invalid");
    }

    [Fact]
    public async Task ResolveProfile_NoActiveProfileInSplitMode_ThrowsInvariantViolation()
    {
        var settings = BuildBaseSettings();
        settings.Vless.Servers = new List<VlessServerEntry> { MakeServer("m", "1.2.3.4") };
        settings.Vless.ActiveServer = "m";
        settings.ActiveProfile = null!;
        settings.App.RoutingMode = "split";

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await pipeline.ExecuteAsync(
                new StartupContext(settings, StartupMode.HotReload),
                TestContext.Current.CancellationToken));

        Assert.Contains("No active profile", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ResolveProfile_NoProfileButExplicitApps_DoesNotRequireProfile()
    {
        var settings = BuildBaseSettings();
        settings.Vless.Servers = new List<VlessServerEntry> { MakeServer("m", "1.2.3.4") };
        settings.Vless.ActiveServer = "m";
        settings.ActiveProfile = "";
        settings.App.RoutingMode = "split";
        settings.App.RoutingAppsMode = "include";
        settings.App.RoutingAppsInclude = new List<string> { "curl" };
        settings.App.RoutingAppsIncludeInitialized = true;

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var ex = await Record.ExceptionAsync(async () =>
            await pipeline.ExecuteAsync(
                new StartupContext(settings, StartupMode.HotReload),
                TestContext.Current.CancellationToken));

        Assert.False(ex is InvalidOperationException ioe
            && ioe.Message.Contains("No active profile", StringComparison.OrdinalIgnoreCase),
            ex?.Message);
    }

    [Fact]
    public async Task ResolveServers_EmptyConfig_ThrowsWithActionableMessage()
    {
        var settings = BuildBaseSettings(configMode: "subscribe");
        settings.App.RoutingMode = "split";
        settings.ActiveProfile = "TestProfile";

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await pipeline.ExecuteAsync(
                new StartupContext(settings, StartupMode.HotReload),
                TestContext.Current.CancellationToken));

        Assert.NotNull(ex.Message);
        Assert.NotEmpty(ex.Message);
    }

    [Fact]
    public async Task GenerateConfig_PlaceholderActiveServer_FallsBackToSubscription()
    {
        const string placeholderServer = "195.135.255.216";
        const string placeholderPubkey = "DnT9hIvt5QEx07unHUeXbWxN4Qo1gnecN4p0s62nckU";
        const string placeholderShortId = "78ca7952";

        var settings = BuildBaseSettings();
        settings.App.RoutingMode = "split";
        settings.ActiveProfile = "TestProfile";
        settings.App.Subscriptions = new List<SubscriptionEntry>
        {
            new()
            {
                Name = "main",
                Url = "https://example.com",
                Enabled = true,
                Servers = new List<VlessServerEntry>
                {
                    MakeServer("de-01", "104.194.156.93", 443)
                }
            }
        };
        settings.Vless.Servers = new List<VlessServerEntry>
        {
            new()
            {
                Name = "khunrath_ln",
                Server = placeholderServer,
                Port = 443,
                Uuid = "352714f4-7ecc-4c22-805f-ed5c5239f5bb",
                Flow = "xtls-rprx-vision",
                Security = "reality",
                Reality = new VlessRealityConfig
                {
                    Enabled = true,
                    ServerName = "yahoo.com",
                    Fingerprint = "firefox",
                    PublicKey = placeholderPubkey,
                    ShortId = placeholderShortId
                }
            }
        };
        settings.Vless.ActiveServer = "khunrath_ln";

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var result = await pipeline.ExecuteAsync(
            new StartupContext(settings, StartupMode.HotReload),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.NotNull(result.ConfigJson);

        Assert.DoesNotContain(placeholderServer, result.ConfigJson);
        Assert.Contains("104.194.156.93", result.ConfigJson);

        Assert.Equal("de-01", settings.Vless.ActiveServer);
    }

    [Fact]
    public async Task HotReload_ReturnsConfigJsonAndProfile()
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
        Assert.False(result.EarlyReturn);
        Assert.NotNull(result.ConfigJson);
        Assert.NotEmpty(result.ConfigJson!);
        Assert.NotNull(result.Profile);
        Assert.False(string.IsNullOrEmpty(result.Profile!.Name));

        Assert.Null(host.SetSingBox);

        Assert.Null(host.SetFirewall);
        Assert.Null(host.SetEtw);
        Assert.Null(host.SetHealth);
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
    public async Task SetupFirewall_NoBlockOnFail_SkipsRuleCreation()
    {
        var settings = BuildBaseSettings();
        settings.Vless.Servers = new List<VlessServerEntry>
        {
            MakeServer("main", "104.194.156.93", 443)
        };
        settings.Vless.ActiveServer = "main";
        settings.ActiveProfile = "TestProfile";
        settings.App.RoutingMode = "split";

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var result = await pipeline.ExecuteAsync(
            new StartupContext(settings, StartupMode.HotReload),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Null(host.SetFirewall);
    }

    [Fact]
    public async Task SetupFirewall_BlockOnFail_SplitRouting_PassesIsFullTunnelFalse()
    {
        var (thrown, host) = await RunFirewallWalkAsync("split", "Discord_Privacy");

        Assert.IsType<FirewallCapturedSentinelException>(thrown);
        Assert.Equal(1, host.CapturedFirewall.CreateBlockRulesCount);
        Assert.False(host.CapturedFirewall.LastIsFullTunnel);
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

    [Fact]
    public async Task PreStartChecks_SkippedInHotReloadMode()
    {
        var settings = BuildBaseSettings();
        settings.App.RoutingMode = "split";
        settings.ActiveProfile = "TestProfile";
        settings.Vless.Servers = new List<VlessServerEntry>
        {
            MakeServer("main", "104.194.156.93", 443)
        };
        settings.Vless.ActiveServer = "main";

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var result = await pipeline.ExecuteAsync(
            new StartupContext(settings, StartupMode.HotReload),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.False(result.EarlyReturn);
        Assert.False(host.AutoFailoverInvoked);
        Assert.False(host.SanityCheckEnsured);
    }

    [Fact]
    public async Task ResolveProfile_CustomApps_Injected()
    {
        var settings = BuildBaseSettings();
        settings.App.RoutingMode = "split";
        settings.ActiveProfile = "TestProfile";
        settings.CustomApps = new List<string> { "myapp.exe" };
        settings.Vless.Servers = new List<VlessServerEntry>
        {
            MakeServer("main", "104.194.156.93", 443)
        };
        settings.Vless.ActiveServer = "main";

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var result = await pipeline.ExecuteAsync(
            new StartupContext(settings, StartupMode.HotReload),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.NotNull(result.Profile);
        Assert.NotNull(result.Profile!.Processes);
    }

    [Fact]
    public async Task ScanProcesses_VanishedWgAdapter_DropsStaleAutoExclude_AndNeverMutatesPersistedList()
    {
        var settings = BuildBaseSettings();
        settings.App.RoutingMode = "split";
        settings.ActiveProfile = "TestProfile";
        settings.Vless.Servers = new List<VlessServerEntry>
        {
            MakeServer("main", "104.194.156.93", 443)
        };
        settings.Vless.ActiveServer = "main";

        settings.Tun.RouteExcludeAddress = new List<string> { "192.168.77.0/24" };
        settings.Tun.AutoDetectedExcludeAddress = new List<string> { "203.0.113.0/24" };
        var persistedSnapshot = new List<string>(settings.Tun.RouteExcludeAddress);

        var host = new TestStartupHost();
        var pipeline = new StartupPipeline(host, _store);

        var result = await pipeline.ExecuteAsync(
            new StartupContext(settings, StartupMode.HotReload),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.NotNull(result.ConfigJson);

        Assert.DoesNotContain("203.0.113.0/24", settings.Tun.AutoDetectedExcludeAddress);

        Assert.Equal(persistedSnapshot, settings.Tun.RouteExcludeAddress);

        Assert.Contains("192.168.77.0/24", result.ConfigJson!);
        Assert.DoesNotContain("203.0.113.0/24", result.ConfigJson!);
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
