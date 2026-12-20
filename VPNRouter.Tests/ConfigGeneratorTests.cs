using System.Text.Json;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class ConfigGeneratorTests
{
    [Theory]
    [InlineData("none", "tcp", false)]
    [InlineData("none", "ws", false)]
    [InlineData("tls", "tcp", true)]
    [InlineData("reality", "tcp", true)]
    public void VlessSerializesTlsOnlyWhenEnabled(string security, string transport, bool enabled)
    {
        var settings = CreateSettings();
        var server = settings.Vless.Servers.Single();
        server.Security = security;
        server.Flow = string.Empty;
        server.Transport.Type = transport;
        server.Tls.Enabled = security == "tls";

        var config = ConfigGenerator.Generate(CreateProfile(), [], settings);
        using var document = JsonDocument.Parse(ConfigGenerator.Serialize(config));
        var outbound = document.RootElement.GetProperty("outbounds").EnumerateArray()
            .Single(item => item.GetProperty("type").GetString() == "vless");

        Assert.Equal(enabled, outbound.TryGetProperty("tls", out var tls));
        if (enabled)
        {
            Assert.True(tls.GetProperty("enabled").GetBoolean());
            Assert.Equal(security == "reality", tls.TryGetProperty("reality", out _));
        }
    }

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

    [Fact]
    public void LinuxTun_DnsIsOwnedByTheApplication_NotNativeInteractiveHelpers()
    {
        using var scope = SingBoxRuntimePolicy.EnterScope(SingBoxRuntimePolicy.DefaultProduction);
        var config = ConfigGenerator.Generate(CreateProfile(), [], CreateSettings());
        Assert.Equal(OperatingSystem.IsLinux() ? "disabled" : null, config.Inbounds.Single().DnsMode);
        Assert.Contains(config.Route.Rules, rule => rule.Action == "hijack-dns");
        var json = ConfigGenerator.Serialize(config);
        if (OperatingSystem.IsLinux())
            Assert.Contains("\"dns_mode\": \"disabled\"", json);
        else
            Assert.DoesNotContain("\"dns_mode\"", json);
    }

    [Fact]
    public void Tun_NativeDnsIsPreservedOutsideHeadless()
    {
        Assert.Null(SingBoxRuntimePolicy.Current);
        var config = ConfigGenerator.Generate(CreateProfile(), [], CreateSettings());
        Assert.Null(config.Inbounds.Single().DnsMode);
        Assert.DoesNotContain("\"dns_mode\"", ConfigGenerator.Serialize(config));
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

    [Theory]
    [InlineData("full", "include", true)]
    [InlineData("split", "include", true)]
    [InlineData("split", "exclude", true)]
    [InlineData("full", "include", false)]
    [InlineData("split", "include", false)]
    [InlineData("split", "exclude", false)]
    public void GeoBypass_RoutesDomainsAndIpsBeforeAppRules_AndUsesDirectEncryptedDns(
        string routingMode, string appsMode, bool enabled)
    {
        var previousDataDir = AppPaths.DataDir;
        var tempDataDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-generated-geo-dns-{Guid.NewGuid():N}");
        try
        {
            AppPaths.OverrideDataDir(tempDataDir);
            Directory.CreateDirectory(AppPaths.GeoDir);
            File.WriteAllBytes(AppPaths.GeoIpRuPath, RuleSetSamples.GeoIpRule());
            File.WriteAllBytes(AppPaths.GeoSiteRuPath, RuleSetSamples.UpstreamGeositeTldRu());

            var settings = CreateSettings();
            settings.App.BypassRussianTraffic = enabled;
            settings.App.RoutingMode = routingMode;
            settings.App.RoutingAppsMode = appsMode;
            settings.App.RoutingAppsInclude = new List<string> { "firefox.exe" };
            settings.App.RoutingAppsExclude = new List<string> { "firefox.exe" };
            var config = ConfigGenerator.Generate(CreateProfile(), [], settings, null, null, resolveRuleSet: null,
                checkGeoContents: RuleSetSamples.CheckFixtureContentsAsync);
            var serialized = System.Text.Json.Nodes.JsonNode.Parse(ConfigGenerator.Serialize(config))!;
            var routeRules = serialized["route"]!["rules"]!.AsArray();
            var bypassRules = routeRules.Where(r => r?["rule_set"]?.AsArray()
                .Any(tag => tag?.ToString() == "vpnrouter-geosite-ru") == true).ToList();

            Assert.Equal(routingMode == "full" || appsMode == "exclude" ? "proxy" : "direct", config.Route.Final);
            if (routingMode == "split" && appsMode == "include")
            {
                var tunnel = new AcceptedTunnelInfo(settings, ConfigGenerator.Serialize(config), "", null,
                    new Dictionary<string, VlessServerEntry>());
                Assert.Equal(!enabled, tunnel.RoutesOnlyApp("firefox.exe"));
            }
            if (!enabled)
            {
                Assert.Empty(bypassRules);
                Assert.DoesNotContain("vpnrouter-geo", ConfigGenerator.Serialize(config), StringComparison.Ordinal);
                return;
            }

            var routeRule = Assert.Single(bypassRules)!;
            Assert.Equal(new[] { "vpnrouter-geosite-ru", "vpnrouter-geoip-ru" },
                routeRule["rule_set"]!.AsArray().Select(tag => tag!.ToString()));
            Assert.Equal("direct", routeRule["outbound"]!.ToString());
            Assert.Equal("route", routeRule["action"]!.ToString());
            Assert.Equal(4, routeRules.IndexOf(routeRule));
            Assert.Equal("sniff", routeRules[0]!["action"]!.ToString());
            Assert.Equal("hijack-dns", routeRules[1]!["action"]!.ToString());
            Assert.Equal("icmp", routeRules[2]!["network"]!.ToString());
            Assert.Equal("reject", routeRules[2]!["action"]!.ToString());
            Assert.True(routeRules[3]!["ip_is_private"]!.GetValue<bool>());
            Assert.Contains(config.Route.RuleSet!, r => r.Tag == "vpnrouter-geoip-ru");
            if (routingMode == "split")
            {
                var appRule = Assert.Single(config.Route.Rules.Where(r => r.ProcessName?.Contains("firefox.exe") == true
                    && r.Action == "route"));
                Assert.True(config.Route.Rules.IndexOf(appRule) > 4);
                Assert.Equal(appsMode == "exclude" ? "direct" : "proxy", appRule.Outbound);
            }

            var geoRule = config.Dns.Rules.Single(r =>
                r.RuleSet?.Contains("vpnrouter-geosite-ru") == true);
            Assert.Equal("local-dns", geoRule.Server);
            Assert.Equal("dns-direct", config.Dns.Servers.Single(s => s.Tag == "local-dns").Detour);
            Assert.DoesNotContain(config.Dns.Servers, s => s.Tag == "vpnrouter-dns-ru");
        }
        finally
        {
            AppPaths.OverrideDataDir(previousDataDir);
            if (Directory.Exists(tempDataDir))
                Directory.Delete(tempDataDir, recursive: true);
        }
    }

    [Fact]
    public void StrictDnsWithAdBlockAndGeoBypass_RoutesDirectCustomAndRuDnsViaLocalDns()
    {
        var previousDataDir = AppPaths.DataDir;
        var tempDataDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-direct-ru-dns-{Guid.NewGuid():N}");
        try
        {
            AppPaths.OverrideDataDir(tempDataDir);
            Directory.CreateDirectory(AppPaths.GeoDir);
            File.WriteAllBytes(AppPaths.GeoIpRuPath, RuleSetSamples.GeoIpRule());
            File.WriteAllBytes(AppPaths.GeoSiteRuPath, RuleSetSamples.UpstreamGeositeTldRu());

            var adblockPath = Path.Combine(tempDataDir, "adblock_reject.srs");
            File.WriteAllBytes(adblockPath, RuleSetSamples.UpstreamGeositeTldRu());

            var settings = CreateSettings();
            settings.Vless.Servers[0].Security = "none";
            settings.App.RoutingMode = "split";
            settings.App.RoutingAppsMode = "include";
            settings.App.StrictDns = true;
            settings.App.BlockAds = true;
            settings.App.BypassRussianTraffic = true;
            settings.App.CustomRulesPriority = "custom_first";
            settings.App.CustomRules =
            [
                new() { Action = "direct", Type = "process_name", Value = "yandex_browser", Enabled = true },
                new() { Action = "direct", Type = "domain_suffix", Value = "avito.ru, avito.st", Enabled = true },
                new() { Action = "proxy", Type = "process_name", Value = "ChatGPT", Enabled = true },
                new() { Action = "proxy", Type = "domain_suffix", Value = "openai.com", Enabled = true },
            ];

            var config = ConfigGenerator.Generate(
                CreateProfile(),
                ["chrome"],
                settings,
                strictDnsOverride: null,
                isServerAlive: null,
                resolveRuleSet: (_, _) => adblockPath,
                checkGeoContents: RuleSetSamples.CheckFixtureContentsAsync);

            Assert.Equal("vpn-dns", config.Dns.Final);
            Assert.Equal("dns-direct", config.Dns.Servers.Single(s => s.Tag == "local-dns").Detour);
            Assert.Equal("proxy", config.Dns.Servers.Single(s => s.Tag == "vpn-dns").Detour);

            var directProcDns = Assert.Single(config.Dns.Rules, r => r.ProcessName?.Contains("yandex_browser") == true);
            Assert.Equal("local-dns", directProcDns.Server);

            var directDomainDns = Assert.Single(config.Dns.Rules, r => r.DomainSuffix?.Contains("avito.ru") == true);
            Assert.Equal("local-dns", directDomainDns.Server);

            var geoDns = Assert.Single(config.Dns.Rules, r => r.RuleSet?.Contains("vpnrouter-geosite-ru") == true);
            Assert.Equal("local-dns", geoDns.Server);

            var adblockDns = Assert.Single(config.Dns.Rules, r => r.RuleSet?.Contains("vpnrouter-adblock") == true);
            Assert.Equal("reject", adblockDns.Action);
            Assert.True(config.Dns.Rules.IndexOf(directDomainDns) < config.Dns.Rules.IndexOf(adblockDns));
            Assert.True(config.Dns.Rules.IndexOf(geoDns) < config.Dns.Rules.IndexOf(adblockDns));

            var proxyProcDns = Assert.Single(config.Dns.Rules, r => r.ProcessName?.Contains("ChatGPT") == true);
            Assert.Equal("vpn-dns", proxyProcDns.Server);
            var proxyDomainDns = Assert.Single(config.Dns.Rules, r => r.DomainSuffix?.Contains("openai.com") == true);
            Assert.Equal("vpn-dns", proxyDomainDns.Server);
            var vpnAppDns = Assert.Single(config.Dns.Rules, r => r.ProcessName?.Contains("chrome") == true);
            Assert.Equal("vpn-dns", vpnAppDns.Server);

            var leakValidation = LeakProtection.ValidateConfig(config, settings);
            Assert.Empty(leakValidation.Errors);
        }
        finally
        {
            AppPaths.OverrideDataDir(previousDataDir);
            if (Directory.Exists(tempDataDir))
                Directory.Delete(tempDataDir, recursive: true);
        }
    }

    [Fact]
    public void GeoBypass_DamagedGeositeFile_IsLeftOutOfTheConfig()
    {
        var previousDataDir = AppPaths.DataDir;
        var tempDataDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-generated-geo-damaged-{Guid.NewGuid():N}");
        try
        {
            AppPaths.OverrideDataDir(tempDataDir);
            Directory.CreateDirectory(AppPaths.GeoDir);
            File.WriteAllBytes(AppPaths.GeoIpRuPath, RuleSetSamples.GeoIpRule());
            File.WriteAllBytes(AppPaths.GeoSiteRuPath, RuleSetSamples.ZeroFilled(155));

            var settings = CreateSettings();
            settings.App.BypassRussianTraffic = true;
            var config = ConfigGenerator.Generate(CreateProfile(), [], settings, null, null, resolveRuleSet: null,
                checkGeoContents: RuleSetSamples.CheckFixtureContentsAsync);

            Assert.DoesNotContain(config.Route.RuleSet ?? new List<RuleSetEntry>(), r => r.Tag.StartsWith("vpnrouter-geo", StringComparison.Ordinal));
            Assert.DoesNotContain(config.Route.Rules, r => r.RuleSet?.Any(tag => tag.StartsWith("vpnrouter-geo", StringComparison.Ordinal)) == true);
            Assert.DoesNotContain(config.Dns.Rules, r => r.RuleSet?.Any(tag => tag.StartsWith("vpnrouter-geo", StringComparison.Ordinal)) == true);
        }
        finally
        {
            AppPaths.OverrideDataDir(previousDataDir);
            if (Directory.Exists(tempDataDir))
                Directory.Delete(tempDataDir, recursive: true);
        }
    }

    [Fact]
    public void AutoSelect_On_MultiSameProtocol_ProxyIsUrltestWithShape()
    {
        var settings = CreateSettings(serverCount: 2);
        settings.Vless.AutoSelectBestServer = true;
        settings.Vless.ActiveServer = "backup";
        var profile = CreateProfile();

        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        var proxy = config.Outbounds.First(o => o.Tag == "proxy");
        Assert.Equal("urltest", proxy.Type);
        Assert.Equal(new[] { "vless-backup", "vless-main" }, proxy.Outbounds);
        Assert.Equal("https://www.gstatic.com/generate_204", proxy.Url);
        Assert.Equal("3m", proxy.Interval);
        Assert.Equal(30, proxy.Tolerance);
        Assert.False(proxy.InterruptExistConnections);
    }

    [Fact]
    public void AutoSelect_On_ChildVlessOutboundsExist()
    {
        var settings = CreateSettings(serverCount: 2);
        settings.Vless.AutoSelectBestServer = true;
        var profile = CreateProfile();

        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        var main = config.Outbounds.First(o => o.Tag == "vless-main");
        Assert.Equal("vless", main.Type);
        Assert.Equal("1.2.3.4", main.Server);
        Assert.Equal("uuid-1", main.Uuid);

        var backup = config.Outbounds.First(o => o.Tag == "vless-backup");
        Assert.Equal("vless", backup.Type);
        Assert.Equal("5.6.7.8", backup.Server);
        Assert.Equal("uuid-2", backup.Uuid);
    }

    [Fact]
    public void AutoSelect_Off_MultiServer_ProxyIsSingleActive_NotUrltest()
    {
        var settings = CreateSettings(serverCount: 2);
        var profile = CreateProfile();

        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        var proxy = config.Outbounds.First(o => o.Tag == "proxy");
        Assert.Equal("vless", proxy.Type);
        Assert.Equal("1.2.3.4", proxy.Server);
        Assert.DoesNotContain(config.Outbounds, o => o.Type == "urltest");
    }

    [Fact]
    public void DnsFinal_IsLocalDns()
    {
        var settings = CreateSettings();
        var profile = CreateProfile();
        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        Assert.Equal("local-dns", config.Dns.Final);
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
    public void DnsRule_VpnOnly_UsesVpnDns()
    {
        var settings = CreateSettings();
        var profile = CreateProfile(dnsMode: "vpn_only");
        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        var dnsRule = config.Dns.Rules.FirstOrDefault(r => r.ProcessName != null);
        Assert.NotNull(dnsRule);
        Assert.Equal("vpn-dns", dnsRule.Server);
    }

    [Fact]
    public void DnsRule_SmartMode_UsesLocalDns()
    {
        var settings = CreateSettings();
        var profile = CreateProfile(dnsMode: "smart");
        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        var dnsRule = config.Dns.Rules.FirstOrDefault(r => r.ProcessName != null);
        Assert.NotNull(dnsRule);
        Assert.Equal("local-dns", dnsRule.Server);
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
    public void ProcessNames_FiltersWildcards()
    {
        var settings = CreateSettings();
        var profile = CreateProfile();
        var processes = new[] { "Discord.exe", "chrome*", "fire?.exe" };

        var config = ConfigGenerator.Generate(profile, processes, settings);

        var routeRule = config.Route.Rules.First(r => r.ProcessName != null);
        Assert.Contains("Discord.exe", routeRule.ProcessName!);
        Assert.DoesNotContain("chrome*", routeRule.ProcessName!);
        Assert.DoesNotContain("fire?.exe", routeRule.ProcessName!);
    }

    [Fact]
    public void RouteRules_SniffRuleIsFirst()
    {
        var settings = CreateSettings();
        var profile = CreateProfile();
        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        var firstRule = config.Route.Rules[0];
        Assert.Equal("sniff", firstRule.Action);
        Assert.Equal("300ms", firstRule.Timeout);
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

    [Fact]
    public void InboundTun_NoSniffFields()
    {
        var settings = CreateSettings();
        var profile = CreateProfile();
        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        var json = ConfigGenerator.Serialize(config);
        Assert.DoesNotContain("sniff_override_destination", json);
        Assert.DoesNotContain("\"sniff\": true", json);
        Assert.DoesNotContain("\"sniff\": false", json);
    }

    [Fact]
    public void DirectOutbound_AlwaysPresent()
    {
        var settings = CreateSettings();
        var profile = CreateProfile();
        var config = ConfigGenerator.Generate(profile, new[] { "Discord.exe" }, settings);

        Assert.Contains(config.Outbounds, o => o.Tag == "direct" && o.Type == "direct");
    }
}
