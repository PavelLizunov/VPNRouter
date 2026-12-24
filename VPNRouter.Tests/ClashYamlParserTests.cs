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
}
