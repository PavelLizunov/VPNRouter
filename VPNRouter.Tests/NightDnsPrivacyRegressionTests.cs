#nullable enable

using System.Text.Json.Nodes;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class NightDnsPrivacyRegressionTests
{
    private static AppSettings CreateSettings()
    {
        return new AppSettings
        {
            App = new AppConfig
            {
                LogLevel = "info",
                RoutingMode = "split",
                RoutingAppsMode = "include",
                StrictDns = false,
                BypassRussianTraffic = false
            },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings { ClashApi = "127.0.0.1:9090" },
            Vless = new VlessConfig
            {
                Servers = new List<VlessServerEntry>
                {
                    new()
                    {
                        Name = "primary",
                        Server = "198.51.100.1",
                        Port = 443,
                        Uuid = "00000000-0000-0000-0000-000000000001",
                        Security = "reality",
                        Reality = new VlessRealityConfig
                        {
                            PublicKey = "AgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgI=",
                            ShortId = "abcd"
                        }
                    }
                }
            }
        };
    }

    private static Profile CreateProfile(string dnsMode = "vpn_only")
    {
        return new Profile
        {
            Name = "NightTestProfile",
            DnsMode = dnsMode,
            Processes = new List<ProcessRule>
            {
                new() { Name = "Firefox.exe", ScanPatterns = new[] { "Firefox.exe" } }
            }
        };
    }

    [Theory]
    [InlineData("include", "smart", false, null, "local-dns", "dns-direct", "local-dns")]
    [InlineData("include", "smart", true, null, "vpn-dns", "proxy", "vpn-dns")]
    [InlineData("include", "smart", true, false, "local-dns", "dns-direct", "local-dns")]
    [InlineData("include", "vpn_only", false, null, "vpn-dns", "proxy", "local-dns")]
    [InlineData("include", "vpn_only", true, null, "vpn-dns", "proxy", "vpn-dns")]
    [InlineData("include", "vpn_only", true, false, "vpn-dns", "proxy", "local-dns")]
    [InlineData("exclude", "normal", false, null, "local-dns", "dns-direct", "vpn-dns")]
    [InlineData("exclude", "normal", true, null, "vpn-dns", "proxy", "vpn-dns")]
    [InlineData("exclude", "normal", true, false, "local-dns", "dns-direct", "vpn-dns")]
    [InlineData("exclude", "smart", false, null, "local-dns", "dns-direct", "vpn-dns")]
    [InlineData("exclude", "smart", true, null, "vpn-dns", "proxy", "vpn-dns")]
    [InlineData("exclude", "smart", true, false, "local-dns", "dns-direct", "vpn-dns")]
    public void ConfigGenerator_Dns_StrictMatrix_SelectedServerAndDetourMatchContract(
        string appsMode,
        string dnsMode,
        bool strictDnsSetting,
        bool? strictDnsOverride,
        string expectedProcessServerTag,
        string expectedProcessDetour,
        string expectedFinalTag)
    {
        var settings = CreateSettings();
        settings.App.RoutingAppsMode = appsMode;
        settings.App.StrictDns = strictDnsSetting;

        if (appsMode == "exclude")
        {
            settings.App.RoutingAppsExclude = new List<string> { "Firefox.exe" };
        }
        else
        {
            settings.App.RoutingAppsInclude = new List<string> { "Firefox.exe" };
        }

        var profile = CreateProfile(dnsMode == "smart" ? "smart" : "vpn_only");
        var config = ConfigGenerator.Generate(
            profile,
            new[] { "Firefox.exe" },
            settings,
            strictDnsOverride: strictDnsOverride);

        Assert.Equal(expectedFinalTag, config.Dns.Final);

        var procRule = config.Dns.Rules.FirstOrDefault(r =>
            r.ProcessName != null && r.ProcessName.Contains("Firefox.exe"));
        Assert.NotNull(procRule);
        Assert.Equal(expectedProcessServerTag, procRule!.Server);

        var resolverServer = config.Dns.Servers.Single(s => s.Tag == procRule.Server);
        Assert.Equal(expectedProcessDetour, resolverServer.Detour);
    }

    [Fact]
    public void CustomConfigInjector_Control_DirectAndUnknownDetours_FinalInject_FailsClosedToSynthesizedRemote()
    {
        var configJson =  """
        {
          "endpoints": [
            {
              "type": "wireguard",
              "tag": "wg",
              "address": ["10.0.0.2/32"],
              "private_key": "AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE=",
              "peers": [
                {
                  "address": "198.51.100.10",
                  "port": 51820,
                  "public_key": "AgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgI=",
                  "allowed_ips": ["0.0.0.0/0"]
                }
              ]
            },
            {
              "type": "custom_transport",
              "tag": "custom-ep"
            }
          ],
          "outbounds": [
            { "type": "direct", "tag": "direct" },
            { "type": "direct", "tag": "custom-direct" },
            { "type": "direct", "tag": "dns-direct", "udp_fragment": true }
          ],
          "dns": {
            "servers": [
              { "tag": "custom-direct-dns", "type": "https", "server": "1.1.1.1", "detour": "custom-direct" },
              { "tag": "unknown-detour-dns", "type": "https", "server": "8.8.8.8", "detour": "unknown-detour" },
              { "tag": "custom-ep-dns", "type": "https", "server": "9.9.9.9", "detour": "custom-ep" }
            ],
            "rules": []
          }
        }
        """;

        var settings = CreateSettings();
        settings.App.RoutingMode = "full";
        settings.App.StrictDns = false;

        var injectedJson = CustomConfigInjector.Inject(
            configJson,
            Array.Empty<string>(),
            settings);

        var root = JsonNode.Parse(injectedJson)!.AsObject();

        var servers = root["dns"]?["servers"]?.AsArray();
        Assert.NotNull(servers);

        var customDirectDns = servers!.OfType<JsonObject>().FirstOrDefault(s => (string?)s["tag"] == "custom-direct-dns");
        Assert.NotNull(customDirectDns);
        Assert.Equal("dns-direct", (string?)customDirectDns!["detour"]);

        var unknownDetourDns = servers!.OfType<JsonObject>().FirstOrDefault(s => (string?)s["tag"] == "unknown-detour-dns");
        Assert.NotNull(unknownDetourDns);
        Assert.Equal("dns-direct", (string?)unknownDetourDns!["detour"]);

        var customEpDns = servers!.OfType<JsonObject>().FirstOrDefault(s => (string?)s["tag"] == "custom-ep-dns");
        Assert.NotNull(customEpDns);
        Assert.Equal("dns-direct", (string?)customEpDns!["detour"]);

        var dnsFinal = (string?)root["dns"]?["final"];
        Assert.Equal("vpnrouter-vpn-dns", dnsFinal);

        var synthServer = servers!.OfType<JsonObject>().FirstOrDefault(s => (string?)s["tag"] == "vpnrouter-vpn-dns");
        Assert.NotNull(synthServer);
        Assert.Equal("wg", (string?)synthServer!["detour"]);
    }
}
