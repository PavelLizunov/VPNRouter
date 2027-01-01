using VPNRouter.Android;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.FreeConfigs;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidServerProbeBatchTests
{
    [Fact]
    public void SearchPublishesSavedResultsOnlyAfterWritingTheVerifiedBatch()
    {
        static FreeConfigEntry Verified(string id) =>
            new() { Id = id, Status = FreeConfigStatus.Verified, RawUri = "example" };
        var original = Verified("old");
        var saved = new List<FreeConfigEntry> { original };
        var replacement = Verified("OLD");
        var extra = Verified("new");
        Assert.True(AndroidPublicServers.TryKeep(saved, [], _ => throw new InvalidOperationException()));
        Assert.False(AndroidPublicServers.TryKeep(saved, [replacement, extra], rows =>
        {
            Assert.Same(original, Assert.Single(saved));
            Assert.Equal(new[] { replacement, extra }, rows);
            return false;
        }));
        Assert.Same(original, Assert.Single(saved));
        extra.RequiresSavedRecheck = true;
        Assert.False(AndroidPublicServers.TryKeep(saved, [extra], _ => throw new InvalidOperationException()));
        extra.RequiresSavedRecheck = false;
        Assert.True(AndroidPublicServers.TryKeep(saved, [replacement, extra], _ => true));
        Assert.Equal(new[] { replacement, extra }, saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RemovingSavedServersRequiresCurrentTargetsAndSuccessfulWrite(bool clearAll)
    {
        var one = new FreeConfigEntry { Id = "one" };
        var two = new FreeConfigEntry { Id = "two" };
        var rows = new List<FreeConfigEntry> { one, two };
        var snapshot = rows.ToArray();
        var target = clearAll ? null : one;
        Assert.False(AndroidPublicServers.TryRemove(rows, snapshot, target, _ => false));
        Assert.Equal(snapshot, rows);
        rows[0] = new FreeConfigEntry { Id = one.Id };
        Assert.False(AndroidPublicServers.TryRemove(rows, snapshot, target, _ => throw new InvalidOperationException()));
        rows[0] = one;
        Assert.True(AndroidPublicServers.TryRemove(rows, snapshot, target, _ => true));
        if (clearAll) Assert.Empty(rows);
        else Assert.Same(two, Assert.Single(rows));
    }

    [Fact]
    public void AQuickResponseOrAFailedRecheckCannotEnablePublicConnect()
    {
        var entry = new FreeConfigEntry { Status = FreeConfigStatus.Ok, RawUri = "example", LatencyMs = 30 };
        Assert.False(AndroidPublicServers.CanConnect(entry));
        entry.Status = FreeConfigStatus.Verified;
        Assert.True(AndroidPublicServers.CanConnect(entry));
        entry.RequiresSavedRecheck = true;
        Assert.False(AndroidPublicServers.CanConnect(entry));
        entry.RequiresSavedRecheck = false;
        entry.LastVerifyFailedAt = DateTime.UtcNow;
        Assert.False(AndroidPublicServers.CanConnect(entry));
    }

    [Fact]
    public async Task SilentDatagramsAndImplausibleMeasurementsAreNotReplies()
    {
        ServerProbeResult[] probes =
        [
            new(ServerProbeStatus.Ok, 2000, TcpTlsProbe.UdpNoReplyNote),
            new(ServerProbeStatus.Slow, 1200, null),
            new(ServerProbeStatus.Implausible, 2, null),
            new(ServerProbeStatus.TlsFailed, 0, null),
            new(ServerProbeStatus.Ok, 32, null)
        ];
        var published = new List<int>();
        var replies = await AndroidServerProbeBatch.CountRepliesAsync(probes,
            (row, _) => Task.FromResult(row), () => true, (_, _, done) => published.Add(done), CancellationToken.None);
        Assert.Equal(2, replies);
        Assert.Equal(Enumerable.Range(1, probes.Length), published);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StaleOrCancelledCheck_DropsLateRepliesAndSummary(bool cancel)
    {
        using var stop = new CancellationTokenSource();
        bool current = true;
        int published = 0;
        var replies = await AndroidServerProbeBatch.CountRepliesAsync(Enumerable.Range(1, 8),
            (row, _) =>
            {
                if (row == 2)
                {
                    if (cancel) stop.Cancel();
                    else current = false;
                }
                return Task.FromResult(new ServerProbeResult(ServerProbeStatus.Ok, 23, null));
            }, () => current, (_, _, _) => published++, stop.Token);
        Assert.Null(replies);
        Assert.Equal(1, published);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task CancelDrainsRunningProbesAndSkipsWaitersBeforeRetry(int count)
    {
        using var stop = new CancellationTokenSource();
        int started = 0;
        int completed = 0;
        var servers = Enumerable.Range(0, count).ToList();
        var running = AndroidServerProbeBatch.RunAsync(servers, async _ =>
        {
            Interlocked.Increment(ref started);
            try { await Task.Delay(Timeout.Infinite, stop.Token); }
            finally { Interlocked.Increment(ref completed); }
        }, stop.Token);
        Assert.Equal(4, started);
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(4, started);
        Assert.Equal(4, completed);

        var retried = new List<int>();
        await AndroidServerProbeBatch.RunAsync(servers, i =>
        {
            retried.Add(i);
            return Task.CompletedTask;
        }, CancellationToken.None);
        Assert.Equal(servers, retried);
    }
}
