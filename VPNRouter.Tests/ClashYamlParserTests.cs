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
    }

    [Fact]
    public void ParseBody_ClashYaml_PreservesEarlyDataOnChainedWsExit()
    {
        const string yaml = """
            proxies:
              - name: upstream
                type: vless
                server: upstream.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
                tls: true
              - name: exit
                type: vless
                server: exit.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeef
                network: ws
                tls: true
                dialer-proxy: upstream
                ws-opts:
                  path: /ws
                  max-early-data: 2048
                  early-data-header-name: Sec-WebSocket-Protocol
            """;
        var entries = SubscriptionFetcher.ParseBody(yaml);
        var upstream = Assert.Single(entries, entry => entry.Name == "upstream");
        var exit = Assert.Single(entries, entry => entry.Name == "exit");

        Assert.NotEmpty(upstream.OutboundId);
        Assert.Equal(upstream.OutboundId, exit.DetourVia);
        Assert.Equal("/ws", exit.Transport.Path);
        Assert.Equal(2048u, exit.Transport.MaxEarlyData);
        Assert.Equal("Sec-WebSocket-Protocol", exit.Transport.EarlyDataHeaderName);
    }

    [Theory]
    [InlineData("true", "httpupgrade")]
    [InlineData("false", "ws")]
    public void ParseBody_ClashHttpUpgradeFlagKeepsTheRequiredDetour(string flag, string expectedTransport)
    {
        var body = $$"""
            proxies:
              - name: hop
                type: vless
                server: hop.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
                tls: true
              - name: exit
                type: vless
                server: exit.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeef
                network: ws
                tls: true
                dialer-proxy: hop
                ws-opts: {path: /upgrade, v2ray-http-upgrade: {{flag}}}
            """;

        var rows = SubscriptionFetcher.ParseBody(body);
        var hop = Assert.Single(rows, row => row.Name == "hop");
        var exit = Assert.Single(rows, row => row.Name == "exit");
        Assert.NotEmpty(hop.OutboundId);
        Assert.Equal(hop.OutboundId, exit.DetourVia);
        Assert.Equal(expectedTransport, exit.Transport.Type);
    }

    [Theory]
    [InlineData("v2ray-http-upgrade: true, v2ray-http-upgrade-fast-open: true", "VLESS HTTPUpgrade fast open")]
    [InlineData("v2ray-http-upgrade: true, max-early-data: 2048", "VLESS HTTPUpgrade Early Data")]
    [InlineData("v2ray-http-upgrade: true, path: '/upgrade?ed=2048'", "VLESS HTTPUpgrade Early Data")]
    [InlineData("v2ray-http-upgrade: wrong", "VLESS HTTPUpgrade options")]
    [InlineData("v2ray-http-upgrade: true, V2RAY-HTTP-UPGRADE: false", "VLESS HTTPUpgrade options")]
    [InlineData("V2RAY-HTTP-UPGRADE: false, v2ray-http-upgrade: true", "VLESS HTTPUpgrade options")]
    public void ParseBody_UnrepresentableClashHttpUpgradeDoesNotBecomeWebSocket(string options, string rejection)
    {
        var body = $$"""
            proxies:
              - name: upgrade
                type: vless
                server: edge.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
                network: ws
                tls: true
                ws-opts: { {{options}} }
              - name: ordinary
                type: vless
                server: other.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeef
            """;

        var links = ClashYamlParser.ParseProxiesToUris(body, out var skippedChains, out var rejectedOption);

        Assert.Equal(rejection, rejectedOption);
        Assert.False(skippedChains);
        Assert.Equal("ordinary", ServerUriParser.Parse(Assert.Single(links)).Name);
    }

    [Fact]
    public void ParseBody_ClashYaml_RejectsUnresolvedNestedWsMerge()
    {
        const string yaml = """
            proxies:
              - name: needs-auth
                type: vless
                server: edge.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
                tls: true
                network: ws
                ws-opts: {<<: {headers: {Authorization: fixture}}}
              - name: ordinary
                type: vless
                server: other.example
                port: 443
                uuid: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
            """;

        Assert.Equal("ordinary", Assert.Single(SubscriptionFetcher.ParseBody(yaml)).Name);
    }

    [Fact]
    public void ParseBody_ClashShadowsocks_MapsPluginAndKeepsLegacyUotDefault()
    {
        const string yaml = """
            proxies:
              - name: ss-fixture
                type: ss
                server: edge.example
                port: 443
                cipher: aes-128-gcm
                password: fixture
                udp-over-tcp: true
                plugin: v2ray-plugin
                plugin-opts:
                  mode: websocket
                  host: cdn.example
                  path: "/path;other=x"
                  tls: true
                  mux: false
            """;

        var row = Assert.Single(SubscriptionFetcher.ParseBody(yaml));
        Assert.Equal("v2ray-plugin", row.Plugin);
        Assert.Equal(@"mode=websocket;host=cdn.example;path=/path\;other\=x;tls;mux=0", row.PluginOpts);
        Assert.Equal((byte)1, row.ShadowsocksUotVersion);
        Assert.Empty(SubscriptionFetcher.ParseBody(yaml.Replace("mux: false", "headers: {Origin: fixture}")));
    }

    [Fact]
    public void ParseBody_ClashYaml_KeepsHysteria2PortRangesWithoutScalarPort()
    {
        const string yaml = """
            proxies:
              - name: hopping
                type: hysteria2
                server: edge.example
                ports: 8443,20000-20002
                password: fixture
                up: 1 Gbps
                down: 80 Mbps
            """;

        var entry = Assert.Single(SubscriptionFetcher.ParseBody(yaml));
        Assert.Equal(8443, entry.Port);
        Assert.Equal("8443:8443,20000:20002", entry.HysteriaPortRanges);
        Assert.Equal(1000, entry.HysteriaUpMbps);
        Assert.Equal(80, entry.HysteriaDownMbps);
    }

    [Fact]
    public void ParseBody_ClashYaml_DoesNotImportPinnedHysteria2AsUnpinned()
    {
        const string yaml = """
            proxies:
              - name: pinned
                type: hysteria2
                server: edge.example
                port: 443
                password: fixture
                fingerprint: fixture-pin
                skip-cert-verify: true
              - name: unpinned
                type: hysteria2
                server: other.example
                port: 443
                password: fixture
            """;
        Assert.Equal("unpinned", Assert.Single(SubscriptionFetcher.ParseBody(yaml)).Name);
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
