using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class LeakAuditFixTests
{
    private static AppSettings BuildSettings(string appsMode = "include",
        string routingMode = "split",
        List<string>? include = null, List<string>? exclude = null)
    {
        return new AppSettings
        {
            App = new AppConfig
            {
                LogLevel = "info",
                RoutingMode = routingMode,
                RoutingAppsMode = appsMode,
                RoutingAppsInclude = include ?? new List<string>(),
                RoutingAppsExclude = exclude ?? new List<string>(),
                ConfigMode = "generated",
            },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings(),
            Vless = new VlessConfig
            {
                Servers = new List<VlessServerEntry>
                {
                    new()
                    {
                        Name = "t", Server = "1.2.3.4", Port = 443, Uuid = "abc",
                        Flow = "xtls-rprx-vision", Security = "reality",
                        Reality = new VlessRealityConfig { PublicKey = "pk", ShortId = "sid" },
                    },
                },
            },
        };
    }

    private static Profile EmptyProfile() => new()
    {
        Name = "P", DnsMode = "vpn_only", Processes = new List<ProcessRule>(),
    };

    [Fact]
    public void Gap1_FinalInverted_ForIncludeSplit_Warns()
    {
        var settings = BuildSettings(appsMode: "include", routingMode: "split",
            include: new List<string> { "Discord.exe" });
        var config = ConfigGenerator.Generate(EmptyProfile(), new[] { "Discord.exe" }, settings);

        Assert.Equal("direct", config.Route.Final);

        config.Route.Final = "proxy";
        var result = LeakProtection.ValidateConfig(config, settings);

        Assert.Contains(result.Warnings, w => w.Contains("routing inversion"));
    }
}
