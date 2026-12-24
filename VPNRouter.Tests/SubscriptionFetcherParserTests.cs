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
}
