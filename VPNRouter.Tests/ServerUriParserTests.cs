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
    public void Shadowsocks_Base64Userinfo_DecodesAndParses()
    {
        var ui = System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("aes-256-gcm:secretpw"));
        var uri = "ss://" + ui + "@host:8388#ss-legacy";
        var e = VPNRouter.Core.Services.ServerUriParser.Parse(uri);
        Assert.Equal("aes-256-gcm", e.Method);
        Assert.Equal("secretpw", e.Password);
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
}
