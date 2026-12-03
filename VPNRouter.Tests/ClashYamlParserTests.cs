#nullable enable
using System.Linq;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class ClashYamlParserTests
{
    private const string MixedClashYaml = @"
proxies:
  - name: ""DE-Reality""
    type: vless
    server: de.example.com
    port: 443
    uuid: 11111111-2222-3333-4444-555555555555
    network: tcp
    tls: true
    flow: xtls-rprx-vision
    servername: www.microsoft.com
    client-fingerprint: chrome
    reality-opts:
      public-key: aBcDeFpublickey123
      short-id: 0123abcd
  - name: ""HY2-node""
    type: hysteria2
    server: hy.example.com
    port: 8443
    password: secretpass
    sni: hy.example.com
    skip-cert-verify: true
  - name: ""SS-node""
    type: ss
    server: ss.example.com
    port: 8388
    cipher: aes-256-gcm
    password: sspassword
  - name: ""Trojan-skip""
    type: trojan
    server: tr.example.com
    port: 443
    password: shouldbeskipped
proxy-groups:
  - name: auto
    type: url-test
";

    [Fact]
    public void LooksLikeClashYaml_DetectsProxiesKey()
    {
        Assert.True(ClashYamlParser.LooksLikeClashYaml(MixedClashYaml));
        Assert.True(ClashYamlParser.LooksLikeClashYaml("proxies:\n  - name: x"));
    }

    [Fact]
    public void LooksLikeClashYaml_RejectsNonClashBodies()
    {
        Assert.False(ClashYamlParser.LooksLikeClashYaml("vless://uuid@host:443?security=reality#n"));
        Assert.False(ClashYamlParser.LooksLikeClashYaml("dmxlc3M6Ly91dWlkQGhvc3Q6NDQz"));
        Assert.False(ClashYamlParser.LooksLikeClashYaml(""));
        Assert.False(ClashYamlParser.LooksLikeClashYaml("Zm9vproxies:bar"));
    }

    [Fact]
    public void ParseProxiesToUris_MapsSupportedSkipsUnsupported()
    {
        var uris = ClashYamlParser.ParseProxiesToUris(MixedClashYaml);

        Assert.Equal(3, uris.Count);
        Assert.Contains(uris, u => u.StartsWith("vless://"));
        Assert.Contains(uris, u => u.StartsWith("hysteria2://"));
        Assert.Contains(uris, u => u.StartsWith("ss://"));
        Assert.DoesNotContain(uris, u => u.StartsWith("trojan://"));
    }

    [Fact]
    public void ParseBody_ClashYaml_ProducesEntriesWithCorrectFields()
    {
        var entries = SubscriptionFetcher.ParseBody(MixedClashYaml);

        Assert.Equal(3, entries.Count);

        var vless = Assert.Single(entries, e => e.Protocol == "vless");
        Assert.Equal("de.example.com", vless.Server);
        Assert.Equal(443, vless.Port);
        Assert.Equal("11111111-2222-3333-4444-555555555555", vless.Uuid);
        Assert.Equal("xtls-rprx-vision", vless.Flow);
        Assert.Equal("aBcDeFpublickey123", vless.Reality.PublicKey);
        Assert.Equal("0123abcd", vless.Reality.ShortId);
        Assert.Equal("www.microsoft.com", vless.Reality.ServerName);

        var hy2 = Assert.Single(entries, e => e.Protocol == "hysteria2");
        Assert.Equal("hy.example.com", hy2.Server);
        Assert.Equal(8443, hy2.Port);

        var ss = Assert.Single(entries, e => e.Protocol == "shadowsocks");
        Assert.Equal("ss.example.com", ss.Server);
        Assert.Equal(8388, ss.Port);
    }

    [Fact]
    public void ParseBody_ClashYaml_TlsNoRealityMapsAsTls()
    {
        const string tlsYaml = @"
proxies:
  - name: ""TLS-only""
    type: vless
    server: tls.example.com
    port: 443
    uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
    network: ws
    tls: true
    servername: cdn.example.com
    ws-opts:
      path: /vpn
      headers:
        Host: cdn.example.com
";
        var entries = SubscriptionFetcher.ParseBody(tlsYaml);
        var e = Assert.Single(entries);
        Assert.Equal("tls.example.com", e.Server);
        Assert.Equal("vless", e.Protocol);
        Assert.Equal("cdn.example.com", e.Transport.Headers["Host"]);
    }

    [Theory]
    [InlineData("ws", "{Host: cdn.example.com, X-Example: [first, second]}")]
    [InlineData("ws", "{Host: {value: cdn.example.com}}")]
    [InlineData("ws", "{Host: cdn.example.com, host: other.example.com}")]
    [InlineData("ws", "{Host: cdn.example.com, Host: other.example.com}")]
    [InlineData("ws", "{Host: null, host: other.example.com}")]
    [InlineData("ws", "[cdn.example.com]")]
    [InlineData("httpupgrade", "{Host: [cdn.example.com]}")]
    [InlineData("xhttp", "{Host: cdn.example.com, X-Example: [first, second]}")]
    public void ParseProxiesToUris_UnsupportedVlessHeaders_SkipsOnlyThatProxy(string network, string headers)
    {
        var yaml = $$"""
            proxies:
              - name: unsupported-headers
                type: vless
                server: tls.example.com
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
                network: {{network}}
                {{network}}-opts:
                  headers: {{headers}}
              - name: healthy
                type: vless
                server: healthy.example.com
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
            """;

        var uri = Assert.Single(ClashYamlParser.ParseProxiesToUris(yaml));

        Assert.EndsWith("#healthy", uri);
    }

    [Theory]
    [InlineData("{X-Count: 3, X-Unused: null}", "3")]
    [InlineData("null", null)]
    public void ParseBody_ClashVlessHeaders_PreservesScalarsAndOmitsNulls(string headers, string? count)
    {
        var yaml = $$"""
            proxies:
              - name: scalar-headers
                type: vless
                server: example.invalid
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
                network: ws
                ws-opts:
                  headers: {{headers}}
            """;

        var row = Assert.Single(SubscriptionFetcher.ParseBody(yaml));

        Assert.False(row.Transport.Headers.ContainsKey("X-Unused"));
        Assert.Equal(count, row.Transport.Headers.GetValueOrDefault("X-Count"));
    }

    [Fact]
    public void ParseProxiesToUris_EmptyOrMalformed_ReturnsEmptyNeverThrows()
    {
        Assert.Empty(ClashYamlParser.ParseProxiesToUris(""));
        Assert.Empty(ClashYamlParser.ParseProxiesToUris("not: valid\n  - broken: ["));
        Assert.Empty(ClashYamlParser.ParseProxiesToUris("proxies: []"));
    }

    [Fact]
    public void ParseProxiesToUris_OversizedBody_ReturnsEmpty()
    {
        var huge = "proxies:\n" + new string('x', 8 * 1024 * 1024 + 16);
        Assert.Empty(ClashYamlParser.ParseProxiesToUris(huge));
    }

    [Fact]
    public void ParseBody_ClashYaml_SsPasswordWithBase64UrlChars_RoundTrips()
    {
        const string ssYaml = @"
proxies:
  - name: ""SS-special""
    type: ss
    server: ss2.example.com
    port: 8388
    cipher: aes-256-gcm
    password: ""secret~?>>""
";
        var entries = SubscriptionFetcher.ParseBody(ssYaml);
        var ss = Assert.Single(entries, e => e.Protocol == "shadowsocks");
        Assert.Equal("ss2.example.com", ss.Server);
        Assert.Equal(8388, ss.Port);
        Assert.Equal("aes-256-gcm", ss.Method);
        Assert.Equal("secret~?>>", ss.Password);
    }
}
