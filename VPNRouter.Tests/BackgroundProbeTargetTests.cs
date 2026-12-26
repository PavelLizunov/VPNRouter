using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class BackgroundProbeTargetTests
{
    private const string OfficialFeedUrl = "https://ninitux.com/sub/test-only";
    private const string Node8888 = "838c4c2573848f58e74332341a7ca6bc5cd86a8aec7d644137d53b4d597f10f5";
    private const string Node1111 = "f1412386aa8db2579aff2636cb9511cacc5fd9880ecab60c048508fbe26ee4d9";
    private static readonly string ValidRealityKey = Convert.ToBase64String(
        Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Fact]
    public void AcceptsDirectOfficialVlessRealityIpv4AndStripsIpv6OnClone()
    {
        var row = DirectReality("8.8.8.8");
        row.DirectIpv6 = "2001:4860:4860::8888";

        var target = BackgroundProbeTarget.TryCreate(OfficialFeedUrl, row);

        Assert.NotNull(target);
        Assert.Equal(Node8888, target!.Node);
        Assert.Equal("vless", target.Protocol);
        Assert.Equal("direct", target.Route);
        Assert.NotSame(row, target.ProbeServer);
        Assert.Null(target.ProbeServer.DirectIpv6);
        Assert.Equal("2001:4860:4860::8888", row.DirectIpv6);
    }

    [Theory]
    [InlineData("https://ninitux.com/sub/test-only")]
    [InlineData("https://ninitux.com/api/v1/sub/test-only")]
    [InlineData("https://ninitux.com/api/v1/app/config/0123456789abcdef0123456789abcdef")]
    public void AcceptsOfficialSubscriptionUrls(string url)
    {
        var target = BackgroundProbeTarget.TryCreate(url, DirectReality("1.1.1.1"));
        Assert.NotNull(target);
        Assert.Equal(Node1111, target!.Node);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://ninitux.com/sub/test-only")]
    [InlineData("https://example.com/sub/test-only")]
    [InlineData("https://ninitux.com.evil.example/sub/test-only")]
    [InlineData("https://ninitux.com:8443/sub/test-only")]
    public void RejectsNonOfficialFeedUrls(string? url)
    {
        Assert.Null(BackgroundProbeTarget.TryCreate(url, DirectReality("8.8.8.8")));
    }

    [Fact]
    public void RejectsMandatoryRelaysAndChainedHops()
    {
        var relayed = DirectReality("8.8.8.8");
        relayed.DetourVia = "entry-hop";
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, relayed));

        var paired = DirectReality("8.8.8.8");
        paired.PairHop = DirectReality("1.1.1.1");
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, paired));

        var turnRelay = DirectReality("8.8.8.8");
        turnRelay.Protocol = "turnrelay";
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, turnRelay));
    }

    [Theory]
    [InlineData("hysteria2", "reality", "tcp")]
    [InlineData("tuic", "reality", "tcp")]
    [InlineData("vmess", "reality", "tcp")]
    [InlineData("wireguard", "reality", "tcp")]
    [InlineData("vless", "tls", "tcp")]
    [InlineData("vless", "none", "tcp")]
    [InlineData("vless", "reality", "grpc")]
    [InlineData("vless", "reality", "ws")]
    [InlineData("vless", "reality", "xhttp")]
    public void RejectsNonDirectVlessRealityTcpProfiles(string protocol, string security, string transport)
    {
        var row = DirectReality("8.8.8.8");
        row.Protocol = protocol;
        row.Security = security;
        row.Transport = new VlessTransportConfig { Type = transport };

        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, row));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("192.0.2.1")]
    [InlineData("224.0.0.1")]
    [InlineData("008.008.008.008")]
    [InlineData("vpn.example.com")]
    [InlineData("2001:4860:4860::8888")]
    public void RejectsNonPublicOrNonCanonicalIpv4Addresses(string server)
    {
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, DirectReality(server)));
    }

    [Fact]
    public void RejectsBrokenRealityOrPlaceholderOrSingleOutboundRows()
    {
        var noReality = DirectReality("8.8.8.8");
        noReality.Reality.Enabled = false;
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, noReality));

        var noSni = DirectReality("8.8.8.8");
        noSni.Reality.ServerName = "";
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, noSni));

        var badKey = DirectReality("8.8.8.8");
        badKey.Reality.PublicKey = "not-a-valid-32-byte-key";
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, badKey));

        var badUuid = DirectReality("8.8.8.8");
        badUuid.Uuid = "not-a-guid";
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, badUuid));

        var freeConfig = DirectReality("8.8.8.8");
        freeConfig.UseAsSingleOutbound = true;
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, freeConfig));

        var placeholder = DirectReality("8.8.8.8");
        placeholder.Reality.PublicKey = "DnT9hIvt5QEx07unHUeXbWxN4Qo1gnecN4p0s62nckU";
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, placeholder));

        var badPort = DirectReality("8.8.8.8");
        badPort.Port = 0;
        Assert.Null(BackgroundProbeTarget.TryCreate(OfficialFeedUrl, badPort));
    }

    [Fact]
    public void CollectFromSettingsOnlyReadsEnabledNonRejectedOfficialSubscriptionsAndDeduplicatesNodes()
    {
        var settings = new AppSettings();
        // Manual server must never be collected.
        settings.Vless.Servers.Add(DirectReality("9.9.9.9"));

        // Third-party feed must never be collected.
        settings.App.Subscriptions.Add(new SubscriptionEntry
        {
            Id = "third-party",
            Url = "https://other.example/sub/abc",
            Enabled = true,
            Servers = [DirectReality("4.2.2.1")],
        });

        // Disabled official feed must not be collected.
        settings.App.Subscriptions.Add(new SubscriptionEntry
        {
            Id = "disabled",
            Url = OfficialFeedUrl,
            Enabled = false,
            Servers = [DirectReality("4.2.2.2")],
        });

        // Rejected official cache must not be collected.
        settings.App.Subscriptions.Add(new SubscriptionEntry
        {
            Id = "rejected",
            Url = OfficialFeedUrl,
            Enabled = true,
            CacheRejected = true,
            Servers = [DirectReality("4.2.2.3")],
        });

        // Enabled official feed with duplicate node IP + relay + eligible nodes.
        var relay = DirectReality("4.2.2.4");
        relay.DetourVia = "hop-1";
        settings.App.Subscriptions.Add(new SubscriptionEntry
        {
            Id = "official",
            Url = OfficialFeedUrl,
            Enabled = true,
            Servers =
            [
                DirectReality("8.8.8.8", port: 443),
                DirectReality("8.8.8.8", port: 8443),
                relay,
                DirectReality("1.1.1.1", port: 443),
            ],
        });

        foreach (var feed in settings.App.Subscriptions)
        {
            feed.LastRefreshedAt = DateTimeOffset.UtcNow;
            ReportSubscriptionOrigin.Shared.Remember(feed);
        }
        var collected = BackgroundProbeTarget.CollectFromSettings(settings);
        Assert.Equal(new[] { Node8888, Node1111 }, collected.Select(t => t.Node).ToArray());
    }

    internal static VlessServerEntry DirectReality(string server, int port = 443) => new()
    {
        Name = $"Test {server}",
        Protocol = "vless",
        Server = server,
        Port = port,
        Uuid = "11111111-2222-3333-4444-555555555555",
        Security = "reality",
        Reality = new VlessRealityConfig
        {
            Enabled = true,
            ServerName = "www.cloudflare.com",
            PublicKey = ValidRealityKey,
            ShortId = "a1b2c3d4",
        },
        Transport = new VlessTransportConfig { Type = "tcp" },
    };
}
