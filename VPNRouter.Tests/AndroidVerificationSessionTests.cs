using VPNRouter.Android;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public class AndroidVerificationSessionTests
{
    [Fact]
    public async Task CandidateStartupFailure_IsReportedAfterCloseAndSkipsTheProbe()
    {
        var nativeFailure = new InvalidOperationException("native startup failed");
        var closed = false;

        var failure = await Assert.ThrowsAsync<AndroidVerificationSession.CandidateStartupException>(() =>
            AndroidVerificationSession.RunAsync<bool>(() => throw nativeFailure, () => { }, () => closed = true,
                () => throw new InvalidOperationException("unexpected probe"), CancellationToken.None,
                ex => ReferenceEquals(ex, nativeFailure)));

        Assert.True(closed);
        Assert.Same(nativeFailure, failure.InnerException);
    }

    [Fact]
    public async Task CandidateStartupWithCleanupPending_PreservesTheCleanupFailure()
    {
        var cleanupFailure = new InvalidOperationException("native engine cleanup pending");
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => AndroidVerificationSession.RunAsync(
            () => throw new InvalidOperationException("native startup failed"), () => { }, () => throw cleanupFailure,
            () => Task.FromResult(false), CancellationToken.None, _ => true));

        Assert.Same(cleanupFailure, failure);
    }

    [Fact]
    public async Task CancelDuringStartup_WakesItsWaitAndSkipsTheProbe()
    {
        using var source = new CancellationTokenSource();
        using var stopRequested = new ManualResetEventSlim();
        var starting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probed = false;
        var closed = false;

        var attempt = Task.Run(() => AndroidVerificationSession.RunAsync(
            () =>
            {
                starting.SetResult();
                if (!stopRequested.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                throw new InvalidOperationException("Java wait interrupted");
            },
            stopRequested.Set, () => closed = true, () =>
            {
                probed = true;
                return Task.FromResult(true);
            }, source.Token));

        await starting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Cancel();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempt);
        Assert.Equal(source.Token, error.CancellationToken);
        Assert.True(closed);
        Assert.False(probed);
    }

    [Fact]
    public async Task CancelDuringFinalClose_DiscardsTheSuccessfulProbe()
    {
        using var source = new CancellationTokenSource();
        var stopRequested = false;
        var probeFinished = false;

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AndroidVerificationSession.RunAsync(
            () => { }, () => stopRequested = true, () =>
            {
                Assert.True(probeFinished);
                source.Cancel();
            }, () =>
            {
                probeFinished = true;
                return Task.FromResult(true);
            }, source.Token));

        Assert.True(stopRequested);
        Assert.Equal(source.Token, error.CancellationToken);
    }
}
