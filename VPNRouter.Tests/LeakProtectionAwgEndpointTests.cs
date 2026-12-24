using System.Collections.Generic;
using System.Linq;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class LeakProtectionAwgEndpointTests
{
    private static SingBoxConfig AwgConfig(SingBoxEndpoint proxy)
        => new()
        {
            Dns = new SingBoxDns
            {
                Strategy = "ipv4_only",
                Final = "local-dns",
                Servers = new List<DnsServer>
                {
                    new() { Tag = "vpn-dns", Type = "https", Server = "1.1.1.1", Detour = "proxy" },
                    new() { Tag = "local-dns", Type = "local" },
                },
            },
            Inbounds = new List<SingBoxInbound>
            {
                new() { Type = "tun", Tag = "tun-in", Address = new() { "172.19.0.1/30" } },
            },
            Outbounds = new List<SingBoxOutbound> { new() { Type = "direct", Tag = "direct" } },
            Endpoints = new List<SingBoxEndpoint> { proxy },
            Route = new SingBoxRoute
            {
                Final = "direct",
                Rules = new List<RouteRule> { new() { Action = "hijack-dns" } },
            },
        };

    private static SingBoxEndpoint HealthyProxy() => new()
    {
        Type = "wireguard",
        Tag = "proxy",
        Address = new() { "10.66.0.2/32" },
        PrivateKey = "aPrivateKeyBase64==",
        Peers = new()
        {
            new WireGuardPeer { Address = "93.95.226.167", Port = 51822, PublicKey = "peerPubKey==" },
        },
    };

    [Fact]
    public void EmptyPrivateKey_isError()
    {
        var ep = HealthyProxy(); ep.PrivateKey = "";
        var result = LeakProtection.ValidateConfig(AwgConfig(ep));
        Assert.Contains(result.Errors, e => e.Contains("private_key is empty"));
    }
}
