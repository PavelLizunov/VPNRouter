using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

// One instance per accepted health policy. The health tick only schedules work.
// Stop/Apply can invalidate an entire round without waiting on network I/O.
internal sealed class AutomaticExitMonitor(ILogger logger)
{
    private CancellationTokenSource? _round;
    private SingBoxManager.RuntimeIdentity _runtime;
    private int _misses;
    private long _nextSearch;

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
            _misses = 0;
            _nextSearch = 0;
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
        if (working)
        {
            bool recovered = _misses > 0;
            _misses = 0;
            _nextSearch = 0;
            return recovered;
        }
        if (++_misses < 2 || waitingForPair || now < _nextSearch) return false;
        _nextSearch = now + Math.Min(120_000, 15_000L << Math.Min(3, _misses - 2));
        return true;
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
        IReadOnlyCollection<string>? rejected = null)
    {
        var preference = SubscriptionServerPreference.For(settings.App);
        if (preference?.IsAutomatic() != true || preference.Preferred(settings.App) is not { } active) return null;
        var activeKey = SubscriptionEntry.AutoSelectOutboundKey(active.Server);
        var pool = preference.Candidates(settings.App.Subscriptions)
            .Where(row => !row.Feed.CacheRejected && SubscriptionEntry.AutoSelectOutboundKey(row.Server) != activeKey)
            .DistinctBy(row => SubscriptionEntry.AutoSelectOutboundKey(row.Server))
            .OrderBy(row => rejected?.Contains(SubscriptionEntry.RowKey(row.Server)) == true)
            .ThenByDescending(row => ProviderAutoHints.Shared.Priority(row.Feed, row.Server)).ToArray();
        if (pool.Length == 0) return null;

        SubscriptionServerPreference Choice(int index) => new()
        {
            Automatic = true, FeedId = pool[index].Feed.Id, RowKey = SubscriptionEntry.RowKey(pool[index].Server)
        };
        ct.ThrowIfCancellationRequested();
        // Super-strict permits only the protected replacement's own proxy check.
        if (settings.App.SuperStrictMode) return Choice(0);

        using var search = CancellationTokenSource.CreateLinkedTokenSource(ct);
        int winner = -1;
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, pool.Length),
                new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = search.Token },
                async (index, token) =>
                {
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                    attempt.CancelAfter(TimeSpan.FromSeconds(6));
                    try
                    {
                        var result = await verify(pool[index].Server, attempt.Token).ConfigureAwait(false);
                        if (result is { Ok: true, HttpLatencyMs: > 0 } && !attempt.IsCancellationRequested &&
                            Interlocked.CompareExchange(ref winner, index, -1) == -1)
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
        return winner < 0 ? null : Choice(winner);
    }
}
