using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class SubscriptionFetcherPlaceholderTests
{
    private const string PlaceholderPubkey =
        "DnT9hIvt5QEx07unHUeXbWxN4Qo1gnecN4p0s62nckU";

    private const string CleanVless1 =
        "vless://uuid1@server1.example:443?security=tls&type=tcp&flow=xtls-rprx-vision#clean1";

    private static string PlaceholderVless(int i) =>
        $"vless://uuid-bad-{i}@bad{i}.example:443?security=reality&sni=yahoo.com&fp=firefox" +
        $"&pbk={PlaceholderPubkey}&sid=78ca7952&spx=/&type=tcp&flow=xtls-rprx-vision&encryption=none#bad{i}";

    [Fact]
    public void ParseBody_OneCleanOnePlaceholder_DropsPlaceholder()
    {
        var body = $"{CleanVless1}\n{PlaceholderVless(1)}\n";

        var result = SubscriptionFetcher.ParseBody(body);

        Assert.Single(result);
        Assert.Equal("server1.example", result[0].Server);
    }
}
