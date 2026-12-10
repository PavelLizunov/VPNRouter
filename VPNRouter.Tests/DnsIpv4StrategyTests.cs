using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class DnsIpv4StrategyTests
{
    private static AppSettings Make(bool ipv6Tun, bool forceIpv4)
        => new()
        {
            App = new AppConfig
            {
                LogLevel = "info", RoutingMode = "split", ForceIpv4Only = forceIpv4, BypassRussianTraffic = false,
            },
            Tun = new TunSettings { Ipv6Enabled = ipv6Tun },
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings(),
            Vless = new VlessConfig
            {
                Servers = new List<VlessServerEntry>
                {
                    new()
                    {
                        Name = "m", Server = "192.0.2.4", Port = 443, Uuid = "fixture", Security = "none"
                    }
                }
            }
        };

    private static SingBoxConfig Gen(AppSettings s)
        => ConfigGenerator.Generate(
            new Profile { Name = "P", Processes = new List<ProcessRule>() },
            Array.Empty<string>(), s);

    [Fact]
    public void Ipv6DisabledTun_ForcesIpv4Only_EvenWhenForceIpv4OnlyOff()
    {
        var cfg = Gen(Make(ipv6Tun: false, forceIpv4: false));
        Assert.Equal("ipv4_only", cfg.Dns.Strategy);
        Assert.Single(Assert.Single(cfg.Inbounds).Address);
    }

    [Fact]
    public void ForceIpv4Only_AlwaysIpv4Only_RegardlessOfTun()
    {
        var cfg = Gen(Make(ipv6Tun: true, forceIpv4: true));
        Assert.Equal("ipv4_only", cfg.Dns.Strategy);
        Assert.Single(Assert.Single(cfg.Inbounds).Address);
    }

    [Fact]
    public void DualStackGeneration_ProducesValidTunAndDns()
    {
        var settings = Make(ipv6Tun: true, forceIpv4: false);
        var cfg = Gen(settings);
        var tun = Assert.Single(cfg.Inbounds);
        Assert.Equal(2, tun.Address.Count);
        Assert.Contains(settings.Tun.Ipv4Address, tun.Address);
        var ipv6 = Assert.Single(tun.Address, address => address.Contains(':'));
        var parts = ipv6.Split('/');
        Assert.Equal(AddressFamily.InterNetworkV6, IPAddress.Parse(parts[0]).AddressFamily);
        Assert.InRange(int.Parse(parts[1]), 1, 126);
        Assert.Contains(cfg.Route.Rules, rule => rule.Network == "icmp" && rule.IpCidr?.Contains(ipv6) == true);
        Assert.Equal("prefer_ipv4", cfg.Dns.Strategy);
        var result = LeakProtection.ValidateConfig(cfg, settings);
        Assert.True(result.IsValid, string.Join(", ", result.Errors));
    }

    [Theory]
    [InlineData("2001:db8::1/129", 1420)]
    [InlineData("::ffff:192.0.2.1/126", 1420)]
    [InlineData("::/126", 1420)]
    [InlineData("2001:db8::1/126", 1279)]
    public void DualStackValidation_RejectsInvalidAddressOrMtu(string ipv6, int mtu)
    {
        var cfg = Gen(Make(ipv6Tun: true, forceIpv4: false));
        var tun = Assert.Single(cfg.Inbounds);
        tun.Address[1] = ipv6;
        tun.Mtu = mtu;
        Assert.Contains(LeakProtection.ValidateConfig(cfg).Errors, error => error.Contains("dual-stack TUN"));
    }

    [Theory]
    [InlineData("ipv4_only", "ipv4_only", 1)]
    [InlineData("prefer_ipv4", "prefer_ipv4", 2)]
    [InlineData("prefer_ipv6", "prefer_ipv6", 2)]
    [InlineData("invalid", "ipv4_only", 1)]
    public void AndroidDnsPreference_ReachesSerializedGeneratedConfig(string preference, string strategy, int addressCount)
    {
        var settings = Make(ipv6Tun: false, forceIpv4: true);
        AndroidDnsPreference.Apply(settings, preference);
        var cfg = Gen(settings);
        using var json = JsonDocument.Parse(ConfigGenerator.Serialize(cfg));
        Assert.Equal(strategy, json.RootElement.GetProperty("dns").GetProperty("strategy").GetString());
        Assert.Equal(addressCount, json.RootElement.GetProperty("inbounds")[0].GetProperty("address").GetArrayLength());
        Assert.True(LeakProtection.ValidateConfig(cfg, settings).IsValid);
    }

    [Fact]
    public void AndroidDnsPreference_LeavesCustomTunAddressesInTheProfile()
    {
        var settings = Make(ipv6Tun: false, forceIpv4: true);
        settings.App.ConfigMode = "custom";
        AndroidDnsPreference.Apply(settings, "prefer_ipv6");
        Assert.False(settings.Tun.Ipv6Enabled);
        Assert.False(settings.App.ForceIpv4Only);
    }
}
