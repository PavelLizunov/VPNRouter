using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public class VlessSecurityOptionsTests
{
    private const string Uuid = "00000000-0000-4000-8000-000000000001";
    private const string RejectedHost = "old.invalid";
    private const string SupportedHost = "fresh.invalid";
    private const string FixtureValue = "synthetic-option-value";

    [Theory]
    [InlineData("security", "VLESS security")]
    [InlineData("security=", "VLESS security")]
    [InlineData("security=" + FixtureValue, "VLESS security")]
    [InlineData("security=tls&security=tls", "VLESS security")]
    [InlineData("security=tls&%53ECURITY=none", "VLESS security")]
    [InlineData("encryption", "VLESS encryption")]
    [InlineData("encryption=", "VLESS encryption")]
    [InlineData("encryption=" + FixtureValue, "VLESS encryption")]
    [InlineData("Encryption=none&encryption=none", "VLESS encryption")]
    [InlineData("pqv", "VLESS pqv")]
    [InlineData("p%71v=", "VLESS pqv")]
    [InlineData("PQV=false", "VLESS pqv")]
    [InlineData("mldsa65Verify=" + FixtureValue, "VLESS pqv")]
    public void UriRejectsUnsupportedOrAmbiguousSecurityWithASafeOptionLabel(string query, string label)
    {
        var uri = UriRow(RejectedHost, query);
        var error = Assert.Throws<UnsupportedServerOptionException>(() => ServerUriParser.Parse(uri));
        Assert.Equal(label, error.Option);
        Assert.DoesNotContain(FixtureValue, error.Message);
        Assert.Null(ServerUriParser.TryParse(uri));
    }

    [Theory]
    [InlineData(""" "encryption":"synthetic-option-value" """, "VLESS encryption")]
    [InlineData(""" "encryption":null """, "VLESS encryption")]
    [InlineData(""" "encryption":[] """, "VLESS encryption")]
    [InlineData(""" "encryption":"none","Encryption":"none" """, "VLESS encryption")]
    [InlineData(""" "security":false """, "VLESS security")]
    [InlineData(""" "security":"tls" """, "VLESS security")]
    [InlineData(""" "security":"none","security":"none" """, "VLESS security")]
    [InlineData(""" "tls":true """, "VLESS TLS options")]
    [InlineData(""" "tls":{"enabled":"true"} """, "VLESS TLS options")]
    [InlineData(""" "tls":{"enabled":true,"Enabled":false} """, "VLESS TLS options")]
    [InlineData(""" "tls":{"enabled":true},"tls":{"enabled":false} """, "VLESS TLS options")]
    [InlineData(""" "tls":{"enabled":true,"alpn":["h2",42]} """, "VLESS TLS options")]
    [InlineData(""" "tls":{"enabled":true,"reality":[]} """, "VLESS Reality options")]
    [InlineData(""" "tls":{"enabled":true,"reality":{"enabled":true},"Reality":{"enabled":false}} """, "VLESS Reality options")]
    [InlineData(""" "tls":{"enabled":false,"reality":{"enabled":true}} """, "VLESS Reality options")]
    [InlineData(""" "tls":{"enabled":true,"reality":{"enabled":true,"short_id":4}} """, "VLESS Reality options")]
    [InlineData(""" "tls":{"enabled":true,"reality":{"enabled":true,"short_id":"ab","short-id":"cd"}} """, "VLESS Reality options")]
    [InlineData(""" "tls":{"utls":{"enabled":true,"fingerprint":null}} """, "VLESS uTLS options")]
    [InlineData(""" "tls":{"pqv":null} """, "VLESS pqv")]
    [InlineData(""" "tls":{"enabled":true,"reality":{"ml-dsa-65-verify":"synthetic-option-value"}} """, "VLESS pqv")]
    [InlineData(""" "PQV":false """, "VLESS pqv")]
    public void JsonRejectsBeforeShareLinkProjection(string fields, string label)
    {
        using var doc = JsonDocument.Parse(JsonFeed(JsonRow(RejectedHost, fields), JsonRow(SupportedHost)));
        var uris = SingBoxJsonSubscription.ParseOutboundsToUris(doc.RootElement, out var skippedChains, out var rejected);
        Assert.False(skippedChains);
        Assert.Equal(label, rejected);
        Assert.Equal(SupportedHost, ServerUriParser.Parse(Assert.Single(uris)).Server);
    }

    [Theory]
    [InlineData("uri", "VLESS pqv")]
    [InlineData("json", "VLESS pqv")]
    [InlineData("yaml", "VLESS pqv")]
    [InlineData("yaml-tls", "VLESS TLS options")]
    public async Task RefreshReplacesLegacyProjectionOnRejectionAndKeepsItOnTransientFailure(string format, string label)
    {
        const string url = "https://feed.invalid/security";
        var clashTls = YamlRow(RejectedHost, "tls: true\n    skip-cert-verify: true\n    pinSHA256: " + FixtureValue);
        var (rejected, mixed) = format switch
        {
            "uri" => (UriRow(RejectedHost, "security=none&pqv=" + FixtureValue),
                UriRow(RejectedHost, "security=none&pqv=" + FixtureValue) + "\n" + UriRow(SupportedHost, "security=none")),
            "json" => (JsonFeed(JsonRow(RejectedHost, """ "pqv":"synthetic-option-value" """)),
                JsonFeed(JsonRow(RejectedHost, """ "pqv":"synthetic-option-value" """), JsonRow(SupportedHost))),
            "yaml-tls" => (YamlFeed(clashTls), YamlFeed(clashTls, YamlRow(SupportedHost))),
            _ => (YamlFeed(YamlRow(RejectedHost, "pqv: " + FixtureValue)),
                YamlFeed(YamlRow(RejectedHost, "pqv: " + FixtureValue), YamlRow(SupportedHost)))
        };
        var old = ServerUriParser.Parse(UriRow(RejectedHost, format == "yaml-tls" ? "security=tls" : "security=none"));
        var original = new List<VlessServerEntry> { old };
        var generation = DateTimeOffset.UtcNow.AddDays(-1);
        var feed = new SubscriptionEntry { Url = url, Servers = original, LastRefreshedAt = generation, LastServerCount = 1 };
        var previousHttp = SubscriptionFetcher.Http;
        var sink = new CapturingSink();
        using var logger = sink.CreateLogger();
        var ct = TestContext.Current.CancellationToken;
        try
        {
            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, rejected, statusCode: 503);
            Assert.Equal((0, (string?)null), await SubscriptionFetcher.RefreshEntryWithRejectionAsync(feed, logger, ct));
            Assert.Same(original, feed.Servers);
            Assert.Equal(generation, feed.LastRefreshedAt);
            Assert.False(feed.CacheRejected);

            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, mixed);
            Assert.Equal((1, label), await SubscriptionFetcher.RefreshEntryWithRejectionAsync(feed, logger, ct));
            Assert.Equal(SupportedHost, Assert.Single(feed.Servers).Server);
            Assert.True(feed.CacheRejected);
            Assert.Equal(1, feed.LastServerCount);

            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, rejected);
            var error = await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
                SubscriptionFetcher.RefreshEntryAsync(feed, logger, ct));
            Assert.Equal(label, error.Option);
            Assert.DoesNotContain(FixtureValue, error.Message);
            Assert.Empty(feed.Servers);
            Assert.Equal(0, feed.LastServerCount);
            Assert.True(feed.CacheRejected);

            SubscriptionFetcher.Http = new FakeHttpClient().Setup(url, "", statusCode: 503);
            Assert.Equal(0, await SubscriptionFetcher.RefreshEntryAsync(feed, logger, ct));
            Assert.Empty(feed.Servers);
            Assert.True(feed.CacheRejected);
            sink.AssertExcludes(FixtureValue, Uuid, url);
        }
        finally { SubscriptionFetcher.Http = previousHttp; }
    }

    private static string UriRow(string server, string query) => $"vless://{Uuid}@{server}:443?{query}#same";
    private static string JsonFeed(params string[] rows) => "{\"outbounds\":[" + string.Join(",", rows) + "]}";
    private static string JsonRow(string server, string fields = "") =>
        $"{{\"type\":\"vless\",\"tag\":\"{server}\",\"server\":\"{server}\",\"server_port\":443,\"uuid\":\"{Uuid}\"" +
        (fields.Length == 0 ? "}" : "," + fields + "}");
    private static string YamlFeed(params string[] rows) => "proxies:\n" + string.Join("\n", rows);
    private static string YamlRow(string server, string fields = "") =>
        $"  - name: {server}\n    type: vless\n    server: {server}\n    port: 443\n    uuid: {Uuid}" +
        (fields.Length == 0 ? "" : "\n    " + fields);
}
