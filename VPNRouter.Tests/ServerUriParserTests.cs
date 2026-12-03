using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class ServerUriParserTests
{
    [Fact]
    public void Vless_BackwardCompat_ParsesAndKeepsProtocolDefault()
    {
        var uri = "vless://abc-123@1.2.3.4:443?type=tcp&security=reality&sni=example.com&pbk=PUB&sid=ID&flow=xtls-rprx-vision#main";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("vless", e.Protocol);
        Assert.Equal("1.2.3.4", e.Server);
        Assert.Equal(443, e.Port);
        Assert.Equal("abc-123", e.Uuid);
        Assert.Equal("xtls-rprx-vision", e.Flow);
        Assert.Equal("PUB", e.Reality.PublicKey);
    }

    [Fact]
    public void Hysteria2_Plain_ParsesCorrectly()
    {
        var uri = "hysteria2://mypass@example.com:9443/?sni=example.com&insecure=0#main";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("hysteria2", e.Protocol);
        Assert.Equal("example.com", e.Server);
        Assert.Equal(9443, e.Port);
        Assert.Equal("mypass", e.Password);
        Assert.Equal("example.com", e.Tls.ServerName);
        Assert.False(e.Tls.Insecure);
        Assert.Equal(string.Empty, e.ObfsType);
    }

    [Fact]
    public void Hysteria2_Salamander_PopulatesObfsFields()
    {
        var uri = "hysteria2://pass@host:443/?sni=foo.com&obfs=salamander&obfs-password=obfspw#hy2";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("hysteria2", e.Protocol);
        Assert.Equal("salamander", e.ObfsType);
        Assert.Equal("obfspw", e.ObfsPassword);
    }

    [Fact]
    public void Hysteria2_Hy2Alias_ParsesAsHysteria2()
    {
        var uri = "hy2://pw@1.2.3.4:443/?sni=x.com&insecure=1#alias";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("hysteria2", e.Protocol);
        Assert.True(e.Tls.Insecure);
    }

    [Theory]
    [InlineData("1 Gbps", 1000)]
    [InlineData("2500 Kbps", 0)]
    [InlineData("2000 Kbps", 2)]
    [InlineData("10 MBps", 80)]
    [InlineData("30", 30)]
    [InlineData("0", 0)]
    public void Hysteria2_BandwidthKeepsExactMegabitsOrIsRejected(string rate, int expected)
    {
        var uri = $"hy2://fixture@edge.example:443?up={Uri.EscapeDataString(rate)}";
        if (expected == 0 && rate != "0")
        {
            var error = Assert.Throws<UnsupportedServerOptionException>(() => ServerUriParser.Parse(uri));
            Assert.Equal("Hysteria2 up bandwidth", error.Option);
            return;
        }
        Assert.Equal(expected, ServerUriParser.Parse(uri).HysteriaUpMbps);
    }

    [Theory]
    [InlineData("edge.example", "edge.example")]
    [InlineData("[2001:db8::5]", "2001:db8::5")]
    public void Hysteria2_PreservesAllAuthorityPorts(string authority, string host)
    {
        var row = ServerUriParser.Parse($"hy2://fixture@{authority}:8443,20000-20002/?sni=tls.example#hopping");

        Assert.Equal(host, row.Server);
        Assert.Equal(8443, row.Port);
        Assert.Equal("8443:8443,20000:20002", row.HysteriaPortRanges);
        Assert.Equal("tls.example", row.Tls.ServerName);
    }

    [Theory]
    [InlineData("8443,")]
    [InlineData("30000-20000")]
    [InlineData("1-65536")]
    [InlineData("0,8443")]
    [InlineData("1-65535,8443")]
    public void Hysteria2_RejectsInvalidRangesWithoutFallingBack(string ports)
    {
        Assert.Throws<UnsupportedServerOptionException>(() => ServerUriParser.Parse($"hy2://fixture@edge.example:{ports}"));
    }

    [Fact]
    public void Hysteria2_RejectsUnmappedHopInterval()
    {
        Assert.Throws<UnsupportedServerOptionException>(() =>
            ServerUriParser.Parse("hy2://fixture@edge.example:8000-8002?hop-interval=2s"));
    }

    [Theory]
    [InlineData("pinSHA256=AAAA&insecure=0")]
    [InlineData("pinSHA256=BBBB&insecure=1")]
    [InlineData("PINSHA256=AAAA&allowInsecure=1")]
    [InlineData("pinSHA256=&insecure=1")]
    [InlineData("pinSHA256&insecure=1")]
    public void Hysteria2_UnsupportedLeafCertificatePinNeverFallsBackToUnpinnedTls(string options)
    {
        var uri = "hysteria2://fixture-password@edge.example:443/?" + options;
        var error = Assert.Throws<UnsupportedServerOptionException>(() => ServerUriParser.Parse(uri));

        Assert.Contains("pinSHA256", error.Message);
        Assert.DoesNotContain("AAAA", error.Message);
        Assert.DoesNotContain("BBBB", error.Message);
        Assert.DoesNotContain("fixture-password", error.Message);
        Assert.Null(ServerUriParser.TryParse(uri));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("plain")]
    public void Hysteria2_ExplicitNoObfuscationNormalizesToPlain(string mode)
    {
        var row = ServerUriParser.Parse($"hy2://fixture@edge.example?obfs={mode}");

        Assert.Equal(443, row.Port);
        Assert.Empty(row.ObfsType);
        Assert.Empty(row.ObfsPassword);
    }

    [Theory]
    [InlineData(":0/?sni=tls.example")]
    [InlineData(":443/?obfs=plain&obfs-password=fixture")]
    [InlineData(":443/?obfs=unknown&obfs-password=fixture")]
    [InlineData(":443/?obfs=salamander")]
    public void Hysteria2_DoesNotSilentlyReplaceExplicitInvalidOptions(string options) =>
        Assert.Throws<FormatException>(() => ServerUriParser.Parse("hy2://fixture@edge.example" + options));

    [Fact]
    public void Tuic_UuidPasswordUserinfo_ParsesBoth()
    {
        var uri = "tuic://u-uid:pass-word@host:443?sni=foo.com&congestion_control=cubic&udp_relay_mode=quic&alpn=h3#tuic";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("tuic", e.Protocol);
        Assert.Equal("u-uid", e.Uuid);
        Assert.Equal("pass-word", e.Password);
        Assert.Equal("cubic", e.CongestionControl);
        Assert.Equal("quic", e.UdpRelayMode);
        Assert.Equal("h3", e.Tls.Alpn);
    }

    [Fact]
    public void Tuic_UuidOnly_AcceptsEmptyPassword()
    {
        var uri = "tuic://just-uuid@host:443#tuic";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("just-uuid", e.Uuid);
        Assert.Equal(string.Empty, e.Password);
    }

    [Fact]
    public void TuicAliasesAreEffectiveAndKeepDistinctRelayVariants()
    {
        const string prefix = "tuic://00000000-0000-4000-8000-000000000001:fixture@host.example:443?";
        var first = prefix + "congestionControl=new_reno&udp-relay-mode=quic#first";
        var alias = prefix + "congestion_control=new_reno&udp_relay_mode=quic#alias";
        var second = prefix + "congestion-control=cubic&udpRelayMode=native#second";
        var rows = SubscriptionFetcher.ParseBody(string.Join('\n', first, alias, second));

        Assert.Equal(new[] { "new_reno", "cubic" }, rows.Select(row => row.CongestionControl));
        Assert.Equal(new[] { "quic", "native" }, rows.Select(row => row.UdpRelayMode));
    }

    [Theory]
    [InlineData("congestionControl=bbr&congestion-control=cubic", "TUIC congestion_control")]
    [InlineData("udp-relay-mode=fixture", "TUIC udp_relay_mode")]
    public void TuicUnsupportedOptionsDoNotFallBackToDefaults(string options, string expected)
    {
        var error = Assert.Throws<UnsupportedServerOptionException>(() =>
            ServerUriParser.Parse("tuic://00000000-0000-4000-8000-000000000001:fixture@host.example:443?" + options));
        Assert.Equal(expected, error.Option);
        Assert.DoesNotContain("fixture", error.Message);
    }

    [Fact]
    public void Shadowsocks_PlainUserinfo_ParsesMethodAndPassword()
    {
        var uri = "ss://2022-blake3-aes-256-gcm:secret-key@host:8388#ss22";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("shadowsocks", e.Protocol);
        Assert.Equal("2022-blake3-aes-256-gcm", e.Method);
        Assert.Equal("secret-key", e.Password);
    }

    [Fact]
    public void Shadowsocks_Base64Userinfo_DecodesAndParses()
    {
        var ui = System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("aes-256-gcm:secretpw"));
        var uri = "ss://" + ui + "@host:8388#ss-legacy";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("aes-256-gcm", e.Method);
        Assert.Equal("secretpw", e.Password);
    }

    [Fact]
    public void Shadowsocks_Base64UrlUserinfo_DecodesAndParses()
    {
        var uri = "ss://YWVzLTI1Ni1nY206cz4-Pz5wP3c@host:8388#ss-b64url";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("shadowsocks", e.Protocol);
        Assert.Equal("aes-256-gcm", e.Method);
        Assert.Equal("s>>?>p?w", e.Password);
    }

    [Fact]
    public void Shadowsocks_ShadowTlsV3Plugin_ParsesPluginAndOpts()
    {
        var uri = "ss://2022-blake3-aes-256-gcm:k@host:443/?plugin=shadow-tls%3Bversion%3D3%3Bpassword%3Dstpw%3Bhost%3Dcdn.example.com#ss-stls";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("shadow-tls", e.Plugin);
        Assert.Equal("version=3;password=stpw;host=cdn.example.com", e.PluginOpts);
    }

    [Fact]
    public void Shadowsocks_SeparatePluginOptionsAndUotSurviveSettingsRoundTrip()
    {
        const string options = "mode=websocket;host=cdn.example;tls;path=/fixture";
        var row = ServerUriParser.Parse("ss://aes-128-gcm:fixture@edge.example:443?plugin=v2ray-plugin&pluginopts=" +
            Uri.EscapeDataString(options) + "&uot=true");
        var settings = new AppSettings().EnsureSane();
        settings.Vless.Servers = [row];
        var yamlRow = Assert.Single(SettingsLoader.Copy(settings).Vless.Servers);
        var json = System.Text.Json.JsonSerializer.Serialize(row, AppJsonContext.Default.VlessServerEntry);
        var jsonRow = Assert.IsType<VlessServerEntry>(System.Text.Json.JsonSerializer.Deserialize(json, AppJsonContext.Default.VlessServerEntry));

        foreach (var restored in new[] { yamlRow, jsonRow })
        {
            Assert.Equal("v2ray-plugin", restored.Plugin);
            Assert.Equal(options, restored.PluginOpts);
            Assert.Equal((byte)2, restored.ShadowsocksUotVersion);
        }
    }

    [Theory]
    [InlineData("pluginopts=path%3D%2Ffixture", "Shadowsocks pluginopts")]
    [InlineData("plugin=v2ray-plugin%3Btls&pluginopts=mux%3D0", "Shadowsocks pluginopts")]
    [InlineData("uot=true&uot_version=3", "Shadowsocks uot_version")]
    [InlineData("uot=false&uot_version=2", "Shadowsocks uot")]
    public void Shadowsocks_UnsupportedOptionsDoNotBecomeADifferentRoute(string query, string option)
    {
        var error = Assert.Throws<UnsupportedServerOptionException>(() =>
            ServerUriParser.Parse($"ss://aes-128-gcm:fixture@edge.example:443?{query}"));
        Assert.Equal(option, error.Option);
    }

    [Fact]
    public void IsSupportedScheme_AcceptsAllSupportedSchemes()
    {
        Assert.True(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme("vless://x"));
        Assert.True(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme("vmess://x"));
        Assert.True(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme("hysteria2://x"));
        Assert.True(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme("hy2://x"));
        Assert.True(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme("tuic://x"));
        Assert.True(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme("ss://x"));
        Assert.False(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme("trojan://x"));
        Assert.False(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme("https://example.com"));
        Assert.False(VPNRouter.Core.Services.ServerUriParser.IsSupportedScheme(""));
    }

    [Fact]
    public void Parse_UnsupportedScheme_Throws()
    {
        Assert.Throws<System.FormatException>(() =>
            VPNRouter.Core.Services.ServerUriParser.Parse("trojan://x@host:443#bad"));
    }

    [Fact]
    public void Parse_UnsupportedSchemeWithCredentials_RedactsCredentialsInExceptionMessage()
    {
        var ex = Assert.Throws<System.FormatException>(() =>
            VPNRouter.Core.Services.ServerUriParser.Parse("trojan://secretuser:secretpass@host.example.com:443#bad"));

        Assert.DoesNotContain("secretuser", ex.Message);
        Assert.DoesNotContain("secretpass", ex.Message);
        Assert.Contains("trojan://host.example.com", ex.Message);
    }

    [Fact]
    public void ParseMultiple_SkipsBadLines_KeepsGoodOnes()
    {
        var blob = string.Join("\n",
            "vless://abc@1.2.3.4:443?security=reality&sni=x.com&pbk=P&sid=I#vl",
            "",
            "hysteria2://pw@host:443/?sni=x.com#hy2",
            "garbage",
            "tuic://u:p@host:443#tuic");
        var list = VPNRouter.Core.Services.ServerUriParser.ParseMultiple(blob);
        Assert.Equal(3, list.Count);
        Assert.Equal("vless",     list[0].Protocol);
        Assert.Equal("hysteria2", list[1].Protocol);
        Assert.Equal("tuic",      list[2].Protocol);
    }

    [Theory]
    [InlineData("vless://00000000-0000-0000-0000-000000000001@[2001:db8::1]:443?security=none#test-ipv6", "2001:db8::1", 443)]
    [InlineData("hysteria2://pw@[2001:db8::2]:8443?sni=example.com#test-hy2", "2001:db8::2", 8443)]
    [InlineData("tuic://00000000-0000-0000-0000-000000000001:pw@[2001:db8::3]:443#test-tuic", "2001:db8::3", 443)]
    public void Parse_IPv6Literal_StripsBracketsAndNormalizesServer(string uri, string expectedHost, int expectedPort)
    {
        var entry = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal(expectedHost, entry.Server);
        Assert.Equal(expectedPort, entry.Port);
        Assert.False(entry.Server.StartsWith('['));
        Assert.False(entry.Server.EndsWith(']'));
    }

    [Theory]
    [InlineData("vless://00000000-0000-0000-0000-000000000001@example.com:0#zero-port", 443)]
    public void Parse_ZeroPort_FallsBackToDefault443(string uri, int expectedPort)
    {
        var entry = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal(expectedPort, entry.Port);
    }

    [Fact]
    public void Parse_OverflowPort_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() =>
            VPNRouter.Core.Services.ServerUriParser.Parse("hysteria2://pw@example.com:70000#overflow-port"));
    }
}
