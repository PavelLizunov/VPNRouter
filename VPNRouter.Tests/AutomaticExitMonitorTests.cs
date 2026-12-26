using System.Collections.Concurrent;
using Serilog;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class AutomaticExitMonitorTests
{
    [Fact]
    public async Task ABlockedDestinationDoesNotRetireAWorkingProxy()
    {
        var urls = new List<string>();
        var api = new FakeSingBoxApi
        {
            ProxyDelayForUrl = url =>
            {
                urls.Add(url);
                return url == DeepVerifyConstants.ProbeUrl ? 25 : null;
            }
        };
        Assert.True(await AutomaticExitMonitor.ProbeAsync(api, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { DeepVerifyConstants.NoContentProbeUrl, DeepVerifyConstants.ProbeUrl }, urls);
        Assert.All(api.Calls, call => Assert.Equal("proxy", call.Detail));
        api.ProxyDelayForUrl = _ => 0;
        Assert.False(await AutomaticExitMonitor.ProbeAsync(api, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void RequiresConsecutiveFailuresWaitsForBothPathsAndBacksOffWithoutLatching()
    {
        var monitor = new AutomaticExitMonitor(Log.Logger);
        Assert.False(monitor.Record(false, false, 0));
        Assert.True(monitor.Record(true, false, 1000));
        Assert.False(monitor.Record(false, false, 2000));
        Assert.False(monitor.Record(false, true, 3000));
        Assert.True(monitor.Record(false, false, 4000));
        Assert.False(monitor.Record(false, false, 5000));
        Assert.True(monitor.Record(false, false, 150000));
        Assert.True(monitor.Record(true, false, 151000));
        Assert.False(monitor.Record(false, false, 152000));
        Assert.True(monitor.Record(false, false, 153000));
    }

    [Fact]
    public async Task SearchesBeyondDeadHeadSkipsMirrorsAndDoesNotMutateTheActiveSelection()
    {
        var settings = Fixture();
        var seen = new ConcurrentBag<string>();
        var choice = await AutomaticExitMonitor.FindAlternativeAsync(settings, (row, _) =>
        {
            seen.Add(row.Server);
            if (row.Server == "broken.invalid") throw new IOException();
            return Task.FromResult(new DeepVerifyResult(true, row.Server == "good.invalid" ? 17 : 0, null, null));
        }, TestContext.Current.CancellationToken);
        Assert.NotNull(choice);
        Assert.True(choice.IsAutomatic());
        Assert.Equal("good.invalid", choice.Preferred(settings.App)?.Server.Server);
        Assert.Equal("active.invalid", settings.App.SubscriptionPreference!.Preferred(settings.App)?.Server.Server);
        Assert.DoesNotContain("active.invalid", seen);
        Assert.DoesNotContain("disabled.invalid", seen);
        Assert.DoesNotContain("rejected.invalid", seen);
        Assert.Contains("good.invalid", seen);
    }

    [Fact]
    public async Task ManualPinAndSuperStrictNeverUseIndependentProbes()
    {
        var settings = Fixture();
        var ct = TestContext.Current.CancellationToken;
        settings.App.SubscriptionPreference!.Automatic = false;
        Assert.Null(await AutomaticExitMonitor.FindAlternativeAsync(settings, (_, _) => throw new Exception(), ct));
        settings.App.SubscriptionPreference.Automatic = true;
        settings.App.SuperStrictMode = true;
        var probes = 0;
        var choice = await AutomaticExitMonitor.FindAlternativeAsync(settings, (_, _) =>
        {
            Interlocked.Increment(ref probes);
            throw new Exception();
        }, ct);
        Assert.Equal(0, probes);
        Assert.NotNull(choice);
        Assert.NotEqual("active.invalid", choice.Preferred(settings.App)?.Server.Server);
    }

    [Fact]
    public void AutomaticRouteRequiresTheSameUniqueHopEvenWhenTheExitKeyIsUnchanged()
    {
        var key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var exit = VlessUriParser.Parse($"vless://{Guid.NewGuid():D}@192.0.2.1:443?security=reality&type=tcp&pbk={key}" +
            "&sid=1234&sni=edge.example&detour=hop&outbound=exit#North%20VLESS%20~test");
        exit.DirectIpv6 = "2001:db8::11";
        var hop = VlessUriParser.Parse($"vless://{Guid.NewGuid():D}@192.0.2.2:443?security=none&outbound=hop#Entry");
        var settings = new AppSettings();
        var feed = new SubscriptionEntry { Servers = [exit, hop] };
        settings.App.Subscriptions = [feed];
        DualStackRoutes.BindHops(feed.Servers);
        Assert.Same(hop, exit.PairHop);
        var rowKey = SubscriptionEntry.RowKey(exit);
        AutomaticExitRoutes.Route? Find(AppSettings current) =>
            new AutomaticExitRoutes(current.App.Subscriptions).Find(feed.Id, rowKey);
        var accepted = Assert.IsType<AutomaticExitRoutes.Route>(Find(settings));
        var copy = SettingsLoader.Copy(settings);
        Assert.True(accepted.Matches(Assert.IsType<AutomaticExitRoutes.Route>(Find(copy))));
        var rows = copy.App.Subscriptions[0].Servers;
        rows[1].Server = "192.0.2.3";
        Assert.Equal(rowKey, SubscriptionEntry.RowKey(rows[0]));
        Assert.False(accepted.Matches(Assert.IsType<AutomaticExitRoutes.Route>(Find(copy))));
        rows.Add(rows[1].CopyRoute());
        Assert.Null(Find(copy));
    }

    [Fact]
    public async Task SuccessfulProbeCannotReturnARouteRemovedWhileCheckingIt()
    {
        var settings = Fixture();
        var feed = settings.App.Subscriptions[^1];
        feed.Servers = [feed.Servers[0], feed.Servers[^1]];
        var current = true;
        var choice = await AutomaticExitMonitor.FindAlternativeAsync(settings, (_, _) =>
        {
            current = false;
            return Task.FromResult(new DeepVerifyResult(true, 25, null, null));
        }, TestContext.Current.CancellationToken, available: _ => current);
        Assert.False(current);
        Assert.Null(choice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetriesEveryExitInOrderAfterTheWholePoolWasRejected(bool superStrict)
    {
        var settings = Fixture();
        settings.App.SuperStrictMode = superStrict;
        var feed = settings.App.Subscriptions[^1];
        feed.Servers = [feed.Servers[0], feed.Servers[2], feed.Servers[^1]];
        var rejected = new Dictionary<(string Feed, string Row), long>();
        long order = 0;
        var probed = new ConcurrentBag<VlessServerEntry>();
        Task<SubscriptionServerPreference?> Next(CancellationToken ct) =>
            AutomaticExitMonitor.FindAlternativeAsync(settings, (server, _) =>
            {
                probed.Add(server);
                return Task.FromResult(new DeepVerifyResult(true, 25, null, null));
            }, ct, rejected);

        // The first two probes can race. Seed the first rejected replacement.
        rejected[(feed.Id, SubscriptionEntry.RowKey(feed.Servers[1]))] = ++order;
        foreach (var index in new[] { 2, 1, 2 })
        {
            var choice = Assert.IsType<SubscriptionServerPreference>(await Next(TestContext.Current.CancellationToken));
            Assert.Same(feed.Servers[index], choice.Preferred(settings.App)?.Server);
            if (superStrict) Assert.Empty(probed);
            else Assert.Same(feed.Servers[index], Assert.Single(probed));
            probed.Clear();
            rejected[(choice.FeedId!, choice.RowKey!)] = ++order;
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Next(new CancellationToken(canceled: true)));
        Assert.Same(feed.Servers[0], settings.App.SubscriptionPreference!.Preferred(settings.App)?.Server);
    }

    [Fact]
    public async Task StopDiscardsLateSuccessAndAllDeadNeverPicksBlindly()
    {
        var settings = Fixture();
        var ct = TestContext.Current.CancellationToken;
        Assert.Null(await AutomaticExitMonitor.FindAlternativeAsync(settings,
            (_, _) => Task.FromResult(DeepVerifyResult.Failed("offline")), ct));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AutomaticExitMonitor.FindAlternativeAsync(settings, (_, _) =>
            {
                stop.Cancel();
                return Task.FromResult(new DeepVerifyResult(true, 25, null, null));
            }, stop.Token));
    }

    private static AppSettings Fixture()
    {
        static VlessServerEntry Row(string host) => new()
        {
            Name = host, Server = host, Port = 443, Security = "none", Uuid = "fixture"
        };
        var active = Row("active.invalid");
        var mirror = Row("active.invalid");
        mirror.Name = "mirror";
        var source = new SubscriptionEntry
        {
            Servers = [active, mirror, Row("broken.invalid"),
                .. Enumerable.Range(1, 9).Select(i => Row($"dead-{i}.invalid")), Row("good.invalid")]
        };
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions =
        [
            new() { Enabled = false, Servers = [Row("disabled.invalid")] },
            new() { CacheRejected = true, Servers = [Row("rejected.invalid")] },
            source
        ];
        settings.App.SubscriptionPreference = new()
        {
            Automatic = true, FeedId = source.Id, RowKey = SubscriptionEntry.RowKey(active)
        };
        return settings;
    }
}
