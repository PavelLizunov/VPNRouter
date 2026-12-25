using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class ConfigGeneratorStrictDnsOverrideTests
{
    private static AppSettings Settings(bool strictDns, string routingMode = "split", string appsMode = "include") => new()
    {
        App = new AppConfig { LogLevel = "info", StrictDns = strictDns, RoutingMode = routingMode, RoutingAppsMode = appsMode },
        Tun = new TunSettings(),
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
        SingBox = new SingBoxSettings(),
        Vless = new VlessConfig
        {
            Servers =
            [
                new()
                {
                    Name = "main", Server = "1.2.3.4", Port = 443, Uuid = "test-uuid",
                    Security = "reality", Reality = new VlessRealityConfig { PublicKey = "k", ShortId = "ab" }
                }
            ]
        }
    };

    private static Profile Profile() => new()
    {
        Name = "T",
        Processes = [new() { Name = "Discord.exe", ScanPatterns = ["Discord.exe"] }]
    };

    [Theory]
    [InlineData(true, "split", "include", null, "vpn-dns")]
    [InlineData(true, "split", "include", false, "local-dns")]
    [InlineData(false, "split", "include", true, "vpn-dns")]
    [InlineData(true, "full", "include", false, "vpn-dns")]
    [InlineData(true, "split", "exclude", false, "vpn-dns")]
    public void StrictDnsOverride_ResolvesExpectedFinalDns(
        bool strictDns, string routingMode, string appsMode, bool? strictDnsOverride, string expectedFinal)
    {
        var config = ConfigGenerator.Generate(
            Profile(), ["Discord.exe"], Settings(strictDns, routingMode, appsMode), strictDnsOverride: strictDnsOverride);
        Assert.Equal(expectedFinal, config.Dns.Final);
    }
}
