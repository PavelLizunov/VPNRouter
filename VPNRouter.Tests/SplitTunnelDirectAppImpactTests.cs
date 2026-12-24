using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class SplitTunnelDirectAppImpactTests
{
    private const string RoutedDiscord = "Discord.exe";
    private const string RoutedFirefox = "firefox.exe";

    private static AppSettings SplitSettings()
    {
        return new AppSettings
        {
            App = new AppConfig { LogLevel = "info", RoutingMode = "split" },
            Tun = new TunSettings(),
            Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
            SingBox = new SingBoxSettings(),
            Vless = new VlessConfig
            {
                Servers = new List<VlessServerEntry>
                {
                    new()
                    {
                        Name = "main", Server = "1.2.3.4", Port = 443,
                        Uuid = "b25684c3-90d6-454a-a911-4e0abba568b0",
                        Flow = "xtls-rprx-vision", Security = "reality",
                        Reality = new VlessRealityConfig
                        {
                            Enabled = true, ServerName = "www.microsoft.com", Fingerprint = "chrome",
                            PublicKey = "gDawCMB0X6iGXZkG8nZIFW5TaaW29x0DMzWijN-gc2A",
                            ShortId = "d86e92a0c6dd2271"
                        }
                    }
                }
            }
        };
    }

    private static Profile SplitProfile() => new()
    {
        Name = "SplitTest",
        DnsMode = "vpn_only",
        Processes = new List<ProcessRule>
        {
            new() { Name = RoutedDiscord, ScanPatterns = new[] { RoutedDiscord } },
            new() { Name = RoutedFirefox, ScanPatterns = new[] { RoutedFirefox } },
        }
    };

    [Fact]
    public void SplitMode_StrictDns_SuppressesLanSplit_AllDnsViaVpn()
    {
        var settings = SplitSettings();
        settings.App.StrictDns = true;
        var cfg = ConfigGenerator.Generate(SplitProfile(), new[] { RoutedDiscord, RoutedFirefox }, settings);

        Assert.DoesNotContain(cfg.Dns.Servers, s => s.Type == "local");
        Assert.DoesNotContain(cfg.Dns.Rules, r => r.Server == "dns-system");
        Assert.Equal("vpn-dns", cfg.Dns.Final);
    }

    [Fact]
    public void SplitMode_UserLanSuffix_BarePublicTld_IsRejected_NoLeak()
    {
        var settings = SplitSettings();
        settings.App.LanDnsSuffixes = new List<string> { "com", "corp.example.com" };
        var cfg = ConfigGenerator.Generate(SplitProfile(), new[] { RoutedDiscord }, settings);

        var lanRule = cfg.Dns.Rules.First(r => r.Server == "dns-system" && r.DomainSuffix != null);
        Assert.DoesNotContain("com", lanRule.DomainSuffix!);
        Assert.Contains("corp.example.com", lanRule.DomainSuffix!);
        Assert.Contains("local", lanRule.DomainSuffix!);
    }
}
