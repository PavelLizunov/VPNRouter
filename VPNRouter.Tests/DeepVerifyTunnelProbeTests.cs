using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

/// <summary>
/// Android Games/Voice selection proof must stay inside the authenticated, pinned CONNECT tunnel. These
/// checks pin the UoT v2 framing that carries the datagram, its bounds, and the boundary that keeps a
/// separate local datagram listener out of the embedded verifier.
/// </summary>
public sealed class DeepVerifyTunnelProbeTests
{
    [Fact]
    public void UotV2DomainRequestUsesTheSocksSerializer()
    {
        const string host = "stun.example.test";
        var request = DeepVerifyProbe.BuildUotV2ConnectRequest(host, 3478);

        Assert.Equal((byte)1, request[0]);
        Assert.Equal((byte)0x03, request[1]);
        Assert.Equal((byte)host.Length, request[2]);
        Assert.Equal(host, Encoding.ASCII.GetString(request, 3, host.Length));
        Assert.Equal(3478, (request[^2] << 8) | request[^1]);
    }

    [Fact]
    public void UotV2Ipv4RequestUsesTheSocksSerializer()
    {
        var request = DeepVerifyProbe.BuildUotV2ConnectRequest("198.51.100.7", 3478);

        Assert.Equal(new byte[] { 1, 0x01, 198, 51, 100, 7, 0x0d, 0x96 }, request);
    }

    [Fact]
    public void UotV2Ipv6RequestUsesTheSocksSerializer()
    {
        var request = DeepVerifyProbe.BuildUotV2ConnectRequest("2001:db8::1", 3478);

        Assert.Equal((byte)1, request[0]);
        Assert.Equal((byte)0x04, request[1]);
        Assert.Equal(20, request.Length);
        Assert.Equal(IPAddress.Parse("2001:db8::1").GetAddressBytes(), request[2..18]);
        Assert.Equal(3478, (request[^2] << 8) | request[^1]);
    }

    [Theory]
    [InlineData("example.test", 0)]
    [InlineData("example.test", 65536)]
    [InlineData("", 3478)]
    public void UotV2RejectsAnUnusableDestination(string host, int port)
    {
        // ArgumentOutOfRangeException derives from ArgumentException, so one assertion covers both.
        Assert.ThrowsAny<ArgumentException>(() => DeepVerifyProbe.BuildUotV2ConnectRequest(host, port));
    }

    [Fact]
    public void UotConnectRequestNamesTheFixedStunTargetWithTheSocksSerializer()
    {
        // The pinned core reads this header with its SOCKS address serializer, so a connect request
        // uses 0x01/0x04/0x03 -- never the legacy v1 datagram types 0x00/0x01/0x02.
        var request = DeepVerifyProbe.BuildUotV2ConnectRequest(DeepVerifyConstants.StunHost,
            DeepVerifyConstants.StunPort);
        var host = Encoding.ASCII.GetBytes(DeepVerifyConstants.StunHost);

        Assert.Equal(1 + 1 + 1 + host.Length + 2, request.Length);
        Assert.Equal((byte)1, request[0]);
        Assert.Equal((byte)0x03, request[1]);
        Assert.Equal(host, request[3..(3 + host.Length)].ToArray());
        Assert.Equal(DeepVerifyConstants.StunPort, (request[^2] << 8) | request[^1]);
    }

    [Fact]
    public void TunnelConnectTargetIsThePinnedCoreUotV2MagicAddress()
    {
        // common/uot.Router serves exactly this destination from the HTTP inbound.
        Assert.Equal("sp.v2.udp-over-tcp.arpa", VerificationProxy.DatagramMagicAddress);
        Assert.NotEqual("sp.udp-over-tcp.arpa", VerificationProxy.DatagramMagicAddress);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0 })]
    [InlineData(new byte[] { 0x08, 0x01 })]
    [InlineData(new byte[] { 0x08, 0x00 })]
    [InlineData(new byte[] { 0x00, 0x04, 0x01, 0x02 })]
    [InlineData(new byte[] { 0x00 })]
    public async Task UotFrameReadStaysBounded(byte[] stream)
    {
        using var source = new MemoryStream(stream);
        Assert.Null(await DeepVerifyProbe.ReadUotFrameAsync(source,
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UotFrameReadReturnsTheAttributedPayload()
    {
        using var source = new MemoryStream(new byte[] { 0x00, 0x03, 0xaa, 0xbb, 0xcc });

        var frame = await DeepVerifyProbe.ReadUotFrameAsync(source, TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 0xaa, 0xbb, 0xcc }, frame);
    }

    [Fact]
    public void EmbeddedConfigIsTheAuthenticatedProxyInboundOnly()
    {
        var entry = VlessDeepVerifierTests.CleanVlessEntry();
        var config = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(entry,
            new VerificationProxy(10808), embedded: true))!.AsObject();

        var inbound = Assert.Single(config["inbounds"]!.AsArray());
        Assert.Equal("http", inbound!["type"]!.GetValue<string>());
        Assert.Equal("127.0.0.1", inbound["listen"]!.GetValue<string>());
        Assert.True(inbound["tls"]!["enabled"]!.GetValue<bool>());
        Assert.NotNull(inbound["users"]);
    }

    [Fact]
    public void EmbeddedConfigRefusesASeparateDatagramListener()
    {
        var entry = VlessDeepVerifierTests.CleanVlessEntry();

        Assert.Throws<InvalidOperationException>(() => VlessDeepVerifier.BuildSingleOutboundConfig(
            entry, new VerificationProxy(10808), embedded: true, udpPort: 10809));
    }

    [Fact]
    public void DesktopSelectionConfigKeepsItsDirectDatagramInbound()
    {
        var config = JsonNode.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(
            VlessDeepVerifierTests.CleanVlessEntry(), new VerificationProxy(10808), udpPort: 10809))!;

        var inbounds = config["inbounds"]!.AsArray();
        Assert.Equal(2, inbounds.Count);
        Assert.Equal("direct", inbounds[1]!["type"]!.GetValue<string>());
        Assert.Equal("127.0.0.1", inbounds[1]!["listen"]!.GetValue<string>());
    }

    [Fact]
    public void AndroidSelectionProbeUsesTheTunnelAndNeverAllocatesALocalDatagramListener()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(),
            "VPNRouter.Android", "AndroidFreeConfigDeepVerifier.cs"));

        Assert.DoesNotContain("FindFreeUdpPort", source, StringComparison.Ordinal);
        Assert.DoesNotContain("udpPort", source, StringComparison.Ordinal);
        Assert.Contains("ProbeForSelectionOverTunnelAsync", source, StringComparison.Ordinal);
        Assert.Contains("embedded: true", source, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "VPNRouter.sln")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
