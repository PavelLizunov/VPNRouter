using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class DualStackRoutesTests
{
    private readonly string _id = Guid.NewGuid().ToString();
    private readonly string _key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private const string Address = "2001:db8::11";
    private const string Name = "North VLESS ~test";
    private const string AltName = "North IPv6 VLESS ~test";

    private string Link(string server, string name, string extra = "") =>
        $"vless://{_id}@{server}:443?security=reality&type=tcp&pbk={_key}&sid=1234&sni=edge.example{extra}#{Uri.EscapeDataString(name)}";

    private string Primary => Link("192.0.2.1", Name);
    private string Alternate => Link($"[{Address}]", AltName);

    private static AppSettings Subscribe(List<VlessServerEntry> rows)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.RoutingMode = "full";
        settings.App.BypassRussianTraffic = false;
        settings.App.Subscriptions = [new() { Id = "first", Servers = rows }];
        settings.App.ActiveSubscriptionServer = rows[0].Name;
        return settings;
    }

    private static SingBoxConfig Generate(AppSettings settings)
    {
        VlessServersResolver.Resolve(settings);
        var config = ConfigGenerator.Generate(new Profile { DnsMode = "vpn_only" }, [], settings);
        Assert.Empty(LeakProtection.ValidateConfig(config, settings).Errors);
        Assert.Equal("proxy", config.Route.Final);
        Assert.Contains(config.Dns.Servers, row => row.Detour == "proxy");
        return config;
    }

    [Fact]
    public void OriginalIdentitySurvivesPairAndYamlCopy()
    {
        var single = VlessUriParser.Parse(Primary);
        var settings = Subscribe(SubscriptionFetcher.ParseBody(Primary + "\n" + Alternate));
        var row = Assert.Single(settings.App.Subscriptions[0].Servers);
        Assert.Equal(SubscriptionEntry.RowKey(single), SubscriptionEntry.RowKey(row));
        Assert.NotEqual(SubscriptionEntry.RouteKey(single, [single]), SubscriptionEntry.RouteKey(row, [row]));
        var config = Generate(SettingsLoader.Copy(settings));
        var pair = Assert.Single(DualStackMonitor.Plan.Read(ConfigGenerator.Serialize(config))!.Pairs);
        Assert.Equal("proxy", pair.Group);
        Assert.Equal("192.0.2.1", config.Outbounds.Single(o => o.Tag == pair.Original).Server);
        Assert.Equal(Address, config.Outbounds.Single(o => o.Tag == pair.Ipv6).Server);
        Assert.Equal(new[] { pair.Original, pair.Ipv6 }, config.Outbounds.Single(o => o.Tag == "proxy").Outbounds);
    }

    [Fact]
    public void MismatchedOrUnrelatedRowsStaySeparate()
    {
        foreach (string other in new[]
        {
            Alternate.Replace(_id, Guid.NewGuid().ToString()), Alternate.Replace(":443?", ":444?"),
            Alternate.Replace("1234&sni", "1122&sni"), Alternate.Replace("edge.example", "other.example"),
            Alternate.Replace(_key, new string('A', 43)), Alternate.Replace("~test", "~different"),
            Alternate.Replace("type=tcp", "type=grpc"), Alternate.Replace("#", "&flow=xtls-rprx-vision#"),
            Alternate.Replace("#", "&detour=entry#"), Alternate.Replace("#", "&outbound=something#"),
            Alternate.Replace($"[{Address}]", "192.0.2.2"), Alternate.Replace($"[{Address}]", "other.example")
        })
        {
            var rows = new List<VlessServerEntry> { VlessUriParser.Parse(Primary), VlessUriParser.Parse(other) };
            DualStackRoutes.Fold(rows);
            Assert.Equal(2, rows.Count);
        }
        var settings = Subscribe([VlessUriParser.Parse(Primary)]);
        settings.App.Subscriptions.Add(new() { Servers = [VlessUriParser.Parse(Alternate)] });
        Assert.Equal(2, VlessServersResolver.Resolve(settings).Count);
        Assert.All(settings.Vless.Servers, row => Assert.Null(row.DirectIpv6));
        Assert.Null(DualStackMonitor.Plan.Read(ConfigGenerator.Serialize(Generate(settings))));
    }

    [Theory]
    [InlineData("gRPC")]
    [InlineData("VLESS gRPC")]
    public void GrpcTlsRequiresMatchingTransportAndTls(string label)
    {
        string Grpc(string host, string suffix) =>
            $"vless://{_id}@{host}:8443?security=tls&type=grpc&serviceName=mobile&alpn=h2&sni=gw.example#" +
            Uri.EscapeDataString($"Mobile{suffix} {label} ~test");
        string primary = Grpc("gateway.example", "");
        string alternate = Grpc($"[{Address}]", " IPv6");
        foreach (var mismatch in new[] { alternate.Replace("mobile", "voice"),
                     alternate.Replace("gw.example", "bad.example"), alternate.Replace("h2", "http%2F1.1") })
            Assert.Equal(2, SubscriptionFetcher.ParseBody(primary + "\n" + mismatch).Count);
        var rows = SubscriptionFetcher.ParseBody(primary + "\n" + alternate);
        Assert.Equal(Address, Assert.Single(rows).DirectIpv6);
        var leaves = Generate(Subscribe(rows)).Outbounds.Where(row => row.Type == "vless").ToList();
        Assert.Equal(2, leaves.Count);
        Assert.All(leaves, leaf =>
        {
            Assert.Equal("mobile", leaf.Transport?.ServiceName);
            Assert.Equal("h2", Assert.Single(leaf.Tls!.Alpn!));
            Assert.Equal("gw.example", leaf.Tls.ServerName);
            Assert.Null(leaf.Detour);
        });
    }

    [Fact]
    public void GrpcNativeJsonAndLegacyAutomaticPoolKeepOneMemberPerServer()
    {
        object Row(string tag, string host) => new
        {
            tag, type = "vless", server = host, server_port = 8443, uuid = _id,
            tls = new { enabled = true, server_name = "gateway.example", alpn = new[] { "h2" } },
            transport = new { type = "grpc", service_name = "mobile" }
        };
        var rows = SubscriptionFetcher.ParseBody(JsonSerializer.Serialize(new { outbounds = new[]
        {
            Row("Mobile VLESS gRPC ~test", "mobile.example"),
            Row("Mobile IPv6 VLESS gRPC ~test", Address),
            Row("other", "other.example")
        } }));
        Assert.Equal(2, rows.Count);
        var settings = Subscribe(rows);
        settings.Vless.AutoSelectBestServer = true;
        var config = Generate(settings);
        var group = Assert.Single(config.Outbounds, o => o.Type == "urltest");
        Assert.Equal(2, group.Outbounds!.Count);
        var member = Assert.Single(config.Outbounds, o => o.Type == "selector");
        Assert.Contains(member.Tag, group.Outbounds);
        Assert.Equal("mobile", config.Outbounds.Single(o => o.Server == Address).Transport?.ServiceName);
    }

    [Fact]
    public void NativeJsonPreservesChainedRouteAndSharedEntry()
    {
        object Row(string tag, string host, string? via = null) => new
        {
            tag, type = "vless", server = host, server_port = 443, uuid = _id, detour = via,
            tls = new { enabled = true, server_name = "edge.example",
                utls = new { enabled = true, fingerprint = "chrome" },
                reality = new { enabled = true, public_key = _key, short_id = "1234" } }
        };
        const string entry = "Entry VLESS ~test";
        var rows = SubscriptionFetcher.ParseBody(JsonSerializer.Serialize(new { outbounds = new[]
        {
            Row(Name, "192.0.2.1", entry), Row(AltName, Address),
            Row(entry, "192.0.2.2"), Row("Entry IPv6 VLESS ~test", "2001:db8::12")
        } }));
        Assert.Equal(2, rows.Count);
        Assert.NotEmpty(rows[0].DetourVia);
        Assert.Equal(rows[1].OutboundId, rows[0].DetourVia);
        Assert.True(SubscriptionServerPreference.CanAutoSelect(rows[0]));
        var settings = Subscribe(rows);
        settings.App.SubscriptionPreference = new() { Automatic = true };
        var config = Generate(settings);
        var pair = Assert.Single(DualStackMonitor.Plan.Read(ConfigGenerator.Serialize(config))!.Pairs);
        Assert.Equal("chain-entry", config.Outbounds.Single(o => o.Tag == pair.Original).Detour);
        Assert.Equal("192.0.2.2", config.Outbounds.Single(o => o.Tag == "chain-entry").Server);
        Assert.Null(config.Outbounds.Single(o => o.Tag == pair.Ipv6).Detour);
        Assert.DoesNotContain(config.Outbounds, o => o.Server == "2001:db8::12");
        var firstHops = Core.Platform.FirewallEndpointExtractor.Extract(ConfigGenerator.Serialize(config));
        Assert.Contains(firstHops, endpoint => endpoint.Address.ToString() == Address);
        Assert.Contains(firstHops, endpoint => endpoint.Address.ToString() == "192.0.2.2");
        Assert.DoesNotContain(firstHops, endpoint => endpoint.Address.ToString() == "192.0.2.1");
        using var verify = JsonDocument.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(rows[0], new VerificationProxy(18080)));
        Assert.Equal("chain-entry", verify.RootElement.GetProperty("outbounds")[0].GetProperty("detour").GetString());
    }

    [Fact]
    public void AppConfigNeverBorrowsAnEntryFromAnotherFeed()
    {
        var rows = SubscriptionFetcher.ParseBody(Link("192.0.2.1", Name, "&detour=hop&outbound=exit") + "\n" + Alternate);
        var settings = Subscribe(rows);
        settings.App.Subscriptions.Add(new() { Servers = [VlessUriParser.Parse(Link("192.0.2.2", "other", "&outbound=hop"))] });
        VlessServersResolver.Resolve(settings);
        Assert.Throws<InvalidOperationException>(() => ConfigGenerator.Generate(new Profile(), [], settings));
        rows.Add(VlessUriParser.Parse(Link("192.0.2.3", "entry", "&outbound=hop")));
        Assert.Equal("192.0.2.3", Generate(settings).Outbounds.Single(o => o.Tag == "chain-entry").Server);
    }

    [Fact]
    public async Task CachedIpv6PinsMigrateWithinTheirRegistrationOnly()
    {
        var old = VlessUriParser.Parse(Alternate);
        var oldKey = SubscriptionEntry.RowKey(old);
        var settings = Subscribe([VlessUriParser.Parse(Primary), old]);
        settings.App.SubscriptionPreference = new() { FeedId = "first", RowKey = oldKey };
        settings.App.ActiveSubscriptionId = "first";
        settings.App.ActiveSubscriptionRow = oldKey;
        settings.App.ActiveSubscriptionServer = old.Name;
        settings.App.Subscriptions.Add(new() { Servers = [VlessUriParser.Parse(Link("192.0.2.4", Name))] });
        settings.EnsureSane();
        var primary = Assert.Single(VlessServersResolver.GetActiveServers(settings));
        Assert.Equal(Name, primary.Name);
        Assert.Equal(SubscriptionEntry.RowKey(primary), settings.App.ActiveSubscriptionRow);
        var prefs = new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.SelectedFeedId] = "first",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = "",
            [AndroidSubscriptionRefresh.SelectedFeedRow] = oldKey
        };
        Assert.Same(primary, AndroidSubscriptionRefresh.FindFeedRow(settings.App.Subscriptions,
            key => prefs.GetValueOrDefault(key))?.Row);
        var failover = new AutoFailoverEngine(settings, new ConfigSanityCheck(), store: new InMemorySettingsStore());
        Assert.False((await failover.HandleDeadConfigAsync("unreachable", TestContext.Current.CancellationToken)).Switched);
    }

    [Fact]
    public void RefreshRebindsOriginalRouteWithNewOpaqueIdsAndAddress()
    {
        List<VlessServerEntry> Feed(string id, string address) => SubscriptionFetcher.ParseBody(
            Link("192.0.2.1", Name, "&detour=" + id) + "\n" + Alternate.Replace(Address, address) +
            "\n" + Link("192.0.2.2", "hop", "&outbound=" + id));
        var settings = Subscribe(Feed("before", Address));
        var feed = settings.App.Subscriptions[0];
        settings.App.SubscriptionPreference = new() { FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(feed.Servers[0]) };
        var old = SubscriptionChainSelection.Capture(settings.App)!;
        feed.Servers = Feed("after", "2001:db8::13");
        var next = old.Match(feed, feed.Servers);
        Assert.Same(feed.Servers[0], next);
        old.RebindPin(settings.App, [feed], next!);
        Assert.Equal("2001:db8::13", VlessServersResolver.GetActiveServers(settings)[0].DirectIpv6);
    }

    [Fact]
    public async Task PinnedCoreAcceptsDirectAndChainedSelectorsAndVerificationConfig()
    {
        var runtime = Environment.GetEnvironmentVariable("VPNROUTER_TEST_VERIFIER_RUNTIME");
        Assert.SkipWhen(string.IsNullOrEmpty(runtime), "Requires pinned sing-box");
        var rows = SubscriptionFetcher.ParseBody(Link("192.0.2.1", Name, "&detour=hop") + "\n" +
            Alternate + "\n" + Link("192.0.2.2", "entry", "&outbound=hop"));
        var config = Generate(Subscribe(rows));
        var direct = Subscribe(SubscriptionFetcher.ParseBody(Primary + "\n" + Alternate));
        foreach (var json in new[] { ConfigGenerator.Serialize(config), ConfigGenerator.Serialize(Generate(direct)),
            VlessDeepVerifier.BuildSingleOutboundConfig(rows[0], new VerificationProxy(18081)) })
        {
            var result = await new ProcessRunner().RunAsync(new ProcessRequest(runtime!, ["check", "-c", "stdin"],
                StdinInput: json, Timeout: TimeSpan.FromSeconds(15)), TestContext.Current.CancellationToken);
            Assert.False(result.TimedOut);
            Assert.Equal(0, result.ExitCode);
        }
    }

    [Fact]
    public async Task RecoveryDoesNotStayOnADeadOriginalRoute()
    {
        var pair = new DualStackMonitor.Pair("proxy", "primary", "alternate");
        var api = new FakeSingBoxApi();
        var ct = TestContext.Current.CancellationToken;
        api.ProxyDelayForUrl = _ => api.Calls.Last().Detail == "primary" ? 50 : null;
        Assert.Equal("primary", await pair.CheckAsync(api, true, ct));
        Assert.Equal("primary", api.SelectedByGroup["proxy"]);
        api.ProxyDelayForUrl = _ => api.Calls.Last().Detail == "alternate" ? 50 : null;
        Assert.Equal("alternate", await pair.CheckAsync(api, false, ct));
        Assert.Equal("alternate", api.SelectedByGroup["proxy"]);
    }

    [Fact]
    public void PrimaryObservationExpiresOnNetworkChangeOrMissingProof()
    {
        var path = new DualStackMonitor.PrimaryPath();
        var pair = new DualStackMonitor.Pair("proxy", "original", "ipv6");
        var before = path.Network;
        Assert.Null(path.VerifiedPrimaryIpv6);
        path.Observe("proxy", pair, "ipv6", before);
        Assert.True(path.VerifiedPrimaryIpv6);
        path.NetworkChanged();
        Assert.Null(path.VerifiedPrimaryIpv6);
        path.Observe("proxy", pair, "original", before);
        Assert.Null(path.VerifiedPrimaryIpv6);
        path.Observe("proxy", pair, "original", path.Network);
        Assert.False(path.VerifiedPrimaryIpv6);
        path.Observe("proxy-udp", new("proxy-udp", "udp4", "udp6"), "udp6", path.Network);
        Assert.False(path.VerifiedPrimaryIpv6);
        path.Observe("proxy", pair, null, path.Network);
        Assert.Null(path.VerifiedPrimaryIpv6);
        path.Observe("proxy", new("nested", "v4", "v6"), "v6", path.Network);
        Assert.Null(path.VerifiedPrimaryIpv6);
        path.Observe("proxy", pair, "unrelated", path.Network);
        Assert.Null(path.VerifiedPrimaryIpv6);
        path.Observe("proxy", pair, "ipv6", path.Network);
        path.Clear();
        Assert.Null(path.VerifiedPrimaryIpv6);
    }

    [Fact]
    public async Task ProbeSuccessWithoutAnAcceptedSwitchHasNoReportablePath()
    {
        var pair = new DualStackMonitor.Pair("proxy", "primary", "alternate");
        var api = new FakeSingBoxApi();
        api.ProxyDelayForUrl = _ => { api.TunnelHealthy = false; return 50; };
        Assert.Null(await pair.CheckAsync(api, false, TestContext.Current.CancellationToken));
        Assert.Empty(api.SelectedByGroup);
        Assert.Single(api.Calls, c => c.Method == "GetProxyDelay");
    }

    [Fact]
    public async Task OnlyPositiveVpnProbesSwitchAndRecoveryRequiresTwoSuccesses()
    {
        var pair = new DualStackMonitor.Pair("proxy", "primary", "alternate");
        var api = new FakeSingBoxApi();
        var ct = TestContext.Current.CancellationToken;
        Assert.Null(await pair.CheckAsync(api, false, ct, () => false));
        Assert.Empty(api.SelectedByGroup);
        await pair.CheckAsync(api, false, ct);
        Assert.Equal("alternate", api.SelectedByGroup["proxy"]);
        api.ProxyDelayForUrl = url =>
        {
            Assert.StartsWith("https://", url);
            return api.Calls.Last().Detail == "primary" ? 50 : null;
        };
        await pair.CheckAsync(api, true, ct);
        Assert.Equal("primary", api.SelectedByGroup["proxy"]);
        api.ProxyDelayForUrl = null;
        await pair.CheckAsync(api, false, ct);
        Assert.Equal("primary", api.SelectedByGroup["proxy"]);
        await pair.CheckAsync(api, false, ct);
        Assert.Equal("alternate", api.SelectedByGroup["proxy"]);
        api.ProxyDelayMs = null;
        Assert.Null(await pair.CheckAsync(api, true, ct));
        Assert.False(pair.BothDown);
        Assert.Null(await pair.CheckAsync(api, true, ct));
        Assert.True(pair.BothDown);
        Assert.Equal(3, api.Calls.Count(c => c.Method == "SelectProxy"));
        using var cancelled = new CancellationTokenSource();
        api.ProxyDelayForUrl = _ => { cancelled.Cancel(); return 10; };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pair.CheckAsync(api, false, cancelled.Token));
        Assert.Equal(3, api.Calls.Count(c => c.Method == "SelectProxy"));
    }
}
