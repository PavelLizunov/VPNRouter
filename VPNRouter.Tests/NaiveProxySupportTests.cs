using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
public class NaiveProxySupportTests : IDisposable
{
    private readonly bool? _previousNaive = SingBoxFeatures.OverrideNaive;

    public NaiveProxySupportTests() => SingBoxFeatures.OverrideNaive = true;

    public void Dispose() => SingBoxFeatures.OverrideNaive = _previousNaive;

    [Fact]
    public void Generate_NaiveWithPairedHy2_RoutesUdpThroughHy2()
    {
        var original = ServerUriParser.NaiveRuntimeAvailable;
        try
        {
            ServerUriParser.NaiveRuntimeAvailable = true;
            var settings = NaivePairedSettings();
            Assert.Equal(2, VlessServersResolver.Resolve(settings).Count);
            var config = ConfigGenerator.Generate(NaiveProfile(), System.Array.Empty<string>(), settings);

            var proxy = config.Outbounds.FirstOrDefault(o => o.Tag == "proxy");
            var proxyUdp = config.Outbounds.FirstOrDefault(o => o.Tag == "proxy-udp");
            Assert.NotNull(proxy);
            Assert.Equal("naive", proxy!.Type);
            Assert.NotNull(proxyUdp);
            Assert.Equal("hysteria2", proxyUdp!.Type);
            Assert.Equal("213.155.15.93", proxyUdp.Server);
            Assert.Contains(config.Route.Rules, r => r.Network == "udp" && r.Outbound == "proxy-udp");
        }
        finally { ServerUriParser.NaiveRuntimeAvailable = original; }
    }

    private static Profile NaiveProfile() => new()
    {
        Name = "T",
        DnsMode = "vpn_only",
        Processes = new() { new ProcessRule { Name = "Discord.exe", ScanPatterns = new[] { "Discord.exe" } } }
    };

    private static AppSettings NaivePairedSettings() => new()
    {
        App = new AppConfig
        {
            LogLevel = "info",
            ConfigMode = "subscribe",
            RoutingMode = "full",
            ActiveSubscriptionServer = "Latvia NAIVE",
            Subscriptions = new List<SubscriptionEntry>
            {
                new()
                {
                    Name = "paired-sub",
                    Url = "https://example.com",
                    Enabled = true,
                    Servers = new List<VlessServerEntry>
                    {
                        new()
                        {
                            Name = "Latvia NAIVE", Protocol = "naive", Server = "cdn.example.com", Port = 443,
                            Username = "u", Password = "p", PairGroup = "cdn",
                            Tls = new VlessTlsConfig { Enabled = true, ServerName = "cdn.example.com" }
                        },
                        new()
                        {
                            Name = "Latvia HY2", Protocol = "hysteria2", Server = "213.155.15.93", Port = 8444,
                            Password = "hp", PairGroup = "cdn",
                            Tls = new VlessTlsConfig { Enabled = true, ServerName = "213.155.15.93", Insecure = true }
                        }
                    }
                }
            }
        },
        Tun = new TunSettings { InterfaceName = "VPNRouter-TUN", Ipv4Address = "172.19.0.1/30", Mtu = 9000, AutoRoute = true, StrictRoute = false },
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query", Strategy = "ipv4_only" },
        SingBox = new SingBoxSettings { ClashApi = "127.0.0.1:9090" },
        Vless = new VlessConfig()
    };
}
