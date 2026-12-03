#nullable enable

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class VlessDeepVerifierTests
{
    internal static VlessServerEntry CleanVlessEntry() => new()
    {
        Name = "test-server",
        Protocol = "vless",
        Server = "example.com",
        Port = 443,
        Uuid = "abcd1234-5678-90ab-cdef-1234567890ab",
        Flow = "xtls-rprx-vision",
        Reality = new VlessRealityConfig
        {
            Enabled = true,
            ServerName = "yahoo.com",
            Fingerprint = "chrome",
            PublicKey = "vJgL_realPubkey_definitelyNotPlaceholder_xY9q",
            ShortId = "deadbeef",
        },
    };

    [Theory]
    [InlineData(1, 1500)]
    [InlineData(5, 2700)]
    [InlineData(8, 3600)]
    public void EffectiveSocksBindWait_ScalesWithConcurrency(int concurrency, int expectedMs)
    {
        var v = new VlessDeepVerifier(Serilog.Log.Logger) { MaxConcurrency = concurrency };
        Assert.Equal(expectedMs, (int)v.EffectiveSocksBindWait.TotalMilliseconds);
    }

    [Fact]
    public void BuildSingleOutboundConfig_HappyPathVless_ProducesValidShape()
    {
        var entry = CleanVlessEntry();
        var json = VlessDeepVerifier.BuildSingleOutboundConfig(entry, new VerificationProxy(10808));

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var inbounds = root.GetProperty("inbounds");
        Assert.Equal(1, inbounds.GetArrayLength());
        var socksIn = inbounds[0];
        Assert.Equal("http", socksIn.GetProperty("type").GetString());
        Assert.Equal("127.0.0.1", socksIn.GetProperty("listen").GetString());
        Assert.Equal(10808, socksIn.GetProperty("listen_port").GetInt32());

        var outbounds = root.GetProperty("outbounds");
        Assert.Equal(2, outbounds.GetArrayLength());
        Assert.Equal("vless", outbounds[0].GetProperty("type").GetString());
        Assert.Equal("proxy", outbounds[0].GetProperty("tag").GetString());
        Assert.Equal("direct", outbounds[1].GetProperty("type").GetString());
        Assert.Equal("dns-direct-out", outbounds[1].GetProperty("tag").GetString());

        Assert.Equal("proxy", root.GetProperty("route").GetProperty("final").GetString());

        Assert.False(root.TryGetProperty("experimental", out _));
    }

    [Fact]
    public void BuildSingleOutboundConfig_VlessRealityCredentials_FlowDownToProxyOutbound()
    {
        var entry = CleanVlessEntry();
        var json = VlessDeepVerifier.BuildSingleOutboundConfig(entry, new VerificationProxy(10808));

        using var doc = JsonDocument.Parse(json);
        var proxy = doc.RootElement.GetProperty("outbounds")[0];

        Assert.Equal("example.com", proxy.GetProperty("server").GetString());
        Assert.Equal(443, proxy.GetProperty("server_port").GetInt32());
        Assert.Equal("abcd1234-5678-90ab-cdef-1234567890ab", proxy.GetProperty("uuid").GetString());
        Assert.Equal("xtls-rprx-vision", proxy.GetProperty("flow").GetString());

        var reality = proxy.GetProperty("tls").GetProperty("reality");
        Assert.True(reality.GetProperty("enabled").GetBoolean());
        Assert.Equal("vJgL_realPubkey_definitelyNotPlaceholder_xY9q",
            reality.GetProperty("public_key").GetString());
        Assert.Equal("deadbeef", reality.GetProperty("short_id").GetString());

        var utls = proxy.GetProperty("tls").GetProperty("utls");
        Assert.True(utls.GetProperty("enabled").GetBoolean());
        Assert.Equal("chrome", utls.GetProperty("fingerprint").GetString());
    }

    [Fact]
    public void BuildSingleOutboundConfig_Hysteria2Protocol_DispatchesToHysteria2Builder()
    {
        var entry = new VlessServerEntry
        {
            Name = "hy2-test",
            Protocol = "hysteria2",
            Server = "h2.example.com",
            Port = 443,
            Password = "auth-password",
            Tls = new VlessTlsConfig
            {
                Enabled = true,
                ServerName = "h2.example.com",
                Insecure = false,
            },
        };

        var json = VlessDeepVerifier.BuildSingleOutboundConfig(entry, new VerificationProxy(10808));
        using var doc = JsonDocument.Parse(json);
        var proxy = doc.RootElement.GetProperty("outbounds")[0];

        Assert.Equal("hysteria2", proxy.GetProperty("type").GetString());
        Assert.Equal("auth-password", proxy.GetProperty("password").GetString());

        var alpn = proxy.GetProperty("tls").GetProperty("alpn");
        Assert.Equal(1, alpn.GetArrayLength());
        Assert.Equal("h3", alpn[0].GetString());
    }

    [Fact]
    public void BuildHysteria2Outbound_ProbePreservesLiveBandwidthAndObfuscation()
    {
        var original = ServerUriParser.Parse("hy2://fixture@edge.example:8443,20000-20002" +
            "?sni=tls.example&obfs=salamander&obfs-password=fixture&up=30&down=80");
        var settings = new AppSettings();
        settings.Vless.Servers = [original];
        var entry = Assert.Single(SettingsLoader.Copy(settings).Vless.Servers);
        var live = JsonSerializer.SerializeToNode(ConfigGenerator.BuildVlessOutbound(entry, "proxy"),
            AppJsonContext.Default.SingBoxOutbound)!.AsObject();
        var probe = VlessDeepVerifier.BuildHysteria2Outbound(entry);

        Assert.True(live.Remove("domain_resolver"));
        Assert.True(JsonNode.DeepEquals(live, probe));
        Assert.Equal(30, probe["up_mbps"]!.GetValue<int>());
        Assert.Equal(80, probe["down_mbps"]!.GetValue<int>());
        Assert.Equal("salamander", probe["obfs"]!["type"]!.GetValue<string>());
        Assert.Equal(new[] { "8443:8443", "20000:20002" }, probe["server_ports"]!.AsArray().Select(node => node!.GetValue<string>()));
    }

    [Fact]
    public void BuildSingleOutboundConfig_TuicProtocol_DispatchesToTuicBuilder()
    {
        var entry = new VlessServerEntry
        {
            Name = "tuic-test",
            Protocol = "tuic",
            Server = "tuic.example.com",
            Port = 443,
            Uuid = "tuic-uuid-abcd",
            Password = "tuic-password",
            CongestionControl = "new_reno",
            UdpRelayMode = "quic",
            Tls = new VlessTlsConfig { Enabled = true, ServerName = "tls.example.com", Alpn = "h3,spdy/3.1" },
        };

        var json = VlessDeepVerifier.BuildSingleOutboundConfig(entry, new VerificationProxy(10808));
        using var doc = JsonDocument.Parse(json);
        var proxy = doc.RootElement.GetProperty("outbounds")[0];

        Assert.Equal("tuic", proxy.GetProperty("type").GetString());
        Assert.Equal("tuic-uuid-abcd", proxy.GetProperty("uuid").GetString());
        Assert.Equal("tuic-password", proxy.GetProperty("password").GetString());
        Assert.Equal("new_reno", proxy.GetProperty("congestion_control").GetString());
        Assert.Equal("quic", proxy.GetProperty("udp_relay_mode").GetString());
        Assert.Equal("tls.example.com", proxy.GetProperty("tls").GetProperty("server_name").GetString());
        AssertSharedProtocolOutbound(entry, proxy);
    }

    [Fact]
    public void BuildSingleOutboundConfig_ShadowsocksProtocol_DispatchesToShadowsocksBuilder()
    {
        var entry = new VlessServerEntry
        {
            Name = "ss-test",
            Protocol = "shadowsocks",
            Server = "ss.example.com",
            Port = 8388,
            Method = "2022-blake3-aes-256-gcm",
            Password = "ss-password",
            Plugin = "v2ray-plugin",
            PluginOpts = "mode=websocket;host=cdn.example.com;tls",
            ShadowsocksUotVersion = 1,
        };

        var json = VlessDeepVerifier.BuildSingleOutboundConfig(entry, new VerificationProxy(10808));
        using var doc = JsonDocument.Parse(json);
        var proxy = doc.RootElement.GetProperty("outbounds")[0];

        Assert.Equal("shadowsocks", proxy.GetProperty("type").GetString());
        Assert.Equal("2022-blake3-aes-256-gcm", proxy.GetProperty("method").GetString());
        Assert.Equal("ss-password", proxy.GetProperty("password").GetString());
        Assert.Equal(entry.Plugin, proxy.GetProperty("plugin").GetString());
        Assert.Equal(entry.PluginOpts, proxy.GetProperty("plugin_opts").GetString());
        Assert.True(proxy.GetProperty("udp_over_tcp").GetProperty("enabled").GetBoolean());
        Assert.Equal(1, proxy.GetProperty("udp_over_tcp").GetProperty("version").GetInt32());
        AssertSharedProtocolOutbound(entry, proxy);
    }

    private static void AssertSharedProtocolOutbound(VlessServerEntry entry, JsonElement probe)
    {
        var live = JsonSerializer.SerializeToNode(ConfigGenerator.BuildVlessOutbound(entry, "proxy"),
            AppJsonContext.Default.SingBoxOutbound)!.AsObject();
        Assert.True(live.Remove("domain_resolver"));
        Assert.True(JsonNode.DeepEquals(live, JsonNode.Parse(probe.GetRawText())));
    }

    [Fact]
    public void BuildVlessOutbound_TransportWs_AppliesWebsocketShape()
    {
        var entry = CleanVlessEntry();
        entry.Transport = new VlessTransportConfig { Type = "ws", Path = "/vlessws" };

        var outbound = VlessDeepVerifier.BuildVlessOutbound(entry);

        Assert.Equal("vless", outbound["type"]!.GetValue<string>());
        var transport = outbound["transport"] as JsonObject;
        Assert.NotNull(transport);
        Assert.Equal("ws", transport!["type"]!.GetValue<string>());
        Assert.Equal("/vlessws", transport["path"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("type=ws&path=%2Fws&host=cdn.example&ed=2048&eh=X-Early-Data", "ws", "/ws", "cdn.example", 2048u)]
    [InlineData("type=ws&path=%2Fws&ed=0", "ws", "/ws", null, 0u)]
    [InlineData("type=httpupgrade&path=%2Fup&host=cdn.example", "httpupgrade", "/up", "cdn.example", 0u)]
    [InlineData("type=grpc&serviceName=rpc", "grpc", "rpc", null, 0u)]
    public void BuildSingleOutboundConfig_UsesGeneratedVlessTlsAndTransportButIsolatesDns(
        string options, string type, string path, string? host, uint earlyData)
    {
        var entry = VlessUriParser.Parse("vless://00000000-0000-4000-8000-000000000001@edge.example:443" +
            $"?security=tls&sni=tls.example&alpn=h2,http%2F1.1&{options}#fixture");
        var settings = new AppSettings { Vless = new VlessConfig { Servers = [entry], ActiveServer = entry.Name } };
        settings.App.BypassRussianTraffic = false;
        var liveConfig = ConfigGenerator.Generate(new Profile { Name = "Fixture", DnsMode = "vpn_only" }, [], settings);
        var live = JsonNode.Parse(ConfigGenerator.Serialize(liveConfig))!["outbounds"]!.AsArray()
            .Single(row => row?["type"]?.GetValue<string>() == "vless")!.AsObject();
        var config = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(entry, new VerificationProxy(10808),
            outboundInterface: "Ethernet"))!;
        var probe = config["outbounds"]![0]!.AsObject();
        var embedded = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(entry,
            new VerificationProxy(10808), embedded: true))!;

        Assert.Equal("local-dns", live["domain_resolver"]!.GetValue<string>());
        live.Remove("domain_resolver");
        Assert.False(probe.ContainsKey("domain_resolver"));
        Assert.True(JsonNode.DeepEquals(live, probe));
        Assert.True(JsonNode.DeepEquals(probe, embedded["outbounds"]![0]));
        Assert.Equal("Ethernet", config["route"]!["default_interface"]!.GetValue<string>());
        Assert.Equal("dns-google", config["route"]!["default_domain_resolver"]!["server"]!.GetValue<string>());
        Assert.Equal("tls.example", probe["tls"]!["server_name"]!.GetValue<string>());
        var alpn = probe["tls"]!["alpn"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "h2", "http/1.1" }, alpn);

        var transport = probe["transport"]!.AsObject();
        Assert.Equal(type, transport["type"]!.GetValue<string>());
        Assert.Equal(path, transport[type == "grpc" ? "service_name" : "path"]!.GetValue<string>());
        Assert.Equal(host, (type == "httpupgrade" ? transport["host"] : transport["headers"]?["Host"])?.GetValue<string>());
        Assert.Equal(earlyData, transport["max_early_data"]?.GetValue<uint>() ?? 0);
        Assert.Equal(earlyData == 0 ? null : "X-Early-Data", transport["early_data_header_name"]?.GetValue<string>());
        if (earlyData == 0) Assert.False(transport.ContainsKey("max_early_data"));
    }

    [Fact]
    public void BuildVlessOutbound_HttpUpgradeRehomesLegacyHostHeader()
    {
        var entry = CleanVlessEntry();
        entry.Transport = new VlessTransportConfig
        {
            Type = "httpupgrade", Path = "/up",
            Headers = new Dictionary<string, string> { ["host"] = "cdn.example", ["X-Fixture"] = "value" },
        };
        var transport = VlessDeepVerifier.BuildVlessOutbound(entry)["transport"]!;

        Assert.Equal("cdn.example", transport["host"]!.GetValue<string>());
        Assert.Null(transport["headers"]!["host"]);
        Assert.Equal("value", transport["headers"]!["X-Fixture"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(false, "/up?token=%2F&ed=literal")]
    [InlineData(true, "/up?token=%2F")]
    public void StructuredHttpUpgradeSurvivesStorageAndUsesSameTunnelAndProbeOutbound(bool clash, string expectedPath)
    {
        const string json = """
            {"outbounds":[{"type":"vless","tag":"fixture","server":"edge.example","server_port":443,
              "uuid":"00000000-0000-4000-8000-000000000001","tls":{"enabled":true,"server_name":"tls.example"},
              "transport":{"type":"httpupgrade","path":"/up?token=%2F&ed=literal","host":"cdn.example"}}]}
            """;
        const string yaml = """
            proxies:
              - name: fixture
                type: vless
                server: edge.example
                port: 443
                uuid: 00000000-0000-4000-8000-000000000001
                network: ws
                tls: true
                servername: tls.example
                ws-opts:
                  path: /up?token=%2F&ed=0
                  headers: {Host: cdn.example}
                  v2ray-http-upgrade: true
            """;
        var imported = Assert.Single(SubscriptionFetcher.ParseBody(clash ? yaml : json));
        var settings = new AppSettings { Vless = new VlessConfig { Servers = [imported], ActiveServer = imported.Name } };
        settings.App.BypassRussianTraffic = false;
        var reopened = SettingsLoader.Copy(settings);
        var desktop = Assert.Single(reopened.Vless.Servers);
        var embedded = JsonSerializer.Deserialize(JsonSerializer.Serialize(imported, AppJsonContext.Default.VlessServerEntry),
            AppJsonContext.Default.VlessServerEntry)!;

        var liveConfig = ConfigGenerator.Generate(new Profile { Name = "Fixture", DnsMode = "vpn_only" }, [], reopened);
        var live = JsonNode.Parse(ConfigGenerator.Serialize(liveConfig))!["outbounds"]!.AsArray()
            .Single(row => row?["tag"]?.GetValue<string>() == "proxy")!.AsObject();
        var desktopProbe = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(desktop, new VerificationProxy(10808)))!;
        var embeddedProbe = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(embedded,
            new VerificationProxy(10808), embedded: true))!;

        Assert.Equal("local-dns", live["domain_resolver"]!.GetValue<string>());
        live.Remove("domain_resolver");
        Assert.True(JsonNode.DeepEquals(live, desktopProbe["outbounds"]![0]));
        Assert.True(JsonNode.DeepEquals(live, embeddedProbe["outbounds"]![0]));
        var transport = live["transport"]!.AsObject();
        Assert.Equal("httpupgrade", transport["type"]!.GetValue<string>());
        Assert.Equal(expectedPath, transport["path"]!.GetValue<string>());
        Assert.Equal("cdn.example", transport["host"]!.GetValue<string>());
        Assert.Equal("tls.example", live["tls"]!["server_name"]!.GetValue<string>());
        Assert.False(transport.ContainsKey("max_early_data"));
    }

    [Theory]
    [InlineData("off", false, false)]
    [InlineData("standard", true, false)]
    [InlineData("aggressive", true, true)]
    public void BuildEmbeddedConfig_AppliesSameDpiOptionsAsLiveAndroidTransport(
        string mode, bool tlsFragment, bool udpFragment)
    {
        var entry = VlessUriParser.Parse("vless://00000000-0000-4000-8000-000000000001@edge.example:443" +
            "?type=ws&ed=2048&eh=X-Fixture#fixture");
        var live = ConfigGenerator.BuildVlessOutbound(entry, "proxy");
        var baseJson = new JsonObject
        {
            ["outbounds"] = new JsonArray(JsonSerializer.SerializeToNode(live, AppJsonContext.Default.SingBoxOutbound)),
        }.ToJsonString();
        var liveJson = JsonNode.Parse(AndroidDpiBypassInjector.Inject(baseJson, mode))!["outbounds"]![0]!.AsObject();
        liveJson.Remove("domain_resolver");
        var probeConfig = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(entry,
            new VerificationProxy(10808), embedded: true, androidDpiMode: mode))!;
        var probe = probeConfig["outbounds"]![0]!.AsObject();

        Assert.True(JsonNode.DeepEquals(liveJson, probe));
        Assert.Equal(tlsFragment, probe.ContainsKey("tls_fragment"));
        Assert.Equal(udpFragment, probe.ContainsKey("udp_fragment"));
        Assert.Equal("dns-google", probeConfig["route"]!["default_domain_resolver"]!["server"]!.GetValue<string>());
    }

    [Fact]
    public void FindFreePort_ReturnsHighEphemeralPort()
    {
        var port = NetPortUtil.FindFreePort();
        Assert.InRange(port, 1, 65535);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.16.5.42", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("192.168.1.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("1.1.1.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.15.0.1", false)]
    [InlineData("172.32.0.1", false)]
    public void IsPrivateOrLoopback_ClassifiesIpsCorrectly(string ipString, bool expected)
    {
        var ip = IPAddress.Parse(ipString);
        Assert.Equal(expected, DeepVerifyProbe.IsPrivateOrLoopback(ip));
    }
}
