using System;
using System.Collections.Generic;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class MtuJumboFixTests
{
    [Fact]
    public void Generate_WithStuck9000_NeverEmitsJumboTunMtu()
    {
        var settings = MakeMinimalSettings(mtu: 9000);
        var config = ConfigGenerator.Generate(MakeProfile(), Array.Empty<string>(), settings);
        var tun = config.Inbounds.Find(i => i.Type == "tun");
        Assert.NotNull(tun);
        Assert.Equal(1420, tun!.Mtu);
    }

    private static Profile MakeProfile() => new() { Name = "t", DnsMode = "vpn_only" };

    private static AppSettings MakeMinimalSettings(int mtu) => new()
    {
        App = new AppConfig { LogLevel = "info", RoutingMode = "full" },
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
        SingBox = new SingBoxSettings(),
        Tun = new TunSettings { Mtu = mtu },
        Vless = new VlessConfig
        {
            ActiveServer = "main-vless",
            Servers = new List<VlessServerEntry>
            {
                new()
                {
                    Name = "main-vless",
                    Protocol = "vless",
                    Server = "game.example.com",
                    Port = 443,
                    Uuid = "11111111-1111-1111-1111-111111111111",
                    Flow = "xtls-rprx-vision",
                    Security = "reality",
                    Reality = new VlessRealityConfig { PublicKey = "testkey", ShortId = "abcd" },
                },
            },
        },
    };
}
