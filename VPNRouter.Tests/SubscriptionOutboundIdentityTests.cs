using VPNRouter.Core.Models;
using Xunit;

namespace VPNRouter.Tests;

public sealed class SubscriptionOutboundIdentityTests
{
    private static VlessServerEntry Vless(string name, string host, int port = 443,
        string path = "/ws", string uuid = "00000000-0000-4000-8000-000000000001") =>
        new()
        {
            Name = name,
            Server = host,
            Port = port,
            Protocol = "vless",
            Security = "tls",
            Uuid = uuid,
            Transport = new VlessTransportConfig { Type = "ws", Path = path },
        };

    private static VlessServerEntry Hysteria2(string name, string host, int port = 443) =>
        new()
        {
            Name = name,
            Server = host,
            Port = port,
            Protocol = "hysteria2",
            Password = "fixture-password",
            Security = "tls",
        };

    [Fact]
    public void MirroredRowsInDifferentFeedsShareOneIdentityWithoutMutatingThem()
    {
        var primary = Vless("Stockholm", "edge.example");
        var mirror = Vless("Stockholm (backup feed)", "  EDGE.Example ");
        mirror.OutboundId = "different-opaque-id";

        Assert.Equal(
            SubscriptionEntry.AutoSelectOutboundKey(primary),
            SubscriptionEntry.AutoSelectOutboundKey(mirror));

        // Keying must project a fresh node, never rewrite the saved row.
        Assert.Equal("  EDGE.Example ", mirror.Server);
        Assert.Equal("Stockholm (backup feed)", mirror.Name);
        Assert.Equal("different-opaque-id", mirror.OutboundId);
    }

    [Fact]
    public void TcpVlessAndUdpHysteria2AtOneHostAndPortStaySeparate()
    {
        var tcp = Vless("TCP 443", "shared.example");
        var udp = Hysteria2("UDP 443", "shared.example");

        Assert.Equal(tcp.Server, udp.Server);
        Assert.Equal(tcp.Port, udp.Port);
        Assert.NotEqual(
            SubscriptionEntry.AutoSelectOutboundKey(tcp),
            SubscriptionEntry.AutoSelectOutboundKey(udp));
    }

    [Fact]
    public void DistinctTransportOrCredentialsAtOneEndpointStaySeparate()
    {
        var plain = Vless("Shared", "shared.example", path: "/ws");
        var earlyData = Vless("Shared", "shared.example", path: "/ws");
        earlyData.Transport.MaxEarlyData = 2048;
        var otherUser = Vless("Shared", "shared.example", uuid: "00000000-0000-4000-8000-000000000002");

        Assert.NotEqual(
            SubscriptionEntry.AutoSelectOutboundKey(plain),
            SubscriptionEntry.AutoSelectOutboundKey(earlyData));
        Assert.NotEqual(
            SubscriptionEntry.AutoSelectOutboundKey(plain),
            SubscriptionEntry.AutoSelectOutboundKey(otherUser));
    }
}
