using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.FreeConfigs;

namespace VPNRouter.App.ViewModels.FreeConfigs;

public partial class FreeConfigsPageViewModel
{
    public void EnsureCacheLoaded()
    {
        if (_cacheLoaded || _disposed) return;
        try
        {
            var now = DateTime.UtcNow;
            var saved = _savedCache.ReadCache();
            if (saved.Reason == RecoveryReason.IoError)
            {
                StatusText = Strings.FcSavedReadFailed;
                return;
            }
            var kept = (saved.Value?.Configs ?? [])
                .Where(c => FreeConfigKeepPolicy.ShouldRetainInSavedList(c, now))
                .ToList();

            FreeConfigCache.CacheFile? poolFile = null;
            bool importPool = saved.Reason == RecoveryReason.NotFound ||
                (saved.ShouldRebuild && !File.Exists(_savedCache.FilePath));
            if (importPool)
            {
                var legacy = _aggregator.Cache.ReadCache();
                if (legacy.Reason == RecoveryReason.IoError)
                {
                    StatusText = Strings.FcSavedReadFailed;
                    return;
                }
                poolFile = legacy.Value ?? new();
                kept = poolFile.Configs
                    .Where(c => FreeConfigKeepPolicy.ShouldRetainInSavedList(c, now))
                    .ToList();
            }

            _allConfigs = [];
            _savedConfigs = kept;
            _cacheLoaded = true;
            ApplyFiltersAndStats();
            RebuildSavedDisplayList();
            NotifySavedTabBindings();
            if (_savedConfigs.Count > 0 && SelectedFreeTabIndex == 0)
                SelectedFreeTabIndex = 1;

            poolFile ??= _aggregator.Cache.Load();
            if (poolFile.LastAggregatedAt == DateTime.MinValue)
            {
                StatusText = string.Empty;
            }
            else
            {
                var age = DateTime.UtcNow - poolFile.LastAggregatedAt;
                StatusText = Strings.FcStatusCacheAge(FormatAge(age));
            }
            if (importPool && kept.Count > 0)
                SaveSavedConfigsToCache();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[FreeConfigs] EnsureCacheLoaded failed");
            StatusText = Strings.FcSavedReadFailed;
        }
    }

    [ObservableProperty] private ObservableCollection<FreeConfigItemViewModel> _displayedConfigs = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSavedEmpty))]
    private ObservableCollection<FreeConfigItemViewModel> _displayedSavedConfigs = new();

    public int SavedConfigsCount => _savedConfigs.Count;

    public string SavedTabHeaderText => SavedConfigsCount > 0
        ? Strings.FcTabSavedWithCount(SavedConfigsCount)
        : Strings.FcTabSaved;

    public int StaleSavedCount
    {
        get
        {
            var now = DateTime.UtcNow;
            return _savedConfigs.Count(c => NeedsSavedRecheck(c, now));
        }
    }

    private static bool NeedsSavedRecheck(FreeConfigEntry entry, DateTime now) =>
        entry.RequiresSavedRecheck || FreeConfigFreshness.HasFailedLastCheck(entry) ||
        (entry.LastTestedAt.HasValue && now - entry.LastTestedAt.Value > TimeSpan.FromHours(FreeConfigFreshness.StaleAfterHours)) ||
        (entry.Status == FreeConfigStatus.Verified && entry.LatencyMs <= 0);

    public string SavedRecheckStaleButtonText => Strings.FcSavedRecheckStaleBtn(StaleSavedCount);

    public bool HasStaleSaved => StaleSavedCount > 0;

    public bool IsSavedEmpty => SavedConfigsCount == 0;

    private bool _savedDisplayPending;

    partial void OnSelectedFreeTabIndexChanged(int value)
    {
        if (value == 1 && _savedDisplayPending) RebuildSavedDisplayList();
    }

    private void UpsertSavedConfig(FreeConfigEntry entry)
    {
        if (_disposed || entry == null || string.IsNullOrEmpty(entry.Id) ||
            _removedDuringSearch?.Contains(entry.Id) == true) return;
        _savedDirty = true;
        var index = _savedConfigs.FindIndex(c => string.Equals(c.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
        _savedDisplayPending = true;
        if (index < 0)
        {
            _savedConfigs.Add(entry);
            if (IsSavedTab) DisplayedSavedConfigs.Add(new(entry));
        }
        else
        {
            var previous = _savedConfigs[index];
            _savedConfigs[index] = entry;
            if (IsSavedTab) ReplaceSavedRow(previous, entry);
        }
        NotifySavedTabBindings();
    }

    // Do not move rows under the pointer while a scan is running. The
    // final sort also runs on cancellation, failure or opening the tab.
    private void ReplaceSavedRow(FreeConfigEntry previous, FreeConfigEntry entry)
    {
        var rows = DisplayedSavedConfigs;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Entry != previous) continue;
            var selected = rows[i] == SelectedSavedItem;
            rows[i] = new(entry);
            if (selected) SelectedSavedItem = rows[i];
            return;
        }
        RebuildSavedDisplayList();
    }

    private void RebuildSavedDisplayList()
    {
        _savedDisplayPending = false;
        try
        {
            var selected = SelectedSavedItem?.Entry;
            var now = DateTime.UtcNow;
            DisplayedSavedConfigs = new(_savedConfigs
                .OrderBy(c => FreeConfigFreshness.SortKey(c, now))
                .Select(c => new FreeConfigItemViewModel(c)));

            SelectedSavedItem = selected == null ? null
                : DisplayedSavedConfigs.FirstOrDefault(row => row.Entry == selected)
                  ?? DisplayedSavedConfigs.FirstOrDefault(row =>
                      string.Equals(row.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[FreeConfigs] RebuildSavedDisplayList failed");
            DisplayedSavedConfigs = new ObservableCollection<FreeConfigItemViewModel>();
            SelectedSavedItem = null;
        }
    }

    private void NotifySavedTabBindings()
    {
        OnPropertyChanged(nameof(SavedConfigsCount));
        OnPropertyChanged(nameof(SavedTabHeaderText));
        OnPropertyChanged(nameof(StaleSavedCount));
        OnPropertyChanged(nameof(SavedRecheckStaleButtonText));
        OnPropertyChanged(nameof(HasStaleSaved));
        OnPropertyChanged(nameof(IsSavedEmpty));
        OnPropertyChanged(nameof(HasVisibleRows));
    }

    private void SaveSavedConfigsToCache(bool updatePool = false)
    {
        if (!_cacheLoaded) return;
        try
        {
            var file = new FreeConfigCache.CacheFile
            {
                Configs = _savedConfigs.ToList(),
                LastAggregatedAt = DateTime.UtcNow,
            };
            if (!updatePool || _savedDirty)
            {
                _savedDirty = !_savedCache.TrySave(file);
                if (_savedDirty) StatusText = Strings.FcSavedWriteFailed;
            }
            if (updatePool) _aggregator.Cache.Save(file);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[FreeConfigs] SaveSavedConfigsToCache failed (non-fatal)");
        }
    }

    internal Func<FreeConfigEntry, CancellationToken, Task> ProbeSavedAsync { get; init; }

    private async Task ProbeServerAsync(FreeConfigEntry entry, CancellationToken ct)
    {
        await _aggregator.Tester.TcpPingOnlyAsync(entry, ct);
        await _deepVerifier.VerifyOneAsync(entry, ct);
    }

    private async Task RecheckSavedEntryAsync(FreeConfigEntry entry, CancellationToken ct)
    {
        // A deletion can save the whole list during either await. Only publish
        // the final verdict, keeping the object shared by search and saved rows.
        var probe = entry.CopyForRecheck();
        await ProbeSavedAsync(probe, ct);
        ct.ThrowIfCancellationRequested();
        if (_disposed) return;
        var prior = FreeConfigFreshness.RecheckSnapshot.Capture(entry);
        FreeConfigFreshness.RecheckSnapshot.Capture(probe).ApplyTo(entry);
        FreeConfigFreshness.MergeRecheckResult(entry, prior, DateTime.UtcNow);
        // Dispose can run before the other probes finish and the batch is saved.
        _savedDirty = true;
    }

    [RelayCommand]
    private async Task RecheckOneAsync(FreeConfigItemViewModel? item)
    {
        if (item == null || IsBusy || _disposed) return;

        var entry = item.Entry;
        item.IsRecheckRunning = true;
        using var refreshCts = new CancellationTokenSource();
        _refreshCts = refreshCts;
        IsBusy = true;
        var ct = refreshCts.Token;

        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                StatusText = Strings.FcStatusRecheckOne(entry.Host, entry.Port,
                    string.IsNullOrEmpty(entry.CountryCode) ? "??" : entry.CountryCode);
            });

            _deepVerifier.MeasureBandwidth = true;
            await RecheckSavedEntryAsync(entry, ct);
            if (_disposed) return;
            _logger.Information("[Recheck] Verification passed={Passed}", !entry.LastVerifyFailedAt.HasValue);
            if (!_savedConfigs.Contains(entry))
            {
                StatusText = Strings.FcStatusCancelled;
                if (_savedDirty) SaveSavedConfigsToCache();
                return;
            }
            FinishRecheck(entry.LastVerifyFailedAt.HasValue
                ? Strings.FcStatusRecheckAllDone(0, 1)
                : Strings.FcStatusRecheckAllDone(1, 0));
        }
        catch (OperationCanceledException)
        {
            if (_disposed) return;
            StatusText = Strings.FcStatusCancelled;
            if (_savedDirty) SaveSavedConfigsToCache();
        }
        catch (Exception ex)
        {
            if (_disposed) return;
            _logger.Warning("[FreeConfigs] Recheck failed ({Type})", ex.GetType().Name);
            StatusText = Strings.FcSearchProblem;
            if (_savedDirty) SaveSavedConfigsToCache();
        }
        finally
        {
            Interlocked.CompareExchange(ref _refreshCts, null, refreshCts);
            item.IsRecheckRunning = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RecheckAllStaleAsync()
    {
        if (IsBusy || _disposed) return;
        var now = DateTime.UtcNow;
        var stale = _savedConfigs.Where(c => NeedsSavedRecheck(c, now)).ToList();
        if (stale.Count == 0) return;

        using var refreshCts = new CancellationTokenSource();
        _refreshCts = refreshCts;
        IsBusy = true;
        var ct = refreshCts.Token;
        var verified = 0;
        var failed = 0;

        try
        {
            _deepVerifier.MeasureBandwidth = true;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                StatusText = Strings.FcStatusRecheckAllStart(stale.Count);
                ProgressTotal = stale.Count;
                ProgressDone = 0;
            });

            using var sem = new SemaphoreSlim(5);
            var done = 0;
            var tasks = stale.Select(async cfg =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    await RecheckSavedEntryAsync(cfg, ct);
                    if (cfg.LastVerifyFailedAt.HasValue) Interlocked.Increment(ref failed);
                    else Interlocked.Increment(ref verified);

                    var d = Interlocked.Increment(ref done);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (_disposed || _refreshCts != refreshCts) return;
                        StatusText = Strings.FcStatusRecheckAllProgress(d, stale.Count);
                        ProgressDone = d;
                    });
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    _logger.Warning("[Recheck-bulk] Verification failed ({Type})", ex.GetType().Name);
                }
                finally
                {
                    sem.Release();
                }
            }).ToList();

            await Task.WhenAll(tasks);

            await Dispatcher.UIThread.InvokeAsync(() =>
                FinishRecheck(Strings.FcStatusRecheckAllDone(verified, failed)));
        }
        catch (OperationCanceledException)
        {
            await Dispatcher.UIThread.InvokeAsync(() => FinishRecheck(Strings.FcStatusCancelled));
        }
        catch (Exception ex)
        {
            _logger.Warning("[FreeConfigs] Bulk recheck failed ({Type})", ex.GetType().Name);
            StatusText = Strings.FcSearchProblem;
        }
        finally
        {
            Interlocked.CompareExchange(ref _refreshCts, null, refreshCts);
            IsBusy = false;
            ProgressTotal = 0;
            ProgressDone = 0;
        }
    }

    private void FinishRecheck(string status)
    {
        if (_disposed) return;
        RebuildSavedDisplayList();
        NotifySavedTabBindings();
        StatusText = status;
        SaveSavedConfigsToCache();
    }

    [RelayCommand]
    private void RemoveFromSaved(FreeConfigItemViewModel? item)
    {
        if (item == null) return;
        var id = item.Entry.Id;
        if (string.IsNullOrEmpty(id)) return;

        _removedDuringSearch?.Add(id);
        _savedConfigs.RemoveAll(c =>
            string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        if (SelectedSavedItem == item) SelectedSavedItem = null;

        SaveSavedConfigsToCache();
        RebuildSavedDisplayList();
        NotifySavedTabBindings();
    }

    [RelayCommand]
    private void ClearAllSaved()
    {
        if (_savedConfigs.Count == 0) return;
        _removedDuringSearch?.UnionWith(_savedConfigs.Select(c => c.Id));
        _savedConfigs.Clear();
        SelectedSavedItem = null;
        SaveSavedConfigsToCache();
        RebuildSavedDisplayList();
        NotifySavedTabBindings();
    }

    private void PersistAllConfigs()
    {
        var file = _aggregator.Cache.Load();
        file.Configs = _allConfigs;
        _aggregator.Cache.Save(file);
    }

    private async Task ReloadFromCacheAsync(string statusText)
    {
        try
        {
            var file = _aggregator.Cache.Load();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (file.Configs != null && file.Configs.Count > 0)
                    _allConfigs = file.Configs;
                ApplyFiltersAndStats();
                StatusText = statusText;
            });
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "ReloadFromCache failed");
            StatusText = statusText;
        }
    }
}
