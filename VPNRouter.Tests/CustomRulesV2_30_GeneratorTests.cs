using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;
public class CustomRulesV2_30_GeneratorTests
{
    [Fact]
    public void Apply_AllThreeActions_OrderPreserved()
    {
        var config = NewConfigWithEmptyRoutes();
        var rules = new List<VPNRouter.Core.Models.CustomRule>
        {
            new() { Action = "direct", Type = "ip_cidr", Value = "10.0.0.0/8", Enabled = true },
            new() { Action = "proxy", Type = "domain_suffix", Value = ".corp", Enabled = true },
            new() { Action = "block", Type = "domain_keyword", Value = "tracker", Enabled = true },
        };
        VPNRouter.Core.Services.ConfigGenerator.ApplyCustomRules(config, rules);
        Assert.Equal(3, config.Route.Rules.Count);
        Assert.Equal("direct", config.Route.Rules[0].Outbound);
        Assert.Equal("proxy", config.Route.Rules[1].Outbound);
        Assert.Equal("reject", config.Route.Rules[2].Action);
    }

    [Theory]
    [InlineData("domain", "proxy.example")]
    [InlineData("domain_suffix", "proxy.example")]
    [InlineData("domain_keyword", "proxy")]
    public void Generate_SplitDomainProxyRules_PrecedeProcessAndDefaultDns(string type, string value)
    {
        var settings = new AppSettings();
        settings.App.RoutingMode = "split";
        settings.App.StrictDns = false;
        settings.App.BlockAds = false;
        settings.App.BypassRussianTraffic = false;
        settings.App.CustomRules =
        [
            new() { Action = "direct", Type = "domain", Value = "direct.proxy.example" },
            new() { Action = "block", Type = "domain", Value = "blocked.proxy.example" },
            new() { Action = "proxy", Type = type, Value = value },
        ];
        settings.Vless.Servers = [new() { Name = "fixture", Server = "192.0.2.8", Port = 443, Uuid = "fixture", Security = "none" }];
        var config = ConfigGenerator.Generate(new Profile { DnsMode = "smart" }, ["browser.exe"], settings);
        using var json = JsonDocument.Parse(ConfigGenerator.Serialize(config));
        var rules = json.RootElement.GetProperty("dns").GetProperty("rules");
        Assert.Equal("HTTPS", rules[0].GetProperty("query_type")[0].GetString());
        Assert.Equal("local-dns", rules[1].GetProperty("server").GetString());
        Assert.Equal("direct.proxy.example", rules[1].GetProperty("domain")[0].GetString());
        Assert.Equal("reject", rules[2].GetProperty("action").GetString());
        Assert.Equal("vpn-dns", rules[3].GetProperty("server").GetString());
        Assert.Equal(value, rules[3].GetProperty(type)[0].GetString());
        Assert.Equal("local-dns", config.Dns.Final);
        Assert.Equal("local-dns", Assert.Single(config.Dns.Rules, rule => rule.ProcessName != null).Server);
        var route = config.Route.Rules.Where(rule => rule.Domain != null || rule.DomainSuffix != null || rule.DomainKeyword != null).ToArray();
        Assert.Equal("direct", route[0].Outbound);
        Assert.Equal("reject", route[1].Action);
        Assert.Equal("proxy", route[2].Outbound);
    }

    [Fact]
    public void Generate_SuperStrictMode_NeverEmitsLocalDnsOrDirectCustomDnsRules()
    {
        var settings = new AppSettings();
        settings.App.SuperStrictMode = true;
        settings.App.StrictDns = true;
        settings.App.BypassRussianTraffic = true;
        settings.App.CustomRules =
        [
            new() { Action = "direct", Type = "process_name", Value = "yandex_browser", Enabled = true },
            new() { Action = "direct", Type = "domain_suffix", Value = "avito.ru", Enabled = true },
            new() { Action = "block", Type = "process_name", Value = "blocked_app", Enabled = true },
        ];
        settings.Vless.Servers =
        [
            new() { Name = "fixture", Server = "192.0.2.8", Port = 443, Uuid = "fixture", Security = "none" }
        ];

        var config = ConfigGenerator.Generate(new Profile { DnsMode = "vpn_only" }, ["chrome"], settings);
        Assert.Equal("vpn-dns", config.Dns.Final);
        Assert.DoesNotContain(config.Dns.Servers, s => s.Tag == "local-dns");
        Assert.DoesNotContain(config.Dns.Rules, r => r.Server == "local-dns");
        Assert.DoesNotContain(config.Dns.Rules, r => r.DomainSuffix?.Contains("avito.ru") == true);
        Assert.DoesNotContain(config.Dns.Rules, r => r.ProcessName?.Contains("yandex_browser") == true);
        Assert.Contains(config.Dns.Rules, r => r.ProcessName?.Contains("blocked_app") == true && r.Action == "reject");
    }

    private static VPNRouter.Core.Models.SingBoxConfig NewConfigWithEmptyRoutes() =>
        new VPNRouter.Core.Models.SingBoxConfig
        {
            Route = new VPNRouter.Core.Models.SingBoxRoute
            {
                Rules = new List<VPNRouter.Core.Models.RouteRule>(),
            },
            Dns = new VPNRouter.Core.Models.SingBoxDns
            {
                Rules = new List<VPNRouter.Core.Models.DnsRule>(),
            },
        };
}
