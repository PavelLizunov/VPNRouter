using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

internal static class AndroidServerProbeBatch
{
    // Count only this run's confirmed replies. A cancelled or superseded run has no final total.
    internal static async Task<int?> CountRepliesAsync<T>(IEnumerable<T> rows,
        Func<T, CancellationToken, Task<ServerProbeResult>> probe, Func<bool> current,
        Action<T, ServerProbeResult, int> publish, CancellationToken token)
    {
        int done = 0, replies = 0;
        await RunAsync(rows, async row =>
        {
            if (!current()) return;
            ServerProbeResult result;
            try { result = await probe(row, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch { result = new ServerProbeResult(ServerProbeStatus.Unreachable, 0, null); }
            if (token.IsCancellationRequested || !current()) return;
            if (result.IsVerified) Interlocked.Increment(ref replies);
            publish(row, result, Interlocked.Increment(ref done));
        }, token);
        return token.IsCancellationRequested || !current() ? null : replies;
    }

    // Keep the caller's UI context for result publication. A queued waiter can
    // observe cancellation before it acquires a slot, even if every probe handles it.
    internal static async Task RunAsync<T>(IEnumerable<T> rows, Func<T, Task> probe, CancellationToken token)
    {
        using var slots = new SemaphoreSlim(4);
        try
        {
            await Task.WhenAll(rows.Select(async row =>
            {
                await slots.WaitAsync(token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    await probe(row);
                }
                finally { slots.Release(); }
            }));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
