using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class ServerUriParserDnsTunnelTests
{
    [Theory]
    [InlineData("dns-tunnel://old-profile")]
    [InlineData(" DNS-TUNNEL://old-profile ")]
    public void Parse_RetiredUri_ReportsUnsupportedTransport(string uri)
    {
        Assert.False(ServerUriParser.IsSupportedScheme(uri.Trim()));
        var error = Assert.Throws<UnsupportedServerOptionException>(() => ServerUriParser.Parse(uri));
        Assert.Equal("dns-tunnel", error.Option);
        Assert.DoesNotContain("old-profile", error.Message);
    }

    [Fact]
    public void ParseBody_WithRetiredLink_RetainsSupportedPeer()
    {
        const string body = """
            dns-tunnel://old-profile#Shared
            vless://11111111-1111-1111-1111-111111111111@vless.example.org:443?security=none#Shared
            """;

        var row = Assert.Single(SubscriptionFetcher.ParseBody(body));
        Assert.Equal("vless", row.Protocol);
        Assert.Equal("Shared", row.Name);
    }
}
