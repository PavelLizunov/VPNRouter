using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class ConnectionReportTargetTests
{
    private const string FeedUrl = "https://ninitux.com/sub/test-only";
    private const string Node8888 = "838c4c2573848f58e74332341a7ca6bc5cd86a8aec7d644137d53b4d597f10f5";
    private const string Node1111 = "f1412386aa8db2579aff2636cb9511cacc5fd9880ecab60c048508fbe26ee4d9";

    [Fact]
    public void Hashes_canonical_public_ipv4_with_known_vectors()
    {
        var first = Target(FeedUrl, Vless("8.8.8.8"));
        Assert.Equal(Node8888, first.Node);
        Assert.Equal("vless", first.Protocol);
        Assert.Equal("direct", first.Route);

        var second = Target(FeedUrl, Vless("1.1.1.1"));
        Assert.Equal(Node1111, second.Node);
        Assert.Equal(64, second.Node.Length);
        Assert.All(second.Node, c => Assert.True(c is >= '0' and <= '9' or >= 'a' and <= 'f'));
    }

    [Theory]
    [InlineData("https://ninitux.com/sub/test-only")]
    [InlineData("https://ninitux.com/sub/test_only?format=sing-box")]
    [InlineData("https://ninitux.com/api/v1/sub/test-only")]
    [InlineData("https://ninitux.com/api/v1/app/config/0123456789abcdef0123456789abcdef")]
    public void Accepts_official_feed_url_patterns(string url)
    {
        var target = Target(url, Vless());
        Assert.Equal(Node8888, target.Node);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("http://ninitux.com/sub/test-only")]
    [InlineData("https://ninitux.com.example/sub/test-only")]
    [InlineData("https://evil.example/https://ninitux.com/sub/test-only")]
    [InlineData("https://ninitux.com@evil.example/sub/test-only")]
    [InlineData("https://ninitux.com:8443/sub/test-only")]
    [InlineData("https://user@ninitux.com/sub/test-only")]
    [InlineData("https://user:pass@ninitux.com/sub/test-only")]
    [InlineData("https://ninitux.com/sub/test-only#fragment")]
    [InlineData("https://ninitux.com/sub/test-only/extra")]
    [InlineData("https://ninitux.com/sub/")]
    [InlineData("https://ninitux.com/sub/bad.token")]
    [InlineData("https://ninitux.com/SUB/test-only")]
    [InlineData("https://ninitux.com/api/v1/app/config/012345")]
    [InlineData("https://ninitux.com/api/v1/app/config/0123456789ABCDEF0123456789abcdef")]
    [InlineData("https://ninitux.com/api/v1/assistant/vpnrouter/plan")]
    public void Rejects_lookalike_or_invalid_feed_urls(string? url)
    {
        Assert.Null(ConnectionReportTarget.TryCreate(url, Vless(), false));
    }

    [Theory]
    [InlineData("0x08080808")]
    [InlineData("134744072")]
    [InlineData("0.0.0.0")]
    [InlineData("0.1.2.3")]
    [InlineData("10.0.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.1.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.0.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("192.88.99.1")]
    [InlineData("192.168.1.1")]
    [InlineData("198.18.0.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("example.com")]
    [InlineData("your.server.com")]
    [InlineData("")]
    [InlineData(" 8.8.8.8")]
    [InlineData("8.8.8.8 ")]
    public void Rejects_non_public_or_non_ipv4_servers(string server)
    {
        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, Vless(server), false));
    }

    [Fact]
    public void Rejects_null_row()
    {
        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, null, false));
    }

    [Fact]
    public void Rejects_retired_placeholder_free_and_invalid_rows()
    {
        var retired = Vless();
        retired.Protocol = "dns-tunnel";
        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, retired, false));

        var placeholder = Vless();
        placeholder.Reality.PublicKey = "DnT9hIvt5QEx07unHUeXbWxN4Qo1gnecN4p0s62nckU";
        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, placeholder, false));

        var free = Vless();
        free.UseAsSingleOutbound = true;
        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, free, false));

        var turnRelay = Vless(protocol: "turnrelay");
        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, turnRelay, false));

        var badPort = Vless();
        badPort.Port = 0;
        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, badPort, false));

        var hugePort = Vless();
        hugePort.Port = 65536;
        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, hugePort, false));
    }

    [Theory]
    [InlineData("vless", "tcp", "reality", "vless")]
    [InlineData("vless", "tcp", "tls", "vless")]
    [InlineData("vless", "tcp", "none", "vless")]
    [InlineData("vless", "", "tls", "vless")]
    [InlineData("vless", "grpc", "tls", "grpc")]
    [InlineData("vless", "grpc", "none", "grpc")]
    [InlineData("vless", "ws", "tls", "ws")]
    [InlineData("vless", "xhttp", "tls", "xhttp")]
    [InlineData("vless", "httpupgrade", "tls", "other")]
    [InlineData("hysteria2", "tcp", "tls", "hysteria2")]
    [InlineData("hy2", "tcp", "tls", "hysteria2")]
    [InlineData("tuic", "tcp", "tls", "tuic")]
    [InlineData("wireguard", "tcp", "none", "wireguard")]
    [InlineData("amneziawg", "tcp", "none", "other")]
    [InlineData("awg", "tcp", "none", "other")]
    [InlineData("vmess", "tcp", "tls", "other")]
    [InlineData("vmess", "ws", "tls", "other")]
    [InlineData("shadowsocks", "tcp", "none", "other")]
    [InlineData("ss", "tcp", "none", "other")]
    [InlineData("dnstt", "tcp", "none", "other")]
    [InlineData("trusttunnel", "tcp", "tls", "other")]
    [InlineData("mieru", "tcp", "tls", "other")]
    [InlineData("naive", "tcp", "tls", "other")]
    [InlineData("unknown", "tcp", "none", "other")]
    public void Maps_protocol_and_transport_to_fixed_tokens(
        string protocol, string transport, string security, string expected)
    {
        var target = Target(FeedUrl, Vless("8.8.8.8", protocol, transport, security));
        Assert.Equal(expected, target.Protocol);
        Assert.Equal("direct", target.Route);
    }

    [Fact]
    public void Does_not_infer_ipv6_when_caller_reports_ipv4_route()
    {
        var row = Vless();
        row.DirectIpv6 = "2001:db8::11";

        var target = Target(FeedUrl, row, viaIpv6: false);

        Assert.Equal(Node8888, target.Node);
        Assert.Equal("direct", target.Route);
    }

    [Fact]
    public void Reports_relay_for_chained_exit()
    {
        var row = Vless();
        row.DetourVia = "entry-hop";
        row.OutboundId = "exit";

        var target = Target(FeedUrl, row, viaIpv6: false);

        Assert.Equal(Node8888, target.Node);
        Assert.Equal("relay", target.Route);
    }

    [Fact]
    public void Reports_ipv6_for_accepted_paired_route_and_hashes_paired_ipv4()
    {
        var row = Vless();
        row.DirectIpv6 = "2001:db8::11";

        var target = Target(FeedUrl, row, viaIpv6: true);

        Assert.Equal(Node8888, target.Node);
        Assert.Equal("ipv6", target.Route);
    }

    [Fact]
    public void Reports_ipv6_before_relay_for_accepted_paired_chained_route()
    {
        var row = Vless();
        row.DirectIpv6 = "2001:db8::11";
        row.DetourVia = "entry-hop";

        var target = Target(FeedUrl, row, viaIpv6: true);

        Assert.Equal(Node8888, target.Node);
        Assert.Equal("ipv6", target.Route);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("8.8.8.8")]
    [InlineData("example.com")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("ff02::1")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2001:db8::1%eth0")]
    [InlineData("2001:db8::1 ")]
    [InlineData("not-an-address")]
    public void Rejects_invalid_paired_ipv6_routes(string? ipv6)
    {
        var row = Vless();
        row.DirectIpv6 = ipv6;

        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, row, viaIpv6: true));
    }

    [Fact]
    public void Rejects_paired_ipv6_route_without_known_public_ipv4()
    {
        var row = Vless("example.com");
        row.DirectIpv6 = "2001:db8::11";

        Assert.Null(ConnectionReportTarget.TryCreate(FeedUrl, row, viaIpv6: true));
    }

    [Fact]
    public void Record_exposes_only_node_protocol_and_route()
    {
        var target = Target(FeedUrl, Vless());

        var text = target.ToString();
        Assert.DoesNotContain("8.8.8.8", text);
        Assert.DoesNotContain("synthetic-uuid", text);
        Assert.DoesNotContain("test-only", text);
    }

    [Fact]
    public void FromSubscription_resolves_enabled_official_feed_row()
    {
        var (settings, _, key) = OfficialSettings();

        var actual = Assert.IsType<ConnectionReportTarget>(
            ConnectionReportTarget.FromSubscription(settings, "feed-1", key, viaIpv6: false));

        Assert.Equal(Target(FeedUrl, settings.App.Subscriptions[0].Servers[0]), actual);
    }

    [Fact]
    public void FromSubscription_accepts_subscribe_mode_with_whitespace_and_case()
    {
        var (settings, _, key) = OfficialSettings();
        settings.App.ConfigMode = " SUBSCRIBE ";

        var target = Assert.IsType<ConnectionReportTarget>(
            ConnectionReportTarget.FromSubscription(settings, "feed-1", key, viaIpv6: false));

        Assert.Equal(Node8888, target.Node);
    }

    [Fact]
    public void FromSubscription_resolves_exact_exit_row_among_multiple_rows()
    {
        var (settings, row, key) = OfficialSettings();
        settings.App.Subscriptions[0].Servers.Add(Vless("1.1.1.1"));
        ReportSubscriptionOrigin.Shared.Remember(settings.App.Subscriptions[0]);

        var target = Assert.IsType<ConnectionReportTarget>(
            ConnectionReportTarget.FromSubscription(settings, "feed-1", key, viaIpv6: false));

        Assert.Equal(Node8888, target.Node);
        Assert.Equal(SubscriptionEntry.RowKey(row), key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("generated")]
    [InlineData("manual")]
    [InlineData("custom")]
    public void FromSubscription_rejects_non_subscribe_modes(string? mode)
    {
        var (settings, _, key) = OfficialSettings();
        settings.App.ConfigMode = mode!;

        Assert.Null(ConnectionReportTarget.FromSubscription(settings, "feed-1", key, false));
    }

    [Fact]
    public void FromSubscription_rejects_disabled_or_rejected_feed()
    {
        var (disabled, _, disabledKey) = OfficialSettings(enabled: false);
        Assert.Null(ConnectionReportTarget.FromSubscription(disabled, "feed-1", disabledKey, false));

        var (rejected, _, rejectedKey) = OfficialSettings(rejected: true);
        Assert.Null(ConnectionReportTarget.FromSubscription(rejected, "feed-1", rejectedKey, false));
    }

    [Fact]
    public void FromSubscription_rejects_non_official_feed_url()
    {
        var (settings, _, key) = OfficialSettings(url: "https://example.com/sub/test-only");

        Assert.Null(ConnectionReportTarget.FromSubscription(settings, "feed-1", key, false));
    }

    [Theory]
    [InlineData(null, "KEY")]
    [InlineData("", "KEY")]
    [InlineData(" ", "KEY")]
    [InlineData("feed-1", null)]
    [InlineData("feed-1", "")]
    [InlineData("feed-1", " ")]
    public void FromSubscription_rejects_missing_identity(string? feedId, string? rowKey)
    {
        var (settings, _, key) = OfficialSettings();
        if (rowKey == "KEY") rowKey = key;

        Assert.Null(ConnectionReportTarget.FromSubscription(settings, feedId, rowKey, false));
    }

    [Fact]
    public void FromSubscription_rejects_unknown_feed_or_row()
    {
        var (settings, _, key) = OfficialSettings();

        Assert.Null(ConnectionReportTarget.FromSubscription(settings, "other-feed", key, false));
        Assert.Null(ConnectionReportTarget.FromSubscription(settings, "feed-1", new string('A', 64), false));

        settings.App.Subscriptions.Add(new SubscriptionEntry
        {
            Id = "feed-2",
            Url = FeedUrl,
            Enabled = true,
            Servers = [Vless("1.1.1.1")]
        });
        Assert.Null(ConnectionReportTarget.FromSubscription(settings, "feed-2", key, false));
    }

    [Fact]
    public void FromSubscription_rejects_ambiguous_feed_or_row()
    {
        var (duplicateFeed, _, feedKey) = OfficialSettings();
        duplicateFeed.App.Subscriptions.Add(new SubscriptionEntry
        {
            Id = "feed-1",
            Url = FeedUrl,
            Enabled = true,
            Servers = []
        });
        Assert.Null(ConnectionReportTarget.FromSubscription(duplicateFeed, "feed-1", feedKey, false));

        var (duplicateRow, row, rowKey) = OfficialSettings();
        duplicateRow.App.Subscriptions[0].Servers.Add(row.CopyRoute());
        Assert.Null(ConnectionReportTarget.FromSubscription(duplicateRow, "feed-1", rowKey, false));
    }

    [Fact]
    public void FromSubscription_handles_dual_stack_and_relay_routes()
    {
        var (dual, dualRow, dualKey) = OfficialSettings();
        dualRow.DirectIpv6 = "2001:db8::11";
        ReportSubscriptionOrigin.Shared.Remember(dual.App.Subscriptions[0]);

        var ipv4 = Assert.IsType<ConnectionReportTarget>(
            ConnectionReportTarget.FromSubscription(dual, "feed-1", dualKey, viaIpv6: false));
        Assert.Equal("direct", ipv4.Route);

        var ipv6 = Assert.IsType<ConnectionReportTarget>(
            ConnectionReportTarget.FromSubscription(dual, "feed-1", dualKey, viaIpv6: true));
        Assert.Equal("ipv6", ipv6.Route);
        Assert.Equal(Node8888, ipv6.Node);

        var (relay, relayRow, relayKey) = OfficialSettings();
        relayRow.DetourVia = "entry-hop";
        Assert.Null(ConnectionReportTarget.FromSubscription(relay, "feed-1", relayKey, viaIpv6: false));
        relayKey = SubscriptionEntry.RowKey(relayRow);
        ReportSubscriptionOrigin.Shared.Remember(relay.App.Subscriptions[0]);
        var chained = Assert.IsType<ConnectionReportTarget>(
            ConnectionReportTarget.FromSubscription(relay, "feed-1", relayKey, viaIpv6: false));
        Assert.Equal("relay", chained.Route);
    }

    [Fact]
    public void FromSubscription_rejects_retired_row_and_does_not_modify_settings()
    {
        var (settings, row, key) = OfficialSettings();
        row.DirectIpv6 = "2001:db8::11";
        var before = SubscriptionEntry.RowKey(row);
        ReportSubscriptionOrigin.Shared.Remember(settings.App.Subscriptions[0]);

        var target = Assert.IsType<ConnectionReportTarget>(
            ConnectionReportTarget.FromSubscription(settings, "feed-1", key, viaIpv6: true));
        Assert.Equal("ipv6", target.Route);
        Assert.Equal("2001:db8::11", row.DirectIpv6);
        Assert.Equal(before, SubscriptionEntry.RowKey(row));

        var (retiredSettings, retiredRow, retiredKey) = OfficialSettings();
        retiredRow.Protocol = "dns-tunnel";
        Assert.Null(ConnectionReportTarget.FromSubscription(retiredSettings, "feed-1", retiredKey, false));
    }

    private static ConnectionReportTarget Target(string url, VlessServerEntry row, bool viaIpv6 = false) =>
        Assert.IsType<ConnectionReportTarget>(ConnectionReportTarget.TryCreate(url, row, viaIpv6));

    private static (AppSettings Settings, VlessServerEntry Row, string RowKey) OfficialSettings(
        string mode = "subscribe",
        bool enabled = true,
        bool rejected = false,
        string feedId = "feed-1",
        string url = FeedUrl)
    {
        var row = Vless();
        var key = SubscriptionEntry.RowKey(row);
        var settings = new AppSettings();
        settings.App.ConfigMode = mode;
        settings.App.Subscriptions =
        [
            new SubscriptionEntry
            {
                Id = feedId,
                Name = "Synthetic official",
                LastRefreshedAt = DateTimeOffset.UtcNow,
                Url = url,
                Enabled = enabled,
                CacheRejected = rejected,
                Servers = [row],
            }
        ];
        ReportSubscriptionOrigin.Shared.Remember(settings.App.Subscriptions[0]);
        return (settings, row, key);
    }

    private static VlessServerEntry Vless(
        string server = "8.8.8.8",
        string protocol = "vless",
        string transport = "tcp",
        string security = "reality")
    {
        return new VlessServerEntry
        {
            Name = "Synthetic node",
            Server = server,
            Port = 443,
            Uuid = "synthetic-uuid",
            Protocol = protocol,
            Security = security,
            Transport = new VlessTransportConfig { Type = transport },
            Reality = new VlessRealityConfig
            {
                Enabled = true,
                ServerName = "example.com",
                Fingerprint = "firefox",
                PublicKey = "synthetic-public-key",
                ShortId = "01234567",
            },
            Tls = new VlessTlsConfig
            {
                Enabled = true,
                ServerName = "example.com",
            },
        };
    }
}
