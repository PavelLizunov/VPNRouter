using VPNRouter.Android;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidServerProbeBatchTests
{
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
