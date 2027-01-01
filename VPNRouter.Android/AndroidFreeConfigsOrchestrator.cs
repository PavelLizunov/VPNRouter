using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using VPNRouter.Core.Services.FreeConfigs;
using Strings = VPNRouter.Core.Localization.Strings;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

internal sealed class AndroidFreeConfigsOrchestrator
{
    private readonly FreeConfigCache _cache;
    private readonly FreeConfigPoolFetcher _poolFetcher;
    private readonly FreeConfigTester _tester;
    private readonly AndroidFreeConfigDeepVerifier _deepVerifier;
    private readonly ILogger _logger;

    private List<FreeConfigEntry> _saved = new();

    private CancellationTokenSource? _cts;
    private Task? _loadSaved;

    public AndroidFreeConfigsOrchestrator(ILogger logger)
    {
        _logger = logger;
        _cache = new FreeConfigCache(logger);
        _poolFetcher = new FreeConfigPoolFetcher(logger);
        _tester = new FreeConfigTester
        {
            RequireTlsHandshake = true,
        };
        _deepVerifier = new AndroidFreeConfigDeepVerifier(logger);
    }

    public bool IsBusy => _cts != null;

    public IReadOnlyList<FreeConfigEntry> Saved => _saved;

    public event Action<string>? OnStatus;
    public event Action<int, int>? OnProgress;
    public event Action<FreeConfigEntry>? OnFound;
    public bool ReadFailed { get; private set; }

    public Task EnsureCacheLoadedAsync()
    {
        if (ReadFailed && _loadSaved?.IsCompleted == true) _loadSaved = null;
        return _loadSaved ??= LoadSavedAsync();
    }

    private async Task LoadSavedAsync()
    {
        try
        {
            var result = await Task.Run(_cache.ReadCache);
            ReadFailed = result.Reason is not (RecoveryReason.NotFound or RecoveryReason.Success);
            var now = DateTime.UtcNow;
            _saved = (result.Value?.Configs ?? []).Where(c => FreeConfigKeepPolicy.ShouldRetainInSavedList(c, now)).ToList();
            _logger.Information("[Android.FreeConfigs] cache loaded: {n} saved entries", _saved.Count);
        }
        catch (Exception ex)
        {
            ReadFailed = true;
            _logger.Warning("[Android.FreeConfigs] cache load failed ({Type})", ex.GetType().Name);
        }
    }

    public async Task FindAsync(
        int target,
        int maxPingMs,
        bool excludeRu,
        int batchSize = 200)
    {
        if (IsBusy) return;
        using var run = new CancellationTokenSource();
        _cts = run;
        var ct = run.Token;
        var verifiedThisRun = new List<FreeConfigEntry>();
        bool KeepResults() => AndroidPublicServers.TryKeep(_saved, verifiedThisRun, SaveSaved);

        try
        {
            await EnsureCacheLoadedAsync();
            ct.ThrowIfCancellationRequested();
            if (ReadFailed)
            {
                OnStatus?.Invoke(Strings.AndroidPublicSavedUnavailable);
                return;
            }
            OnStatus?.Invoke(Localization.FcStatusFetchingPool);

            List<FreeConfigEntry>? pool = null;
            try
            {
                pool = await _poolFetcher.FetchPoolAsync(ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[Android.FreeConfigs] pool fetch failed");
            }

            ct.ThrowIfCancellationRequested();
            if (pool == null || pool.Count == 0)
            {
                OnStatus?.Invoke(Localization.FcStatusPoolEmpty);
                return;
            }

            var cachedOk = new HashSet<string>(
                _saved.Where(c => c.Status == FreeConfigStatus.Ok ||
                                  c.Status == FreeConfigStatus.Verified)
                      .Select(c => c.Id),
                StringComparer.OrdinalIgnoreCase);

            bool KeepCountry(FreeConfigEntry c) =>
                !excludeRu || !string.Equals(c.CountryCode, "RU", StringComparison.OrdinalIgnoreCase);

            var head = pool.Where(c => cachedOk.Contains(c.Id) && KeepCountry(c)).ToList();
            var tail = pool.Where(c => !cachedOk.Contains(c.Id) && KeepCountry(c)).ToList();
            var queue = head.Concat(tail).ToList();

            OnStatus?.Invoke(string.Format(Localization.FcStatusPoolLoaded,
                pool.Count, queue.Count));
            OnProgress?.Invoke(0, target);

            var foundHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var processed = 0;
            var tested = 0;
            for (int i = 0; i < queue.Count; i += batchSize)
            {
                ct.ThrowIfCancellationRequested();
                if (verifiedThisRun.Count >= target) break;

                var slice = queue.Skip(i).Take(batchSize).ToList();
                bool receivingProgress = true;
                var batchProgress = new Progress<(int done, int total)>(p =>
                {
                    if (!receivingProgress || ct.IsCancellationRequested || !ReferenceEquals(_cts, run)) return;
                    OnStatus?.Invoke(string.Format(Localization.FcStatusTesting,
                        verifiedThisRun.Count, target,
                        processed + p.done, queue.Count));
                });

                try
                {
                    await _tester.TestAllAsync(slice, batchProgress, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "[Android.FreeConfigs] batch test threw — skipping");
                    processed += slice.Count;
                    continue;
                }

                finally { receivingProgress = false; }
                ct.ThrowIfCancellationRequested();
                processed += slice.Count;
                tested += slice.Count;

                var candidates = slice
                    .Where(c => c.Status == FreeConfigStatus.Ok &&
                                c.LatencyMs > 0 &&
                                c.LatencyMs <= maxPingMs)
                    .OrderBy(c => c.LatencyMs)
                    .Where(c => !foundHosts.Contains(c.Host))
                    .ToList();

                foreach (var cand in candidates)
                {
                    ct.ThrowIfCancellationRequested();
                    if (verifiedThisRun.Count >= target) break;
                    if (foundHosts.Contains(cand.Host)) continue;

                    OnStatus?.Invoke(string.Format(Localization.FcStatusDeepVerifying,
                        verifiedThisRun.Count, target));
                    try
                    {
                        await _deepVerifier.VerifyOneAsync(cand, ct);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        _logger.Warning("[Android.FreeConfigs] Verification failed ({Type})", ex.GetType().Name);
                    }

                    ct.ThrowIfCancellationRequested();
                    if (AndroidPublicServers.CanConnect(cand))
                    {
                        foundHosts.Add(cand.Host);
                        verifiedThisRun.Add(cand);
                        OnFound?.Invoke(cand);
                        OnProgress?.Invoke(verifiedThisRun.Count, target);
                        OnStatus?.Invoke(string.Format(Localization.FcStatusFound,
                            verifiedThisRun.Count, target));
                    }
                }
            }

            ct.ThrowIfCancellationRequested();
            _logger.Information("[Android.FreeConfigs] find complete: {n}/{target} verified",
                verifiedThisRun.Count, target);

            var count = verifiedThisRun.Count;
            OnStatus?.Invoke(!KeepResults() ? Strings.AndroidPublicNotSaved :
                tested == 0 ? Strings.FcNoCandidates :
                count == 0 ? Strings.FcNoMatches(tested) :
                count >= target ? string.Format(Localization.FcStatusDoneOk, count) :
                    string.Format(Localization.FcStatusDoneExhausted, count, target));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            OnStatus?.Invoke(!KeepResults() ? Strings.AndroidPublicNotSaved :
                string.Format(Strings.AndroidPublicCancelled, verifiedThisRun.Count));
        }
        catch (Exception ex)
        {
            _logger.Warning("[Android.FreeConfigs] FindAsync failed ({Type})", ex.GetType().Name);
            OnStatus?.Invoke(!KeepResults()
                ? Strings.AndroidPublicNotSaved : Strings.AndroidPublicCheckFailed);
        }
        finally { _cts = null; }
    }

    public async Task RecheckSavedAsync(FreeConfigEntry entry)
    {
        if (IsBusy || !_saved.Contains(entry)) return;
        using var operation = new CancellationTokenSource();
        _cts = operation;
        var prior = FreeConfigFreshness.RecheckSnapshot.Capture(entry);
        try
        {
            OnStatus?.Invoke(Localization.FcStatusRecheckOne(entry.Host, entry.Port, entry.CountryCode ?? "??"));
            OnProgress?.Invoke(0, 1);
            await _deepVerifier.VerifyOneAsync(entry, operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            FreeConfigFreshness.MergeRecheckResult(entry, prior, DateTime.UtcNow);
            OnProgress?.Invoke(1, 1);
            OnStatus?.Invoke(!SaveSaved(_saved) ? Strings.AndroidPublicCheckNotSaved :
                AndroidPublicServers.CanConnect(entry) ? Strings.AndroidPublicUpdated : Strings.AndroidPublicNoReply);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            FreeConfigFreshness.RestorePriorState(entry, prior);
            OnStatus?.Invoke(Strings.AndroidPublicTestCancel);
        }
        catch (Exception ex)
        {
            FreeConfigFreshness.RestorePriorState(entry, prior);
            OnStatus?.Invoke(Strings.AndroidPublicCheckFailed);
            _logger.Warning("[Android.FreeConfigs] recheck failed ({Type})", ex.GetType().Name);
        }
        finally { _cts = null; }
    }

    public void Cancel()
    {
        try { _cts?.Cancel(); }
        catch { }
    }

    public bool TryRemoveSaved(IReadOnlyList<FreeConfigEntry> expected, FreeConfigEntry? entry) =>
        !IsBusy && !ReadFailed && AndroidPublicServers.TryRemove(_saved, expected, entry, SaveSaved);

    private bool SaveSaved(List<FreeConfigEntry> entries) => _cache.TrySave(new FreeConfigCache.CacheFile
    {
        Configs = entries,
        LastAggregatedAt = DateTime.UtcNow,
    });
}
