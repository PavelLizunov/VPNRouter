using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VPNRouter.Android;

internal static class AndroidServerProbeBatch
{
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
