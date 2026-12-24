using System.Text.Json;
using System.Text.Json.Nodes;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class LocalDnsSettingsTests
{
    private static AppSettings CreateSettings(string localDns) => new()
    {
        App = new AppConfig { LogLevel = "info", RoutingMode = "split" },
        Tun = new TunSettings(),
        Dns = new DnsSettings
        {
            VpnDns = "https://1.1.1.1/dns-query",
            LocalDns = localDns,
        },
        SingBox = new SingBoxSettings(),
        Vless = new VlessConfig
        {
            Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Name = "main",
                    Server = "198.51.100.1",
                    Port = 443,
                    Uuid = "00000000-0000-0000-0000-000000000001",
                    Flow = "xtls-rprx-vision",
                    Security = "reality",
                    Reality = new VlessRealityConfig
                    {
                        Enabled = true,
                        ServerName = "www.apple.com",
                        Fingerprint = "chrome",
                        PublicKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                        ShortId = "0123456789abcdef",
                    },
                },
            },
        },
    };

    private static Profile SplitProfile() => new()
    {
        Name = "Split",
        DnsMode = "vpn_only",
    };

    [Theory]
    [InlineData("ftp://77.88.8.8")]
    [InlineData("not a valid host")]
    [InlineData("77.88.8.8:0")]
    [InlineData("77.88.8.8:99999")]
    [InlineData("https://77.88.8.8:0/dns-query")]
    [InlineData("https://192.168.1/dns-query")]
    [InlineData("tls://010.0.0.1")]
    [InlineData("udp://53")]
    [InlineData("https://user:pass@77.88.8.8/dns-query")]
    [InlineData("https://77.88.8.8/dns query")]
    [InlineData("tls://77.88.8.8:0")]
    [InlineData("udp://77.88.8.8:0")]
    [InlineData("192.168.1")]
    [InlineData("192.168.1:5353")]
    [InlineData("53")]
    [InlineData("192.168.1.999")]
    [InlineData("8.8.8.8.8")]
    [InlineData("systm")]
    [InlineData("dhcp")]
    [InlineData("[127.0.0.1]:53")]
    [InlineData("https://[127.0.0.1]/dns-query")]
    [InlineData("2a02:6b8::feed:ff%eth0")]
    [InlineData(":53")]
    [InlineData("[::1]:0")]
    public void InvalidLocalDnsValue_FallsBackSafelyToEncryptedDefault(string value)
    {
        var config = ConfigGenerator.Generate(SplitProfile(), new[] { "Discord.exe" }, CreateSettings(value));

        var local = Assert.Single(config.Dns.Servers, s => s.Tag == "local-dns");
        Assert.Equal("https", local.Type);
        Assert.Equal("8.8.8.8", local.Server);
        Assert.Equal("/dns-query", local.Path);
        Assert.Equal("dns-direct", local.Detour);
        Assert.Null(local.DomainResolver);
        Assert.DoesNotContain(config.Dns.Servers, s => s.Tag == ConfigGenerator.LocalBootstrapDnsTag);
    }
}
