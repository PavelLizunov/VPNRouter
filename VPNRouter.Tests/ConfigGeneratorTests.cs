using System.Text.Json;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class ConfigGeneratorTests
{
    [Theory]
    [InlineData("172.19.0.1/30", "full", "custom_first")]
    [InlineData("10.77.0.1/30", "split", "toggles_first")]
    public void TunPeerIcmp_CannotReachPrivateDirectRoute(string address, string mode, string priority)
    {
        var settings = CreateSettings();
        settings.Tun.Ipv4Address = address;
        settings.App.RoutingMode = mode;
        settings.App.CustomRulesPriority = priority;
        settings.App.CustomRules = [new CustomRule { Type = "domain", Value = "example.org", Action = "direct" }];
        var config = ConfigGenerator.Generate(CreateProfile(), ["browser"], settings);
        var rules = config.Route.Rules;
        var guard = Assert.Single(rules, r => r.Network == "icmp" && r.Action == "reject");
        Assert.Equal(new[] { address }, guard.IpCidr);
        Assert.True(guard.IsInfrastructure);
        Assert.Null(guard.Outbound);
        Assert.True(rules.IndexOf(guard) < rules.FindIndex(r => r.IpIsPrivate == true));
        Assert.True(rules.IndexOf(guard) < rules.FindIndex(r => r.ProcessName?.Contains("browser") == true || r.Domain?.Contains("example.org") == true));
        Assert.Contains(rules, r => r.Action == "hijack-dns" && r.Network == null);
        var json = ConfigGenerator.Serialize(config);
        Assert.Contains("\"network\": \"icmp\"", json);
    }

    private static AppSettings CreateSettings(int serverCount = 1)
    {
        var settings = new AppSettings
        {
            App = new AppConfig { LogLevel = "info", BypassRussianTraffic = false },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings(),
            Vless = new VlessConfig()
        };

        if (serverCount == 1)
        {
            settings.Vless.Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Name = "main",
                    Server = "1.2.3.4",
                    Port = 443,
                    Uuid = "test-uuid",
                    Flow = "xtls-rprx-vision",
                    Security = "reality",
                    Reality = new VlessRealityConfig
                    {
                        PublicKey = "testkey",
                        ShortId = "abcd"
                    }
                }
            };
        }
        else
        {
            settings.Vless.Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Name = "main",
                    Server = "1.2.3.4",
                    Port = 443,
                    Uuid = "uuid-1",
                    Security = "reality",
                    Reality = new VlessRealityConfig { PublicKey = "key1", ShortId = "aa" }
                },
                new()
                {
                    Name = "backup",
                    Server = "5.6.7.8",
                    Port = 443,
                    Uuid = "uuid-2",
                    Security = "reality",
                    Reality = new VlessRealityConfig { PublicKey = "key2", ShortId = "bb" }
                }
            };
        }

        return settings;
    }

    private static Profile CreateProfile(string dnsMode = "vpn_only")
    {
        return new Profile
        {
            Name = "TestProfile",
            DnsMode = dnsMode,
            Processes = new List<ProcessRule>
            {
                new() { Name = "Discord.exe", ScanPatterns = new[] { "Discord.exe" } },
                new() { Name = "firefox.exe", ScanPatterns = new[] { "firefox.exe" } }
            }
        };
    }

    [Fact]
    public void SingleServer_ProxyOutboundIsVless()
    {
        var settings = CreateSettings(serverCount: 1);
        var profile = CreateProfile();
        var processes = new[] { "Discord.exe", "firefox.exe" };

        var config = ConfigGenerator.Generate(profile, processes, settings);

        var proxy = config.Outbounds.First(o => o.Tag == "proxy");
        Assert.Equal("vless", proxy.Type);
        Assert.Equal("1.2.3.4", proxy.Server);
    }

    [Fact]
    public void FullTunnel_BypassRuAndBlockAds_PreservesSniffPrefix()
    {
        var settings = CreateSettings();
        settings.App.RoutingMode = "full";
        settings.App.BypassRussianTraffic = true;
        settings.App.BlockAds = true;

        RuleSetSamples.WithBuiltInGeoFiles(() =>
        {
            var profile = CreateProfile();
            var processes = new[] { "Discord.exe", "firefox.exe" };

            var config = ConfigGenerator.Generate(profile, processes, settings, null, null, (_, name) => name,
                checkGeoContents: RuleSetSamples.CheckFixtureContentsAsync);

            var rules = config.Route.Rules;
            Assert.True(rules.Count >= 5, $"expected ≥5 rules, got {rules.Count}");
            Assert.Equal("sniff", rules[0].Action);
            Assert.Equal("hijack-dns", rules[1].Action);
            Assert.Equal("icmp", rules[2].Network);
            Assert.True(rules[3].IpIsPrivate);

            var tail = rules.Skip(4).ToList();
            Assert.Contains(tail, r =>
                r.RuleSet != null
                && r.RuleSet.Contains("vpnrouter-geosite-ru")
                && r.Action == "route"
                && r.Outbound == "direct");
            Assert.Contains(tail, r =>
                r.RuleSet != null
                && r.RuleSet.Contains("vpnrouter-adblock")
                && r.Action == "reject");
            Assert.Equal("proxy", config.Route.Final);

            var geoDnsRule = config.Dns.Rules.Single(r =>
                r.RuleSet?.Contains("vpnrouter-geosite-ru") == true);
            Assert.Equal("local-dns", geoDnsRule.Server);
            Assert.Equal("dns-direct", config.Dns.Servers.Single(s => s.Tag == "local-dns").Detour);
            Assert.DoesNotContain(config.Dns.Servers, s => s.Tag == "vpnrouter-dns-ru");
        });
    }

    [Fact]
    public void DnsServers_DefaultsEncryptDirectDnsAndTunnelVpnDns()
    {
        var settings = CreateSettings();
        var config = ConfigGenerator.Generate(CreateProfile(), new[] { "Discord.exe" }, settings);

        var local = config.Dns.Servers.Single(s => s.Tag == "local-dns");
        Assert.Equal("https", local.Type);
        Assert.Equal("8.8.8.8", local.Server);
        Assert.Equal("/dns-query", local.Path);
        Assert.Equal("dns-direct", local.Detour);

        var vpn = config.Dns.Servers.Single(s => s.Tag == "vpn-dns");
        Assert.Equal("https", vpn.Type);
        Assert.Equal("proxy", vpn.Detour);
        Assert.DoesNotContain(config.Dns.Servers, s => s.Type == "udp" && s.Detour == "dns-direct");
    }

    [Fact]
    public void ProcessNames_PreservesCase()
    {
        var settings = CreateSettings();
        var profile = CreateProfile();
        var processes = new[] { "Discord.exe", "Firefox.exe" };

        var config = ConfigGenerator.Generate(profile, processes, settings);

        var routeRule = config.Route.Rules.First(r => r.ProcessName != null);
        Assert.Contains("Discord.exe", routeRule.ProcessName!);
        Assert.Contains("Firefox.exe", routeRule.ProcessName!);
    }

    [Fact]
    public void RouteRules_HijackDnsIsSecond()
    {
        var settings = CreateSettings();
        var profile = CreateProfile();
        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        var secondRule = config.Route.Rules[1];
        Assert.Equal("hijack-dns", secondRule.Action);
        Assert.Equal("dns", secondRule.Protocol);
    }
}
