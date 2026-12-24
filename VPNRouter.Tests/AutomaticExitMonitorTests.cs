using System.Collections.Concurrent;
using Serilog;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class AutomaticExitMonitorTests
{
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
