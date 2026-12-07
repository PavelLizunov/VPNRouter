using System.Text.Json;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public class SubscriptionFetcherParserTests
{
    private const string Uri1 = "vless://uuid1@server1.example:443?security=tls&type=tcp&flow=xtls-rprx-vision#one";
    private const string Uri2 = "vless://uuid2@server2.example:443?security=tls&type=tcp#two";

    private static string Base64(string s) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s));

    [Fact]
    public void ParseBody_PlainVlessUris_ReturnsAllEntries()
    {
        var body = $"{Uri1}\n{Uri2}\n";

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Equal(2, result.Count);
        Assert.Equal("server1.example", result[0].Server);
        Assert.Equal("server2.example", result[1].Server);
    }

    [Fact]
    public async Task RefreshEntryAsync_MixedFeed_PreservesRetiredIdentityAndUpdatesSupportedRows()
    {
        const string url = "https://provider.example/sub";
        var retired = new VlessServerEntry { Name = "two", Protocol = "dns-tunnel", Server = "retired.example" };
        var feed = new SubscriptionEntry { Url = url, Servers = [retired] };
        var retiredKey = SubscriptionEntry.RowKey(retired);
        var previous = SubscriptionFetcher.Http;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, $"dns-tunnel://old-profile#two\n{Uri2}");
            Assert.Equal(1, await SubscriptionFetcher.RefreshEntryAsync(feed, ct: TestContext.Current.CancellationToken));
            Assert.Equal(1, feed.LastServerCount);
            Assert.Same(retired, feed.FindExactRow(retired.Name, retiredKey));
            Assert.Equal("server2.example", Assert.Single(feed.Servers, row => !row.IsRetiredDnsTunnel()).Server);
            Assert.False(feed.CacheRejected);
        }
        finally
        {
            SubscriptionFetcher.Http = previous;
        }
    }

    [Fact]
    public void ParseBody_RawBase64_DecodesAndParses()
    {
        var body = Base64($"{Uri1}\n{Uri2}");

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void ParseBody_JsonWrapperWithConfig_DecodesBase64Inner()
    {
        var inner = Base64($"{Uri1}\n{Uri2}");
        var body = $@"{{""config"":""{inner}""}}";

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void ParseBody_JsonWithoutConfigField_ReturnsEmpty()
    {
        var body = @"{""servers"":[]}";

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Empty(result);
    }

    [Fact]
    public void ParseBody_MalformedJson_FallsBackToTrimmedBodyThenEmpty()
    {
        var body = "{not-json";

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Empty(result);
    }

    [Fact]
    public void ParseBody_DuplicateUri_DeduplicatedByServerPortUuidFlow()
    {
        var body = $"{Uri1}\n{Uri1}\n{Uri2}\n";

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void ParseBody_ShadowsocksKeepsDifferentPluginAndUdpOverTcpVariants()
    {
        const string prefix = "ss://aes-128-gcm:fixture@edge.example:443";
        const string plugin = prefix + "?plugin=obfs-local&pluginopts=obfs%3Dtls";
        var rows = SubscriptionFetcher.ParseBody(string.Join('\n', prefix, plugin, plugin + "&uot=1", plugin));
        Assert.Equal(3, rows.Count);
        Assert.Single(rows, row => row.Plugin.Length == 0 && row.ShadowsocksUotVersion == null);
        Assert.Single(rows, row => row.PluginOpts == "obfs=tls" && row.ShadowsocksUotVersion == null);
        Assert.Single(rows, row => row.ShadowsocksUotVersion == 2);
    }

    [Fact]
    public async Task RefreshEntryAsync_RetainsDifferentWsDialOptionsAndExactRowIdentity()
    {
        const string url = "https://provider.example/sub";
        const string prefix = "vless://00000000-0000-4000-8000-000000000001@edge.example:443" +
            "?type=ws&host=cdn.example";
        const string plain = prefix + "&path=%2Fws#node";
        const string early = prefix + "&path=%2Fws&ed=2048&eh=Sec-WebSocket-Protocol#node";
        const string otherPath = prefix + "&path=%2Fother#node";
        var feed = new SubscriptionEntry { Url = url };
        var previous = SubscriptionFetcher.Http;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, Base64($"{plain}\n{early}\n{otherPath}\n{early}"));
            Assert.Equal(3, await SubscriptionFetcher.RefreshEntryAsync(feed, ct: TestContext.Current.CancellationToken));
            var selected = Assert.Single(feed.Servers, row => row.Transport.MaxEarlyData == 2048);
            var selectedKey = SubscriptionEntry.RowKey(selected);
            Assert.Equal(3, feed.Servers.Select(SubscriptionEntry.RowKey).Distinct().Count());

            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, Base64($"{otherPath}\n{early}\n{plain}"));
            Assert.Equal(3, await SubscriptionFetcher.RefreshEntryAsync(feed, ct: TestContext.Current.CancellationToken));
            Assert.Equal("Sec-WebSocket-Protocol", feed.FindExactRow(selected.Name, selectedKey)?.Transport.EarlyDataHeaderName);
            var legacy = Assert.Single(feed.Servers, row => row.Transport.MaxEarlyData == 0 && row.Transport.Path == "/ws");
            var saved = JsonSerializer.Serialize(legacy, AppJsonContext.Default.VlessServerEntry);
            Assert.DoesNotContain("MaxEarlyData", saved);
            Assert.DoesNotContain("EarlyDataHeaderName", saved);
        }
        finally
        {
            SubscriptionFetcher.Http = previous;
        }
    }

    [Theory]
    [InlineData("security=tls&allowInsecure=0", "security=tls&allowInsecure=1")]
    [InlineData("security=tls&sni=one.example", "security=tls&sni=two.example")]
    [InlineData("security=tls&alpn=h2", "security=tls&alpn=http%2F1.1")]
    [InlineData("security=tls", "security=none")]
    [InlineData("security=reality&pbk=public-fixture&sid=1234", "security=reality&pbk=public-fixture&sid=5678")]
    public void ParseBody_WsSecurityVariantsSurviveEitherFeedOrder(string first, string second)
    {
        const string prefix = "vless://00000000-0000-4000-8000-000000000001@edge.example:443?type=ws&";
        var left = prefix + first + "#node";
        var right = prefix + second + "#node";
        var forward = SubscriptionFetcher.ParseBody($"{left}\n{right}\n{left}");
        var reverse = SubscriptionFetcher.ParseBody($"{right}\n{left}\n{right}");

        Assert.Equal(2, forward.Count);
        Assert.Equal(2, reverse.Count);
        Assert.Equal(SubscriptionEntry.RowKey(VlessUriParser.Parse(left)), SubscriptionEntry.RowKey(forward[0]));
        Assert.Equal(SubscriptionEntry.RowKey(VlessUriParser.Parse(right)), SubscriptionEntry.RowKey(reverse[0]));
    }

    [Theory]
    [InlineData("insecure=0", "insecure=1")]
    [InlineData("sni=first.example", "sni=second.example")]
    [InlineData("obfs=none", "obfs=salamander&obfs-password=fixture")]
    [InlineData("up=11&down=13", "up=12&down=13")]
    [InlineData("ports=443,8000-8002", "ports=443,9000-9002")]
    [InlineData("pair=first", "pair=second")]
    public void ParseBody_Hysteria2DialOptionsSurviveEitherFeedOrder(string first, string second)
    {
        const string prefix = "hy2://fixture@edge.example:443?";
        var left = prefix + first + "#node";
        var right = prefix + second + "#node";

        Assert.Equal(2, SubscriptionFetcher.ParseBody($"{left}\n{right}\n{left}").Count);
        Assert.Equal(2, SubscriptionFetcher.ParseBody($"{right}\n{left}\n{right}").Count);
    }

    [Theory]
    [InlineData("hy2://fixture@edge.example:443?insecure=1&pinSHA256=secret-fixture", "pinSHA256")]
    [InlineData("{\"outbounds\":[{\"type\":\"vless\",\"server\":\"edge.example\",\"server_port\":443," +
        "\"uuid\":\"00000000-0000-4000-8000-000000000001\",\"transport\":{\"type\":\"ws\"}," +
        "\"tls\":{\"enabled\":true,\"insecure\":true,\"certificate_public_key_sha256\":[\"secret-fixture\"]}}]}",
        "certificate_public_key_sha256")]
    public async Task RefreshEntryAsync_ExplicitlyRejectedPinCannotRetainLegacyUnpinnedCache(string body, string option)
    {
        const string url = "https://provider.example/sub";
        var feed = new SubscriptionEntry { Url = url, Servers = [VlessUriParser.Parse(Uri1)], LastServerCount = 1 };
        var previous = SubscriptionFetcher.Http;
        var ct = TestContext.Current.CancellationToken;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, "", statusCode: 503);
            Assert.Equal(0, await SubscriptionFetcher.RefreshEntryAsync(feed, ct: ct));
            Assert.Single(feed.Servers);

            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, body);
            var error = await Assert.ThrowsAsync<UnsupportedServerOptionException>(() => SubscriptionFetcher.RefreshEntryAsync(feed, ct: ct));
            Assert.Contains(option, error.Message);
            Assert.DoesNotContain("secret-fixture", error.Message);
            Assert.Empty(feed.Servers);
            Assert.Equal(0, feed.LastServerCount);
        }
        finally
        {
            SubscriptionFetcher.Http = previous;
        }
    }

    [Fact]
    public async Task StartupRetainsCacheOnHttpFailureButRefusesTheLegacyProjectionAfterPinRejection()
    {
        const string url = "https://provider.example/sub";
        const string unpinned = "hy2://fixture@edge.example:443?insecure=1#cached";
        var cached = ServerUriParser.Parse(unpinned);
        var previous = SubscriptionFetcher.Http;
        var ct = TestContext.Current.CancellationToken;
        AppSettings Settings()
        {
            var settings = new AppSettings();
            settings.App.ConfigMode = "subscribe";
            settings.App.Subscriptions = [new() { Url = url, Servers = [cached] }];
            settings.Vless.Servers = [cached];
            settings.Vless.ActiveServer = cached.Name;
            return settings;
        }

        try
        {
            var offline = Settings();
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, "", statusCode: 503);
            Assert.Equal(1, await SubscriptionResolver.ResolveAsync(offline, true, ct: ct));
            Assert.Same(cached, Assert.Single(offline.Vless.GetActiveServers()));

            var rejected = Settings();
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, unpinned.Replace("#", "&pinSHA256=fixture#"));
            var error = await Assert.ThrowsAsync<UnsupportedServerOptionException>(
                () => SubscriptionResolver.ResolveAsync(rejected, true, ct: ct));
            Assert.Contains("pinSHA256", error.Message);
            Assert.Empty(Assert.Single(rejected.App.Subscriptions).Servers);
        }
        finally { SubscriptionFetcher.Http = previous; }
    }

    [Fact]
    public async Task StartupWithAPartialRejectionUsesOnlyRowsFromTheNewFeed()
    {
        const string url = "https://provider.example/sub";
        const string cachedLink = "hy2://fixture@edge.example:443?insecure=1#cached";
        var cached = ServerUriParser.Parse(cachedLink);
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [new() { Url = url, Servers = [cached] }];
        settings.Vless.Servers = [cached];
        var previous = SubscriptionFetcher.Http;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url,
                cachedLink.Replace("#", "&pinSHA256=fixture#") + "\n" + Uri1);

            Assert.Equal(1, await SubscriptionResolver.ResolveAsync(settings, true, ct: TestContext.Current.CancellationToken));
            Assert.Equal("server1.example", Assert.Single(settings.Vless.GetActiveServers()).Server);
        }
        finally { SubscriptionFetcher.Http = previous; }
    }

    [Fact]
    public void ParseBody_UnsupportedSchemes_FilteredOut()
    {
        var body =
            $"{Uri1}\n" +
            "http://not-a-vpn.example/\n" +
            "# this is a comment line\n" +
            "random-garbage-no-scheme\n" +
            $"{Uri2}\n";

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void ParseBody_EmptyBody_ReturnsEmpty()
    {
        Assert.Empty(SubscriptionFetcher.ParseBody(""));
        Assert.Empty(SubscriptionFetcher.ParseBody("   \n\t  \n"));
    }
}
