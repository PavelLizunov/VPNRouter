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
    private const string PublicKey = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8";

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
    [InlineData("type=tcp", "tls")]
    [InlineData("security=none&encryption=none", "none")]
    [InlineData("Security=TLS&Encryption=NONE&sni=cdn.invalid", "TLS")]
    [InlineData("security=reality&encryption=none&pbk=" + PublicKey + "&sid=abcd", "reality")]
    public void UriPreservesSupportedModes(string query, string mode)
    {
        var row = ServerUriParser.Parse(UriRow(SupportedHost, query));
        Assert.Equal(mode, row.Security);
        Assert.Equal(mode.Equals("tls", StringComparison.OrdinalIgnoreCase), row.Tls?.Enabled == true);
        var tls = ConfigGenerator.BuildVlessOutbound(row, "proxy").Tls;
        if (mode == "none") Assert.Null(tls);
        else
        {
            Assert.NotNull(tls);
            Assert.True(tls.Enabled);
            Assert.Equal(mode == "reality", tls.Reality?.Enabled == true);
        }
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
    [InlineData("encryption: synthetic-option-value", "VLESS encryption")]
    [InlineData("encryption:", "VLESS encryption")]
    [InlineData("encryption: [none]", "VLESS encryption")]
    [InlineData("encryption: none\n    EnCrypTion: none", "VLESS encryption")]
    [InlineData("encryption: none\n    encryption: none", "VLESS encryption")]
    [InlineData("security: false", "VLESS security")]
    [InlineData("security: tls", "VLESS security")]
    [InlineData("security: none\n    Security: none", "VLESS security")]
    [InlineData("tls:", "VLESS TLS options")]
    [InlineData("tls: \"true\"", "VLESS TLS options")]
    [InlineData("tls: 0", "VLESS TLS options")]
    [InlineData("tls: {enabled: true}", "VLESS TLS options")]
    [InlineData("tls: true\n    tls: false", "VLESS TLS options")]
    [InlineData("tls: true\n    TLS: false", "VLESS TLS options")]
    [InlineData("tls: true\n    sni: cdn.invalid\n    servername: cdn.invalid", "VLESS TLS options")]
    [InlineData("tls: true\n    alpn: [h2, 42]", "VLESS TLS options")]
    [InlineData("tls: true\n    skip-cert-verify: true", "VLESS TLS options")]
    [InlineData("skip-cert-verify:", "VLESS TLS options")]
    [InlineData("skip-cert-verify: \"false\"", "VLESS TLS options")]
    [InlineData("skip-cert-verify: 0", "VLESS TLS options")]
    [InlineData("skip-cert-verify: [false]", "VLESS TLS options")]
    [InlineData("skip_cert_verify: false", "VLESS TLS options")]
    [InlineData("fingerprint: synthetic-option-value", "VLESS TLS options")]
    [InlineData("Name_Cert_Verify: synthetic-option-value", "VLESS TLS options")]
    [InlineData("certificate:", "VLESS TLS options")]
    [InlineData("privateKey: synthetic-option-value", "VLESS TLS options")]
    [InlineData("pin-sha-256: synthetic-option-value", "VLESS TLS options")]
    [InlineData("<<: {pinSHA256: synthetic-option-value}", "VLESS TLS options")]
    [InlineData("ech-opts: {enable: false}", "VLESS TLS options")]
    [InlineData("shadow-tls-opts: {}", "VLESS TLS options")]
    [InlineData("restls-opts: null", "VLESS TLS options")]
    [InlineData("jls-opts: {enabled: true}", "VLESS TLS options")]
    [InlineData("reality-opts: []", "VLESS Reality options")]
    [InlineData("reality-opts: {short-id: 1234}", "VLESS Reality options")]
    [InlineData("reality-opts: {short-id: ab, short-id: cd}", "VLESS Reality options")]
    [InlineData("reality-opts: {short_id: ab}", "VLESS Reality options")]
    [InlineData("reality-opts:\n      MLDSA65-VERIFY: synthetic-option-value", "VLESS pqv")]
    [InlineData("PqV:", "VLESS pqv")]
    [InlineData("<<: {pqv: synthetic-option-value}", "VLESS pqv")]
    [InlineData("<<: {pqv: synthetic-option-value}\n    <<: {udp: true}", "VLESS security")]
    [InlineData("<<: {<<: {pqv: synthetic-option-value}, <<: {udp: true}}", "VLESS security")]
    [InlineData("tls: true\n    reality-opts: {public-key: " + PublicKey + ", short-id: abcd}\n    alpn: h2", "VLESS Reality options")]
    [InlineData("tls: true\n    reality-opts: {public-key: " + PublicKey + ", short-id: abcd}\n    <<: {ALPN: [h2]}", "VLESS Reality options")]
    [InlineData("tls: true\n    reality-opts: {public-key: " + PublicKey + ", short-id: abcd}\n    alpn: [\"\"]", "VLESS Reality options")]
    [InlineData("<<: {tls: true}\n    tls: false", "VLESS TLS options")]
    public void YamlRejectsBeforeCaseFoldingAndShareLinkProjection(string fields, string label)
    {
        var uris = ClashYamlParser.ParseProxiesToUris(YamlFeed(YamlRow(RejectedHost, fields), YamlRow(SupportedHost)),
            out var skippedChains, out var rejected);
        Assert.False(skippedChains);
        Assert.Equal(label, rejected);
        Assert.Equal(SupportedHost, ServerUriParser.Parse(Assert.Single(uris)).Server);
    }

    [Fact]
    public void YamlRejectsRepeatedMergeInAliasedSourceAndKeepsMergeSequenceAndShadowsocks()
    {
        var body = $$"""
            defaults: &ambiguous
              <<: {pqv: synthetic-option-value}
              <<: {type: vless}
            proxies:
              - name: rejected
                <<: [{<<: *ambiguous}, {server: {{RejectedHost}}, port: 443}]
                uuid: {{Uuid}}
              - name: supported-tls
                <<: [{type: vless, server: {{SupportedHost}}, tls: true}, {server: unused.invalid, alpn: [h2]}]
                port: 443
                uuid: {{Uuid}}
              - name: supported-ss
                <<: {pqv: synthetic-option-value}
                <<: {udp: true}
                type: ss
                server: ss.invalid
                port: 443
                cipher: aes-256-gcm
                password: fixture
            """;
        var uris = ClashYamlParser.ParseProxiesToUris(body, out var skippedChains, out var rejected);
        Assert.False(skippedChains);
        Assert.Equal("VLESS security", rejected);
        Assert.Collection(uris,
            uri =>
            {
                var tls = ServerUriParser.Parse(uri);
                Assert.Equal(SupportedHost, tls.Server);
                Assert.Equal("h2", tls.Tls?.Alpn);
            },
            uri => Assert.Equal("shadowsocks", ServerUriParser.Parse(uri).Protocol));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"\"")]
    public void YamlPreservesRealityWithEmptyAlpn(string alpn)
    {
        var body = YamlFeed(YamlRow(SupportedHost,
            $"tls: true\n    reality-opts: {{public-key: {PublicKey}, short-id: abcd}}\n    alpn: {alpn}"));
        var uris = ClashYamlParser.ParseProxiesToUris(body, out _, out var rejected);
        Assert.Null(rejected);
        Assert.True(ServerUriParser.Parse(Assert.Single(uris)).Reality?.Enabled == true);
    }

    [Fact]
    public void StructuredFeedsPreserveDefaultTlsAndRealityModes()
    {
        var json = JsonFeed(JsonRow("plain.invalid", """ "encryption":"none","tls":null """),
            JsonRow("tls.invalid", """ "tls":{"enabled":true,"insecure":true,"alpn":["h2"]} """),
            JsonRow("reality.invalid", $$$"""
                "tls":{"enabled":true,"server_name":"cdn.invalid","utls":{"enabled":true,"fingerprint":"chrome"},
                "reality":{"enabled":true,"public_key":"{{{PublicKey}}}","short_id":"abcd"}}
                """));
        var yaml = YamlFeed(YamlRow("plain.invalid", "encryption: none"),
            YamlRow("tls.invalid", "tls: true\n    skip-cert-verify: false\n    client-fingerprint: chrome\n    alpn: [h2]"),
            YamlRow("reality.invalid", "tls: true\n    skip-cert-verify: false\n    servername: cdn.invalid\n" +
                "    client-fingerprint: chrome\n" +
                $"    reality-opts: {{public-key: {PublicKey}, short-id: abcd}}"));

        foreach (var (body, insecure, fingerprint) in new[] { (json, true, ""), (yaml, false, "chrome") })
        {
            var rows = SubscriptionFetcher.ParseBody(body);
            Assert.Collection(rows,
                plain => Assert.Equal("none", plain.Security),
                tls =>
                {
                    Assert.Equal("tls", tls.Security);
                    Assert.True(tls.Tls?.Enabled == true);
                    Assert.Equal(insecure, tls.Tls?.Insecure);
                    Assert.Equal(fingerprint, tls.Tls?.Fingerprint);
                    Assert.Equal("h2", tls.Tls?.Alpn);
                },
                reality =>
                {
                    Assert.Equal("reality", reality.Security);
                    Assert.True(reality.Reality?.Enabled == true);
                    Assert.Equal(PublicKey, reality.Reality?.PublicKey);
                    Assert.Equal("cdn.invalid", reality.Reality?.ServerName);
                    Assert.Equal("chrome", reality.Reality?.Fingerprint);
                });
        }
    }

    [Fact]
    public void StructuredChainsCannotUseARejectedVlessHop()
    {
        var json = JsonFeed(JsonRow("exit.invalid", """ "detour":"old.invalid" """),
            JsonRow(RejectedHost, """ "tls":{"reality":{"mldsa65_verify":false}} """),
            """ {"type":"shadowsocks","server":"fresh.invalid","server_port":443,"method":"aes-256-gcm","password":"fixture"} """);
        var yaml = YamlFeed(YamlRow("exit.invalid", "dialer-proxy: old.invalid"),
            YamlRow(RejectedHost, "reality-opts: {mldsa65-verify: false}"),
            "  - {name: supported, type: ss, server: fresh.invalid, port: 443, cipher: aes-256-gcm, password: fixture}");
        foreach (var body in new[] { json, yaml })
        {
            var supported = Assert.Single(SubscriptionFetcher.ParseBody(body));
            Assert.Equal(SupportedHost, supported.Server);
            Assert.Equal("shadowsocks", supported.Protocol);
        }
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
