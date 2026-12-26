using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

// One instance per accepted health policy. The health tick only schedules work.
// Stop/Apply can invalidate an entire round without waiting on network I/O.
internal sealed class AutomaticExitMonitor(ILogger logger)
{
    private CancellationTokenSource? _round;
    private SingBoxManager.RuntimeIdentity _runtime;
    // Carry only the retry budget across a rollback, never the old request or its token.
    internal sealed record RetryState(int Misses, long NextSearch);
    private volatile RetryState? _retry;
    internal RetryState? Retry => _retry;

    internal void RestoreRetry(RetryState retry, SingBoxManager.RuntimeIdentity runtime)
    {
        _runtime = runtime;
        _retry = retry;
    }

    internal void Stop()
    {
        try { _ = Volatile.Read(ref _round)?.CancelAsync(); }
        catch (ObjectDisposedException) { }
    }

    internal void Schedule(ISingBoxApi api, SingBoxManager manager, AppSettings settings,
        Func<AppSettings, SingBoxManager.RuntimeIdentity, bool, CancellationToken, Task> report)
    {
        if (Volatile.Read(ref _round) != null) return;
        var identity = manager.CaptureRuntimeIdentity();
        if (_runtime != identity)
        {
            _runtime = identity;
            _retry = null;
        }
        var paired = SubscriptionServerPreference.For(settings.App)?.Preferred(settings.App)?.Server.DirectIpv6 != null;
        var round = new CancellationTokenSource();
        _round = round;
        _ = Task.Run(async () =>
        {
            try
            {
                var ct = round.Token;
                var working = await ProbeAsync(api, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || !manager.IsRuntimeIdentityLive(identity)) return;
                if (Record(working, paired && manager.HasDualStackRoutes && !manager.BothPathsDown, Environment.TickCount64))
                    await report(settings, identity, working, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                logger.Warning("[Auto] Exit check failed ({Type})", ex.GetType().Name);
            }
            finally
            {
                Interlocked.CompareExchange(ref _round, null, round);
                round.Dispose();
            }
        });
    }

    internal bool Record(bool working, bool waitingForPair, long now)
    {
        var previous = _retry;
        if (working)
        {
            _retry = null;
            return previous != null;
        }
        var misses = Math.Min(5, (previous?.Misses ?? 0) + 1);
        var nextSearch = previous?.NextSearch ?? 0;
        var search = misses >= 2 && !waitingForPair && now >= nextSearch;
        if (search) nextSearch = now + (15_000L << (misses - 2));
        _retry = new(misses, nextSearch);
        return search;
    }

    internal static async Task<bool> ProbeAsync(ISingBoxApi api, CancellationToken ct)
    {
        foreach (var target in new[] { DeepVerifyConstants.NoContentProbeUrl, DeepVerifyConstants.ProbeUrl })
        {
            ct.ThrowIfCancellationRequested();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                var delay = await api.GetProxyDelayAsync("proxy", target, 3000, attempt.Token).ConfigureAwait(false);
                if (delay > 0 && !attempt.IsCancellationRequested) return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
        }
        ct.ThrowIfCancellationRequested();
        return false;
    }

    internal static async Task<SubscriptionServerPreference?> FindAlternativeAsync(AppSettings settings,
        Func<VlessServerEntry, CancellationToken, Task<DeepVerifyResult>> verify, CancellationToken ct,
        IReadOnlyDictionary<(string Feed, string Row), long>? rejected = null,
        Func<AutomaticExitRoutes.Route, bool>? available = null,
        IReadOnlyList<SubscriptionEntry>? candidateFeeds = null)
    {
        var preference = SubscriptionServerPreference.For(settings.App);
        if (preference?.IsAutomatic() != true || preference.Preferred(settings.App) is not { } active) return null;
        ct.ThrowIfCancellationRequested();
        // The running exit may have disappeared. Never treat the first fresh
        // candidate as the active exit just because the saved row is missing.
        var activeKey = SubscriptionEntry.AutoSelectOutboundKey(active.Server);
        var feeds = candidateFeeds ?? settings.App.Subscriptions;
        var routes = new AutomaticExitRoutes(feeds);
        bool IsCurrent(AutomaticExitRoutes.Route? route)
        {
            ct.ThrowIfCancellationRequested();
            var usable = route != null && available?.Invoke(route) != false;
            ct.ThrowIfCancellationRequested();
            return usable;
        }
        var batches = preference.Candidates(feeds)
            .Where(row => SubscriptionEntry.AutoSelectOutboundKey(row.Server) != activeKey)
            .Select(row => (row.Feed, row.Server, Route: routes.Find(row.Feed.Id, SubscriptionEntry.RowKey(row.Server))))
            .Where(row => IsCurrent(row.Route))
            .DistinctBy(row => SubscriptionEntry.AutoSelectOutboundKey(row.Server))
            // Probe new exits together. A previously rejected fast responder must
            // not race ahead of an untried exit or a less recently rejected one.
            .GroupBy(row => rejected?.GetValueOrDefault((row.Feed.Id, row.Route!.RowKey)) ?? 0)
            .OrderBy(batch => batch.Key).ToArray();
        ct.ThrowIfCancellationRequested();
        foreach (var batch in batches)
        {
            var pool = batch.OrderByDescending(row => ProviderAutoHints.Shared.Priority(row.Feed, row.Server)).ToArray();
            bool Available(int index) => IsCurrent(pool[index].Route);
            SubscriptionServerPreference Choice(int index) => new()
            {
                Automatic = true, FeedId = pool[index].Feed.Id, RowKey = pool[index].Route!.RowKey
            };
            ct.ThrowIfCancellationRequested();
            // Super-strict permits only the protected replacement's own proxy check.
            if (settings.App.SuperStrictMode)
            {
                for (var i = 0; i < pool.Length; ++i)
                    if (Available(i)) return Choice(i);
                continue;
            }

            using var search = CancellationTokenSource.CreateLinkedTokenSource(ct);
            int winner = -1;
            try
            {
                await Parallel.ForEachAsync(Enumerable.Range(0, pool.Length),
                    new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = search.Token },
                    async (index, token) =>
                    {
                        if (token.IsCancellationRequested || !Available(index)) return;
                        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                        attempt.CancelAfter(TimeSpan.FromSeconds(6));
                        try
                        {
                            var result = await verify(pool[index].Server, attempt.Token).ConfigureAwait(false);
                            if (result is { Ok: true, HttpLatencyMs: > 0 } && !attempt.IsCancellationRequested &&
                                Available(index) && Interlocked.CompareExchange(ref winner, index, -1) == -1)
                                await search.CancelAsync().ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (attempt.IsCancellationRequested) { }
                        catch (Exception ex)
                        {
                            Log.Debug("[Auto] Candidate check failed ({Type})", ex.GetType().Name);
                        }
                    }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (search.IsCancellationRequested) { }
            ct.ThrowIfCancellationRequested();
            if (winner >= 0 && Available(winner)) return Choice(winner);
        }
        return null;
    }
}
