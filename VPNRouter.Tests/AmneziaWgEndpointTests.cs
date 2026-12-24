using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

[Collection("SingBoxFeaturesSerial")]
public sealed class AmneziaWgEndpointTests : IDisposable
{
    public AmneziaWgEndpointTests() => SingBoxFeatures.OverrideAwg = true;
    public void Dispose() => SingBoxFeatures.ResetForTests();

    private const string ImportedProfile = """
        [Interface]
        PrivateKey = fixture-private-key
        Address = 10.8.0.2/32
        [Peer]
        PublicKey = fixture-peer-key
        Endpoint = 192.0.2.42:51820

        """;

    [Theory]
    [InlineData("")]
    [InlineData("AllowedIPs =")]
    [InlineData("AllowedIPs = 10.8.0.0/24")]
    [InlineData("AllowedIPs = 0.0.0.0/0, ::/0")]
    [InlineData("AllowedIPs = 10.0.0.0/8\nAllowedIPs = 0.0.0.0/0")]
    public void ImportWireGuard_UnsupportedAllowedIps_FailsInsteadOfReplacingThem(string declaration)
    {
        var error = Assert.Throws<FormatException>(() => ServerUriParser.Parse(ImportedProfile + declaration));
        Assert.Contains("AllowedIPs", error.Message);
    }

    [Fact]
    public void Generate_AwgActiveServer_EmitsProxyEndpoint_NotVlessOutbound()
    {
        var cfg = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, System.Array.Empty<string>(), AwgSettings());

        Assert.NotNull(cfg.Endpoints);
        var ep = Assert.Single(cfg.Endpoints!);
        Assert.Equal("wireguard", ep.Type);
        Assert.Equal("proxy", ep.Tag);
        Assert.Equal(4, ep.Jc);
        Assert.DoesNotContain(cfg.Outbounds, o => o.Tag == "proxy");
        Assert.DoesNotContain(cfg.Outbounds, o => o.Tag == "proxy-udp");
        Assert.Contains(cfg.Outbounds, o => o.Tag == "direct");
        Assert.Equal("proxy", cfg.Route.Final);
    }

    [Fact]
    public void Generate_AwgConfig_PassesLeakProtection()
    {
        var cfg = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, System.Array.Empty<string>(), AwgSettings());
        var result = LeakProtection.ValidateConfig(cfg);
        Assert.True(result.IsValid, "AWG config rejected by LeakProtection: " + string.Join("; ", result.Errors));
        Assert.DoesNotContain(result.Errors, e => e.Contains("proxy outbound"));
    }

    private static AppSettings AwgSettings() => new()
    {
        App = new AppConfig { LogLevel = "info", RoutingMode = "full" },
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
        SingBox = new SingBoxSettings(),
        Tun = new TunSettings(),
        Vless = new VlessConfig
        {
            ActiveServer = "awg",
            Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Name = "awg", Protocol = "amneziawg", Server = "1.2.3.4", Port = 51820,
                    Awg = new AwgConfig
                    {
                        PrivateKey = "PRIV", Address = new() { "10.13.13.2/32" }, PeerPublicKey = "PUB",
                        Jc = 4, Jmin = 40, Jmax = 70, S1 = 86, S2 = 574, H1 = "1234567890",
                    },
                },
            },
        },
    };
}
