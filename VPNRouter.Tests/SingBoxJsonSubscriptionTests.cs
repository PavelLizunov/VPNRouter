using System.Text;
using System.Text.Json;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

[Collection("SingBoxFeaturesSerial")]
public sealed class SingBoxJsonSubscriptionTests : IDisposable
{
    private const string Uuid1 = "00000000-0000-4000-8000-000000000001";
    private const string FakePbk = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private const string Selector = "{\"type\":\"selector\",\"tag\":\"proxy\",\"outbounds\":[\"a\",\"b\"]}";
    private const string Direct = "{\"type\":\"direct\",\"tag\":\"direct\"}";
    private const string Block = "{\"type\":\"block\",\"tag\":\"block\"}";

    public SingBoxJsonSubscriptionTests() => SingBoxFeatures.OverrideXhttp = false;

    public void Dispose() => SingBoxFeatures.ResetForTests();

    private static string Config(params string[] outbounds) =>
        "{\"log\":{\"level\":\"info\"},\"outbounds\":[" + string.Join(",", outbounds) +
        "],\"route\":{\"final\":\"proxy\"}}";

    private static string Hy2(string tag = "Node HY2 ~probe", string server = "203.0.113.10", string port = "8444",
        string password = "test-password-1", string extra = "") =>
        "{\"type\":\"hysteria2\",\"tag\":\"" + tag + "\",\"server\":\"" + server + "\",\"server_port\":" + port +
        ",\"password\":\"" + password + "\",\"obfs\":{\"type\":\"salamander\",\"password\":\"test-obfs-1\"}," +
        "\"tls\":{\"enabled\":true,\"alpn\":[\"h3\"],\"insecure\":false}" + extra + "}";

    private static string VlessReality(string tag = "Node VLESS ~probe", string server = "203.0.113.11",
        string port = "443", string uuid = Uuid1, string transport = "") =>
        "{\"type\":\"vless\",\"tag\":\"" + tag + "\",\"server\":\"" + server + "\",\"server_port\":" + port +
        ",\"uuid\":\"" + uuid + "\",\"flow\":\"xtls-rprx-vision\",\"packet_encoding\":\"xudp\"," +
        "\"tls\":{\"enabled\":true,\"server_name\":\"reality.example.com\"," +
        "\"utls\":{\"enabled\":true,\"fingerprint\":\"chrome\"}," +
        "\"reality\":{\"enabled\":true,\"public_key\":\"" + FakePbk + "\",\"short_id\":\"0123abcd\"}}" +
        (transport.Length == 0 ? string.Empty : ",\"transport\":" + transport) + "}";

    [Fact]
    public void ParseBody_RawSingBoxJson_MapsVlessRealityAndHysteria2()
    {
        var body = Config(Selector, Hy2(), VlessReality(), Direct, Block);

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Equal(2, result.Count);

        var hy2 = Assert.Single(result, e => e.Protocol == "hysteria2");
        Assert.Equal("Node HY2 ~probe", hy2.Name);
        Assert.Equal("203.0.113.10", hy2.Server);
        Assert.Equal(8444, hy2.Port);
        Assert.Equal("test-password-1", hy2.Password);
        Assert.Equal("salamander", hy2.ObfsType);
        Assert.Equal("test-obfs-1", hy2.ObfsPassword);
        Assert.Equal("203.0.113.10", hy2.Tls.ServerName);
        Assert.False(hy2.Tls.Insecure);

        var vless = Assert.Single(result, e => e.Protocol == "vless");
        Assert.Equal("Node VLESS ~probe", vless.Name);
        Assert.Equal("203.0.113.11", vless.Server);
        Assert.Equal(443, vless.Port);
        Assert.Equal(Uuid1, vless.Uuid);
        Assert.Equal("xtls-rprx-vision", vless.Flow);
        Assert.Equal("reality", vless.Security);
        Assert.True(vless.Reality.Enabled);
        Assert.Equal("reality.example.com", vless.Reality.ServerName);
        Assert.Equal("chrome", vless.Reality.Fingerprint);
        Assert.Equal(FakePbk, vless.Reality.PublicKey);
        Assert.Equal("0123abcd", vless.Reality.ShortId);
        Assert.Equal("tcp", vless.Transport.Type);
    }

    [Fact]
    public void ParseBody_VlessWsPinnedTlsIsNotReplacedWithInsecureTls()
    {
        var pinned = "{\"type\":\"vless\",\"tag\":\"pinned\",\"server\":\"203.0.113.40\",\"server_port\":443," +
            "\"uuid\":\"" + Uuid1 + "\",\"transport\":{\"type\":\"ws\"}," +
            "\"tls\":{\"enabled\":true,\"insecure\":true,\"certificate_public_key_sha256\":[\"fixture-pin\"]}}";

        Assert.Equal("kept", Assert.Single(SubscriptionFetcher.ParseBody(Config(pinned, VlessReality("kept")))).Name);
    }

    [Fact]
    public void ParseBody_MissingOrInvalidFields_SkipOnlyThoseOutbounds()
    {
        var body = Config(
            "{\"type\":\"vless\",\"tag\":\"no-uuid\",\"server\":\"203.0.113.60\",\"server_port\":443}",
            "{\"type\":\"vless\",\"tag\":\"no-server\",\"server_port\":443,\"uuid\":\"" + Uuid1 + "\"}",
            "{\"type\":\"hysteria2\",\"tag\":\"no-password\",\"server\":\"203.0.113.61\",\"server_port\":443}",
            "{\"type\":\"shadowsocks\",\"tag\":\"no-method\",\"server\":\"203.0.113.62\",\"server_port\":443,\"password\":\"x\"}",
            Hy2("port-zero", "203.0.113.63", "0"),
            Hy2("port-huge", "203.0.113.64", "70000"),
            Hy2("port-text", "203.0.113.65", "\"abc\""),
            "{\"type\":\"hysteria2\",\"tag\":\"no-port\",\"server\":\"203.0.113.66\",\"password\":\"x\"}",
            "42",
            "{\"tag\":\"no-type\"}",
            Hy2("kept", "203.0.113.67"));

        var e = Assert.Single(SubscriptionFetcher.ParseBody(body));

        Assert.Equal("kept", e.Name);
    }
}
