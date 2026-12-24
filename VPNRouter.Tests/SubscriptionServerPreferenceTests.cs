using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class SubscriptionServerPreferenceTests
{
    [Fact]
    public async Task ManualPinKeepsTheExactRowOrReportsItMissing()
    {
        var sibling = Row("same", "same.invalid", "ws");
        var pinned = Row("same", "same.invalid");
        var manual = Row("manual", "manual.invalid");
        var settings = SubscriptionSettings(sibling, pinned);
        settings.Vless.Servers = [manual];
        settings.App.SubscriptionPreference = new()
        {
            FeedId = settings.App.Subscriptions[0].Id,
            RowKey = SubscriptionEntry.RowKey(pinned),
        };
        settings = VpnEngine.CopySessionSettings(settings);
        Assert.Equal(settings.App.SubscriptionPreference?.RowKey,
            SubscriptionEntry.RowKey(Assert.Single(VlessServersResolver.GetActiveServers(settings))));
        Assert.Equal(2, VlessServersResolver.Resolve(settings).Count);
        var store = new InMemorySettingsStore();
        var failover = new AutoFailoverEngine(settings, new ConfigSanityCheck(), store: store);
        Assert.False((await failover.HandleDeadConfigAsync("dead", TestContext.Current.CancellationToken)).Switched);
        Assert.Equal(0, store.SaveCount);

        settings.App.Subscriptions[0].Servers.RemoveAt(1);
        Assert.Empty(VlessServersResolver.Resolve(settings));
        Assert.Empty(VlessServersResolver.GetActiveServers(settings));
    }

    private static AppSettings SubscriptionSettings(params VlessServerEntry[] servers)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [new() { Servers = [.. servers] }];
        settings.Vless.AutoSelectBestServer = true;
        return settings;
    }

    private static VlessServerEntry Row(string name, string host, string transport = "") => new()
    {
        Name = name,
        Server = host,
        Port = 443,
        Security = "none",
        Uuid = "00000000-0000-4000-8000-000000000001",
        Transport = new() { Type = transport },
    };
}
