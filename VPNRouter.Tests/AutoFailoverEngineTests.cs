using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public class AutoFailoverEngineTests
{
    private readonly InMemorySettingsStore _store = new();

    private static AppSettings BuildSubscribeSettings(
        string activeServer = "active-1",
        params (string name, string server)[] subscriptionServers)
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.Vless.ActiveServer = activeServer;
        settings.App.ActiveSubscriptionServer = activeServer;

        var sub = new SubscriptionEntry
        {
            Name = "main",
            Url = "https://example.com/sub",
            Enabled = true,
            Servers = subscriptionServers
                .Select(t => new VlessServerEntry
                {
                    Name = t.name,
                    Server = t.server,
                    Port = 443,
                    Uuid = "00000000-0000-0000-0000-000000000001",
                })
                .ToList(),
        };
        settings.App.Subscriptions.Add(sub);
        return settings;
    }

    [Fact]
    public async Task ExactSelectionCannotSwitchUntilItsConnectionIsConfirmed()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "generated";
        settings.Vless.ActiveServer = "checked";
        settings.Vless.Servers =
        [
            new() { Name = "checked", Server = "192.0.2.10", UseAsSingleOutbound = true },
            new() { Name = "alternative", Server = "192.0.2.11" }
        ];
        bool confirmed = false;
        var failover = new AutoFailoverEngine(settings, new ConfigSanityCheck(), store: _store)
        {
            IsSelectionConfirmed = () => confirmed
        };
        var ct = TestContext.Current.CancellationToken;

        Assert.False((await failover.HandleDeadConfigAsync("failed", ct)).Switched);
        Assert.Equal("checked", settings.Vless.ActiveServer);
        Assert.Empty(failover.TriedServers);
        Assert.Equal(0, _store.SaveCount);

        confirmed = true;
        Assert.True((await failover.HandleDeadConfigAsync("failed", ct)).Switched);
        Assert.Equal("alternative", settings.Vless.ActiveServer);
    }

    [Fact]
    public async Task PicksNextSubscriptionServer()
    {
        var settings = BuildSubscribeSettings(
            activeServer: "srv-1",
            ("srv-1", "1.2.3.1"),
            ("srv-2", "1.2.3.2"),
            ("srv-3", "1.2.3.3"));

        var sanity = new ConfigSanityCheck();
        var engine = new AutoFailoverEngine(settings, sanity, store: _store);

        var outcome = await engine.HandleDeadConfigAsync("test dead reason", TestContext.Current.CancellationToken);

        Assert.True(outcome.Switched);
        Assert.Equal("srv-2", outcome.NewActiveServer);
        Assert.Equal("srv-2", settings.Vless.ActiveServer);
        Assert.Equal("srv-2", settings.App.ActiveSubscriptionServer);
    }

    [Fact]
    public async Task StopsAfter3Attempts()
    {
        var settings = BuildSubscribeSettings(
            activeServer: "srv-1",
            ("srv-1", "1.2.3.1"),
            ("srv-2", "1.2.3.2"),
            ("srv-3", "1.2.3.3"),
            ("srv-4", "1.2.3.4"),
            ("srv-5", "1.2.3.5"));

        var sanity = new ConfigSanityCheck();
        var engine = new AutoFailoverEngine(settings, sanity, store: _store);

        var ct = TestContext.Current.CancellationToken;
        for (int i = 0; i < AutoFailoverEngine.MaxAttempts; i++)
        {
            var ok = await engine.HandleDeadConfigAsync($"dead-{i}", ct);
            Assert.True(ok.Switched, $"Attempt {i + 1} should have switched");
        }

        var fourth = await engine.HandleDeadConfigAsync("dead-4", ct);
        Assert.False(fourth.Switched);
        Assert.NotNull(fourth.UserFacingMessage);
        Assert.Contains(fourth.UserFacingMessage!, new[]
        {
            Strings.FailoverAllServersDown(engine.TriedServers.Count, "ru"),
            Strings.FailoverAllServersDown(engine.TriedServers.Count, "en"),
        });
    }

    [Fact]
    public async Task NoSwitchInCustomMode()
    {
        var settings = BuildSubscribeSettings(
            activeServer: "srv-1",
            ("srv-1", "1.2.3.1"),
            ("srv-2", "1.2.3.2"));
        settings.App.ConfigMode = "custom";

        var sanity = new ConfigSanityCheck();
        var engine = new AutoFailoverEngine(settings, sanity, store: _store);

        var outcome = await engine.HandleDeadConfigAsync("test", TestContext.Current.CancellationToken);

        Assert.False(outcome.Switched);
        Assert.Null(outcome.NewActiveServer);
        Assert.NotNull(outcome.UserFacingMessage);
        Assert.Contains(outcome.UserFacingMessage!, new[]
        {
            Strings.FailoverCustomConfigUnusableFor("ru"),
            Strings.FailoverCustomConfigUnusableFor("en"),
        });
        Assert.Equal("srv-1", settings.Vless.ActiveServer);
    }
}
