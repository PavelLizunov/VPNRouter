using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

// The desktop Connect retry loop owns replacement selection until its own attempt reaches a
// terminal result. While it does, Core's pre-start and post-start failover must not choose a
// different outbound, including a row the loop already excluded.
public sealed class AutoFailoverReplacementOwnershipTests
{
    private static AppSettings SubscribeWith(params string[] names)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.Vless.ActiveServer = names[0];
        settings.App.ActiveSubscriptionServer = names[0];
        settings.App.Subscriptions.Add(new SubscriptionEntry
        {
            Name = "main",
            Url = "https://example.com/sub",
            Enabled = true,
            Servers = names.Select((name, index) => new VlessServerEntry
            {
                Name = name,
                Server = $"1.2.3.{index + 1}",
                Port = 443,
                Uuid = $"uuid-{index + 1}",
            }).ToList(),
        });
        return settings;
    }

    [Fact]
    public async Task CallerOwnedSelection_KeepsTheCurrentExitAndNeverRestarts()
    {
        var settings = SubscribeWith("srv-1", "srv-2");
        var store = new InMemorySettingsStore();
        var restarts = 0;
        var engine = new AutoFailoverEngine(settings, new ConfigSanityCheck(),
            restart: _ => { restarts++; return Task.FromResult(true); }, store: store)
        {
            ReplacementSelectionDeferred = () => true,
        };

        var outcome = await engine.HandleDeadConfigAsync("dead", CancellationToken.None);

        Assert.False(outcome.Switched);
        Assert.Null(outcome.NewActiveServer);
        Assert.Null(outcome.UserFacingMessage);
        Assert.Equal(0, restarts);
        Assert.Equal("srv-1", settings.Vless.ActiveServer);
        Assert.Equal("srv-1", settings.App.ActiveSubscriptionServer);
        Assert.Equal(0, store.SaveCount);
    }

    [Fact]
    public async Task ReleasedSelection_SwitchesAgain()
    {
        var settings = SubscribeWith("srv-1", "srv-2");
        var store = new InMemorySettingsStore();
        var restarts = 0;
        var engine = new AutoFailoverEngine(settings, new ConfigSanityCheck(),
            restart: _ => { restarts++; return Task.FromResult(true); }, store: store)
        {
            ReplacementSelectionDeferred = () => false,
        };

        var outcome = await engine.HandleDeadConfigAsync("dead", CancellationToken.None);

        Assert.True(outcome.Switched);
        Assert.Equal("srv-2", outcome.NewActiveServer);
        Assert.Equal(1, restarts);
        Assert.Equal("srv-2", settings.Vless.ActiveServer);
    }
}
