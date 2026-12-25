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

    [Theory]
    [InlineData("naive+https://alice:s3cret@naive.example.com:443?sni=cdn.example.com#Home", "naive.example.com", 443, "alice", "s3cret", "cdn.example.com", false)]
    [InlineData("naive+quic://bob:pw@h.example.org:8443#Q", "h.example.org", 8443, "bob", "pw", "h.example.org", true)]
    [InlineData("naive://carol:cpw@1.2.3.4:443#bare", "1.2.3.4", 443, "carol", "cpw", "1.2.3.4", false)]
    [InlineData("naive+https://justuser@host.example#nopass", "host.example", 443, "justuser", "", "host.example", false)]
    public void Parse_NaiveVariants_ProducesExpectedFields(
        string uri, string host, int port, string user, string pass, string sni, bool quic)
    {
        var e = ServerUriParser.Parse(uri);
        Assert.Equal("naive", e.Protocol);
        Assert.Equal(host, e.Server);
        Assert.Equal(port, e.Port);
        Assert.Equal(user, e.Username);
        Assert.Equal(pass, e.Password);
        Assert.Equal(sni, e.Tls.ServerName);
        Assert.Equal(quic, e.NaiveQuic);
    }

    [Fact]
    public void Naive_RuntimeAvailabilityGate_ControlsSchemeParseAndBackstop()
    {
        WithNaiveRuntime(false, () =>
        {
            Assert.False(ServerUriParser.IsSupportedScheme("naive+https://u:p@h:443#x"));
            var parsed = ServerUriParser.ParseMultiple(
                "naive+https://u:p@h.example:443#drop\nvless://uuid@1.2.3.4:443?security=reality&pbk=PUB&sid=ID&flow=xtls-rprx-vision#keep");
            Assert.Single(parsed);
            Assert.Equal("vless", parsed[0].Protocol);
            var parseEx = Assert.Throws<FormatException>(() => ServerUriParser.Parse("naive+https://u:p@h.example:443#x"));
            Assert.Contains("NaiveProxy and Cronet", parseEx.Message);
        });

        WithNaiveRuntime(true, () =>
        {
            Assert.True(ServerUriParser.IsSupportedScheme("naive+https://u:p@h:443#x"));
            Assert.True(ServerUriParser.IsSupportedScheme("naive+quic://u:p@h:443#x"));
            Assert.True(ServerUriParser.IsSupportedScheme("naive://u:p@h:443#x"));
            var body = "naive+https://u:p1@h.example.com:443#A\nnaive+https://u:p2@h.example.com:443#B\n";
            Assert.Equal(2, SubscriptionFetcher.ParseBody(body, out _, null).Count);
        });

        var settings = NaiveSettings();
        Assert.Single(VlessServersResolver.Resolve(settings));
        WithNaiveRuntime(false, () =>
        {
            var ex = Assert.Throws<InvalidOperationException>(
                () => ConfigGenerator.Generate(NaiveProfile(), ["Discord.exe"], settings));
            Assert.Contains("no active VLESS servers", ex.Message);
        });
    }

    [Fact]
    public void Generate_NaiveOutbound_MinimalValidAndSupportsQuic()
    {
        WithNaiveRuntime(true, () =>
        {
            var settings = NaiveSettings();
            settings.App.Subscriptions[0].Servers[0].NaiveQuic = true;
            VlessServersResolver.Resolve(settings);
            var config = ConfigGenerator.Generate(NaiveProfile(), ["Discord.exe"], settings);

            var proxy = Assert.Single(config.Outbounds, o => o.Tag == "proxy");
            Assert.Equal("naive", proxy.Type);
            Assert.Equal("naive.example.com", proxy.Server);
            Assert.Equal(443, proxy.ServerPort);
            Assert.Equal("user1", proxy.Username);
            Assert.Equal("pass1", proxy.Password);
            Assert.True(proxy.Quic);
            Assert.True(proxy.Tls!.Enabled);
            Assert.Equal("naive.example.com", proxy.Tls.ServerName);
            Assert.Null(proxy.Tls.Reality);
            Assert.Null(proxy.Tls.Utls);
            Assert.Null(proxy.Tls.Alpn);
            Assert.Equal("local-dns", proxy.DomainResolver!.Server);
            Assert.Equal("prefer_ipv4", proxy.DomainResolver.Strategy);

            var node = System.Text.Json.Nodes.JsonNode.Parse(ConfigGenerator.Serialize(config))!.AsObject();
            Assert.False(new ConfigSanityCheck().CheckBeforeStart(node).IsDead);
        });

        var entry = new VlessServerEntry
        {
            Name = "Latvia NAIVE", Protocol = "naive", Server = "cdn.example.com", Port = 443,
            Username = "u", Password = "p", NaiveQuic = true,
            Tls = new VlessTlsConfig { Enabled = true, ServerName = "cdn.example.com" },
        };
        var verifyJson = VlessDeepVerifier.BuildSingleOutboundConfig(entry, new VerificationProxy(11111));
        Assert.Contains("\"naive\"", verifyJson);
        Assert.Contains("\"quic\"", verifyJson);
    }

    [Theory]
    [InlineData(false, false, "213.155.15.93")]
    [InlineData(true, false, "cdn.example.com")]
    [InlineData(true, true, "cdn.example.com")]
    public void Generate_NaivePairedWithHy2_RoutesUdpThroughHy2(bool sameHost, bool extraVless, string expectedUdpServer)
    {
        WithNaiveRuntime(true, () =>
        {
            var settings = NaivePairedSettings();
            if (sameHost)
            {
                settings.App.Subscriptions[0].Servers[1].Server = "cdn.example.com";
                settings.App.Subscriptions[0].Servers[1].Tls = new VlessTlsConfig { Enabled = true, ServerName = "cdn.example.com", Insecure = true };
            }
            if (extraVless)
            {
                settings.App.Subscriptions[0].Servers.Add(new VlessServerEntry
                {
                    Name = "Latvia VLESS", Protocol = "vless", Server = "cdn.example.com", Port = 8443,
                    Uuid = "u", Flow = "xtls-rprx-vision", Security = "reality",
                    Reality = new VlessRealityConfig { Enabled = true, PublicKey = "k", ServerName = "www.microsoft.com" },
                });
            }
            VlessServersResolver.Resolve(settings);
            var config = ConfigGenerator.Generate(NaiveProfile(), [], settings);

            Assert.Equal("naive", config.Outbounds.Single(o => o.Tag == "proxy").Type);
            var proxyUdp = Assert.Single(config.Outbounds, o => o.Tag == "proxy-udp");
            Assert.Equal("hysteria2", proxyUdp.Type);
            Assert.Equal(expectedUdpServer, proxyUdp.Server);
            Assert.Contains(config.Route.Rules, r => r.Network == "udp" && r.Outbound == "proxy-udp");
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Generate_NaiveWithoutHy2Sibling_StaysTcpOnlyAndRejectsQuic(bool withVlessSibling)
    {
        WithNaiveRuntime(true, () =>
        {
            var settings = NaivePairedSettings();
            settings.App.BlockQuicOnTcpProxy = true;
            if (withVlessSibling)
            {
                var sib = settings.App.Subscriptions[0].Servers[1];
                sib.Name = "Latvia VLESS"; sib.Protocol = "vless"; sib.Server = "9.9.9.9";
                sib.Flow = "xtls-rprx-vision"; sib.PairGroup = "cdn";
            }
            else
            {
                settings.App.Subscriptions[0].Servers.RemoveAt(1);
            }
            VlessServersResolver.Resolve(settings);
            var config = ConfigGenerator.Generate(NaiveProfile(), [], settings);
            Assert.Equal("naive", config.Outbounds.Single(o => o.Tag == "proxy").Type);
            Assert.DoesNotContain(config.Outbounds, o => o.Tag == "proxy-udp");
            Assert.Contains(config.Route.Rules, r => r.Protocol == "quic" && r.Action == "reject");
        });
    }

    [Fact]
    public void Hysteria2AndPairing_ParseTagsAliasesAndResolvePriority()
    {
        Assert.Equal("cdn", ServerUriParser.Parse("naive+https://u:p@cdn.example.com:443?pair=cdn#N").PairGroup);
        Assert.Equal("cdn", ServerUriParser.Parse("hysteria2://pw@1.2.3.4:8444/?sni=x.com&pair=cdn#H").PairGroup);
        Assert.True(ServerUriParser.Parse("hysteria2://pw@1.2.3.4:8444/?sni=x.com&insecure=1#A").Tls!.Insecure);
        Assert.True(ServerUriParser.Parse("hysteria2://pw@1.2.3.4:8444/?sni=x.com&allowInsecure=1#B").Tls!.Insecure);
        Assert.True(ServerUriParser.Parse("hysteria2://pw@1.2.3.4:8444/?sni=x.com&allow_insecure=true#C").Tls!.Insecure);
        Assert.False(ServerUriParser.Parse("hysteria2://pw@1.2.3.4:8444/?sni=x.com#D").Tls!.Insecure);

        var settings = NaiveSettings();
        var s = settings.App.Subscriptions[0].Servers[0];
        s.Protocol = "hy2"; s.Server = "1.2.3.4"; s.Port = 8444; s.Password = "hp";
        s.Tls = new VlessTlsConfig { Enabled = true, ServerName = "1.2.3.4", Insecure = true };
        VlessServersResolver.Resolve(settings);
        Assert.Equal("hysteria2", ConfigGenerator.Generate(NaiveProfile(), [], settings).Outbounds.Single(o => o.Tag == "proxy").Type);

        var naive = new VlessServerEntry { Protocol = "naive", Name = "Latvia NAIVE", Server = "cdn.example.com", Port = 443 };
        var hy2a = new VlessServerEntry { Protocol = "hysteria2", Name = "Latvia HY2", Server = "a.example.com", Port = 8444 };
        var hy2b = new VlessServerEntry { Protocol = "hysteria2", Name = "Latvia HY2", Server = "b.example.com", Port = 8444 };
        Assert.Null(NaivePairing.FindUdpSibling(naive, [naive, hy2a, hy2b]));
        Assert.Same(hy2a, NaivePairing.FindUdpSibling(naive, [naive, hy2a]));
        naive.PairGroup = "cdn"; hy2a.PairGroup = "cdn";
        Assert.Same(hy2a, NaivePairing.FindUdpSibling(naive, [naive, hy2a, hy2b]));
    }

    [Fact]
    public async Task Generate_NaiveServer_PassesSingBoxCheck()
    {
        var singBox = await FindSingBoxWithCronetAsync(TestContext.Current.CancellationToken);
        Assert.SkipWhen(singBox == null, "Requires sing-box with Naive outbound and Cronet.");

        string json = string.Empty;
        WithNaiveRuntime(true, () =>
        {
            var settings = NaiveSettings();
            VlessServersResolver.Resolve(settings);
            json = ConfigGenerator.Serialize(ConfigGenerator.Generate(NaiveProfile(), ["Discord.exe"], settings));
        });

        var tempPath = Path.Combine(Path.GetTempPath(), $"vpnrouter-naive-{Guid.NewGuid()}.json");
        try
        {
            File.WriteAllText(tempPath, json);
            using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = singBox!, Arguments = $"check -c \"{tempPath}\"",
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
            })!;
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            Assert.True(proc.ExitCode == 0, $"sing-box check failed ({proc.ExitCode}):\n{stderr}\n\nConfig:\n{json}");
        }
        finally { if (File.Exists(tempPath)) File.Delete(tempPath); }
    }

    private static async Task<string?> FindSingBoxWithCronetAsync(CancellationToken ct)
    {
        var prog = @"C:\ProgramData\VPNRouter\bin\sing-box.exe";
        if (await SupportsNaiveAsync(prog, ct)) return prog;
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            var cache = Path.Combine(dir, "tools", "singbox-cache");
            if (Directory.Exists(cache))
                foreach (var sb in Directory.GetFiles(cache, "sing-box.exe", SearchOption.AllDirectories))
                    if (await SupportsNaiveAsync(sb, ct)) return sb;
            dir = Path.GetDirectoryName(dir.TrimEnd('\\', '/'));
        }
        return null;
    }

    private static async Task<bool> SupportsNaiveAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path) || !File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "libcronet.dll")))
            return false;
        var version = await new ProcessRunner().RunAsync(new ProcessRequest(path, ["version"], Timeout: TimeSpan.FromSeconds(5)), ct);
        var tags = version.Stdout.Split('\n').FirstOrDefault(line => line.StartsWith("Tags:", StringComparison.Ordinal));
        return version.ExitCode == 0 && tags != null &&
            tags[5..].Split(',', StringSplitOptions.TrimEntries).Contains("with_naive_outbound", StringComparer.Ordinal);
    }

    private static void WithNaiveRuntime(bool available, Action action)
    {
        var original = ServerUriParser.NaiveRuntimeAvailable;
        try { ServerUriParser.NaiveRuntimeAvailable = available; action(); }
        finally { ServerUriParser.NaiveRuntimeAvailable = original; }
    }

    private static Profile NaiveProfile() => new()
    {
        Name = "T", DnsMode = "vpn_only",
        Processes = [new ProcessRule { Name = "Discord.exe", ScanPatterns = ["Discord.exe"] }]
    };

    private static AppSettings NaiveSettings() => new()
    {
        App = new AppConfig
        {
            LogLevel = "info", ConfigMode = "subscribe", ActiveSubscriptionServer = "main",
            Subscriptions = [new SubscriptionEntry
            {
                Name = "naive-sub", Url = "https://example.com", Enabled = true,
                Servers = [new VlessServerEntry
                {
                    Name = "main", Protocol = "naive", Server = "naive.example.com", Port = 443,
                    Username = "user1", Password = "pass1",
                    Tls = new VlessTlsConfig { Enabled = true, ServerName = "naive.example.com" }
                }]
            }]
        },
        Tun = new TunSettings { InterfaceName = "VPNRouter-TUN", Ipv4Address = "172.19.0.1/30", Mtu = 9000, AutoRoute = true, StrictRoute = false },
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query", Strategy = "ipv4_only" },
        SingBox = new SingBoxSettings { ClashApi = "127.0.0.1:9090" },
        Vless = new VlessConfig()
    };

    private static AppSettings NaivePairedSettings()
    {
        var s = NaiveSettings();
        s.App.RoutingMode = "full";
        s.App.ActiveSubscriptionServer = "Latvia NAIVE";
        s.App.Subscriptions[0].Name = "paired-sub";
        s.App.Subscriptions[0].Servers =
        [
            new VlessServerEntry
            {
                Name = "Latvia NAIVE", Protocol = "naive", Server = "cdn.example.com", Port = 443,
                Username = "u", Password = "p", PairGroup = "cdn",
                Tls = new VlessTlsConfig { Enabled = true, ServerName = "cdn.example.com" }
            },
            new VlessServerEntry
            {
                Name = "Latvia HY2", Protocol = "hysteria2", Server = "213.155.15.93", Port = 8444,
                Password = "hp", PairGroup = "cdn",
                Tls = new VlessTlsConfig { Enabled = true, ServerName = "213.155.15.93", Insecure = true }
            }
        ];
        return s;
    }
}
