using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class ConfigGeneratorDnsTunnelTests
{
    private static VlessServerEntry Supported() => new()
    {
        Name = "Shared name",
        Server = "vless.example.org",
        Port = 443,
        Security = "none",
        Uuid = "11111111-1111-1111-1111-111111111111",
    };

    private static VlessServerEntry Retired()
    {
        var row = Supported();
        row.Protocol = "dns-tunnel";
        row.Server = row.DnsDomain = "retired.example.org";
        return row;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Generate_PersistedLoneRetiredRow_RefusesToGenerate(bool lostProtocol)
    {
        var retired = Retired();
        if (lostProtocol) retired.Protocol = "vless";
        var saved = new AppSettings { Vless = new() { Servers = [retired], ActiveServer = retired.Name } };
        saved.App.BypassRussianTraffic = false;
        var settings = SettingsLoader.Copy(saved);

        Assert.Empty(VlessServersResolver.Resolve(settings));
        Assert.Single(settings.Vless.Servers);
        var error = Assert.Throws<InvalidOperationException>(() =>
            ConfigGenerator.Generate(new Profile(), [], settings));
        Assert.Contains("dns-tunnel", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(retired.Name, settings.Vless.ActiveServer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resolve_MixedFeedWithSavedRetiredSelection_KeepsSupportedRowWithoutRebinding(bool exact)
    {
        var supported = Supported();
        var retired = Retired();
        var feed = new SubscriptionEntry { Url = "https://example.org/feed", Servers = [supported, retired] };
        var key = exact ? SubscriptionEntry.RowKey(retired) : null;
        var saved = new AppSettings
        {
            App = new()
            {
                ConfigMode = "subscribe", BypassRussianTraffic = false, Subscriptions = [feed],
                ActiveSubscriptionServer = retired.Name, ActiveSubscriptionId = feed.Id, ActiveSubscriptionRow = key,
            },
        };
        var settings = SettingsLoader.Copy(saved);

        var available = Assert.Single(VlessServersResolver.Resolve(settings));
        Assert.Equal(supported.Server, available.Server);
        Assert.Equal(2, settings.App.Subscriptions[0].Servers.Count);
        Assert.Empty(VlessServersResolver.GetActiveServers(settings));
        var error = await Assert.ThrowsAsync<UnsupportedServerOptionException>(() =>
            SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: false, ct: TestContext.Current.CancellationToken));
        Assert.Contains("dns-tunnel", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(key, settings.App.ActiveSubscriptionRow);
        Assert.Equal(retired.Name, settings.App.ActiveSubscriptionServer);

        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(available);
        Assert.Single(VlessServersResolver.Resolve(settings));
        var config = ConfigGenerator.Generate(new Profile(), [], settings);
        Assert.Equal(supported.Server, Assert.Single(config.Outbounds, outbound => outbound.Tag == "proxy").Server);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Generate_NormalVless_NoSlipstreamExclusion(bool hasResidualDnsSettings)
    {
        var entry = Supported();
        if (hasResidualDnsSettings) entry.DnsResolvers = ["192.0.2.10:53"];
        var settings = new AppSettings
        {
            App = new() { RoutingMode = "full", BypassRussianTraffic = false },
            Vless = new() { Servers = [entry], ActiveServer = entry.Name },
        };

        Assert.Single(VlessServersResolver.Resolve(settings));
        var config = ConfigGenerator.Generate(new Profile(), ["Discord.exe"], settings);

        Assert.Equal(entry.Server, Assert.Single(config.Outbounds, outbound => outbound.Tag == "proxy").Server);
        Assert.DoesNotContain(config.Route.Rules, rule =>
            rule.ProcessName?.Any(name => Path.GetFileNameWithoutExtension(name) == "slipstream-client") == true);
    }
}
