using System.Collections.ObjectModel;
using System.Runtime;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using VPNRouter.App.Localization;
using VPNRouter.Core.Services.FreeConfigs;

namespace VPNRouter.App.ViewModels.FreeConfigs;

internal enum PublicApplyOutcome { Connected, Declined, Failed }

public partial class FreeConfigsPageViewModel : ObservableObject, IDisposable
{
    private readonly FreeConfigAggregator _aggregator;
    private readonly FreeConfigDeepVerifier _deepVerifier;
    private readonly ILogger _logger;
    private readonly Func<FreeConfigEntry, Task<PublicApplyOutcome>> _applyAsync;
    private readonly Func<VPNRouter.Core.Models.AppSettings>? _getSettings;
    private readonly VPNRouter.Core.Services.ISettingsStore _settingsStore;
    private readonly FreeConfigCache _savedCache;
    private HashSet<string>? _lastCountryCodes;

    private List<FreeConfigEntry> _allConfigs = new();

    private List<FreeConfigEntry> _savedConfigs = new();

    private CancellationTokenSource? _refreshCts;
    private bool _disposed;

    private bool _cacheLoaded;
    private bool _savedDirty;
    private HashSet<string>? _removedDuringSearch;

    public FreeConfigsPageViewModel(
        ILogger logger,
        Func<FreeConfigEntry, Task<bool>> applyAsync,
        Func<VPNRouter.Core.Models.AppSettings>? getSettings = null,
        VPNRouter.Core.Services.ISettingsStore? settingsStore = null)
        : this(logger, async entry => await applyAsync(entry) ? PublicApplyOutcome.Connected : PublicApplyOutcome.Failed,
            getSettings, settingsStore) { }

    internal FreeConfigsPageViewModel(
        ILogger logger,
        Func<FreeConfigEntry, Task<PublicApplyOutcome>> applyAsync,
        Func<VPNRouter.Core.Models.AppSettings>? getSettings,
        VPNRouter.Core.Services.ISettingsStore? settingsStore)
    {
        _logger = logger;
        _applyAsync = applyAsync;
        _getSettings = getSettings;
        _settingsStore = settingsStore ?? VPNRouter.Core.Services.RealSettingsStore.Instance;
        _savedCache = new FreeConfigCache(logger, Path.Combine(VPNRouter.Core.AppPaths.DataDir, "free_configs_saved.json"));
        _aggregator = new FreeConfigAggregator(logger);
        _deepVerifier = new FreeConfigDeepVerifier(logger);
        FetchSearchPoolAsync = LoadPoolAsync;
        ProbeSavedAsync = ProbeServerAsync;
        ReloadUserSources();

        StatusText = string.Empty;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_savedDirty) SaveSavedConfigsToCache();
        var cts = Interlocked.Exchange(ref _refreshCts, null);
        if (cts != null)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        try { _aggregator.Dispose(); }
        catch { }
    }

    [ObservableProperty] private ObservableCollection<string> _countries = new();

    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private int _workingCount;
    [ObservableProperty] private int _verifiedCount;
    [ObservableProperty] private int _tlsFailedCount;
    [ObservableProperty] private int _implausibleCount;
    [ObservableProperty] private int _timeoutCount;
    [ObservableProperty] private int _unreachableCount;

    // Both lists remain bound while hidden. An update to one list must
    // never change which server the other tab will connect to.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedItem), nameof(HasSelection))]
    private FreeConfigItemViewModel? _selectedSearchItem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedItem), nameof(HasSelection))]
    private FreeConfigItemViewModel? _selectedSavedItem;

    public FreeConfigItemViewModel? SelectedItem
    {
        get => IsSavedTab ? SelectedSavedItem : IsSearchTab ? SelectedSearchItem : null;
        set
        {
            if (IsSavedTab) SelectedSavedItem = value;
            else if (IsSearchTab) SelectedSearchItem = value;
        }
    }

    public bool HasSelection => SelectedItem != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearchTab))]
    [NotifyPropertyChangedFor(nameof(IsSavedTab))]
    [NotifyPropertyChangedFor(nameof(HasVisibleRows), nameof(FooterStatus))]
    [NotifyPropertyChangedFor(nameof(SelectedItem), nameof(HasSelection))]
    private int _selectedFreeTabIndex;

    public bool IsSearchTab => SelectedFreeTabIndex == 0;
    public bool IsSavedTab  => SelectedFreeTabIndex == 1;

    [ObservableProperty] private string _selectedCountry = "All";
    partial void OnSelectedCountryChanged(string value) => ApplyFiltersAndStats();

    partial void OnExcludeRuChanged(bool value) => ApplyFiltersAndStats();

    public (int? maxPing, int? minBw) ResolvedGoal => DeepVerifyPresetIndex switch
    {
        0 => (60, 2),
        1 => (250, 10),
        2 => (300, 1),
        3 => (null, null),
        4 => (CustomMaxPingMs ?? 200, CustomMinBandwidthMbps ?? 5),
        _ => (null, null),
    };

    public bool IsEmpty => _allConfigs.Count == 0;
    public bool IsFilteredEmpty => _allConfigs.Count > 0 && DisplayedConfigs.Count == 0;
    public bool IsListVisible => !IsEmpty && !IsFilteredEmpty;
    public bool HasVisibleRows => IsSavedTab ? !IsSavedEmpty : IsSearchTab && IsListVisible;
    public bool CanStopOperation => IsBusy && _refreshCts != null;

    // Keep an empty result next to the list it describes. Saving, rechecking and cache
    // failures still take priority in the shared footer, even on the other tab.
    internal Func<IReadOnlyList<FreeConfigSource>, CancellationToken, Task<FreeConfigAggregator.PoolResult>> FetchSearchPoolAsync { get; set; }
    internal enum SearchIssue { None, LoadFailed, PartialLoad, SourcesEmpty, RegionExcluded, NoResponse, Failed }
    private SearchIssue _searchIssue;
    private (int Found, int Target, int Tested, bool Cancelled)? _searchOutcome;
    public bool CanRepeatSearch => !IsBusy && IsEmpty && _searchOutcome is { Found: 0, Cancelled: false };
    private string SearchResult => _searchOutcome switch
    {
        { Cancelled: true } => Strings.FcStatusCancelled,
        { Found: 0 } when _searchIssue == SearchIssue.LoadFailed => IsEmpty ? Strings.FcLoadFailed : Strings.FcShowPrevious,
        { Found: 0 } when _searchIssue == SearchIssue.PartialLoad => Strings.FcPartialLoad,
        { Found: 0 } when _searchIssue == SearchIssue.Failed => Strings.FcSearchProblem,
        { Found: 0 } when _searchIssue == SearchIssue.SourcesEmpty => Strings.FcSourcesEmpty,
        { Found: 0 } when _searchIssue == SearchIssue.RegionExcluded => Strings.FcRegionExcluded,
        { Found: 0 } unreachable when _searchIssue == SearchIssue.NoResponse => Strings.FcNoResponse(unreachable.Tested),
        { Found: 0, Tested: 0 } => Strings.FcNoCandidates,
        { Found: 0 } empty => Strings.FcNoMatches(empty.Tested),
        { } result when result.Found >= result.Target => Strings.FcStatusDeepVerifyDone(result.Found),
        { } result => Strings.FcStatusDeepVerifyExhausted(result.Found, result.Tested),
        _ => string.Empty
    };
    public string EmptySearchText => _removedDuringSearch != null ? Strings.FcSearchInProgress :
        _searchOutcome is { Found: 0 } ? SearchResult : Strings.FcSearchListEmptyHint;
    public string FooterStatus => !string.IsNullOrEmpty(StatusText) ? StatusText :
        IsSearchTab && !IsEmpty ? SearchResult : string.Empty;

    internal void RefreshLabels()
    {
        foreach (var item in DisplayedConfigs.Concat(DisplayedSavedConfigs)) item.RefreshLabels();
        OnPropertyChanged(nameof(EmptySearchText));
        OnPropertyChanged(nameof(FooterStatus));
        OnPropertyChanged(nameof(SavedTabHeaderText));
        OnPropertyChanged(nameof(SavedRecheckStaleButtonText));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FooterStatus))]
    private string _statusText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStopOperation), nameof(EmptySearchText), nameof(CanRepeatSearch), nameof(FooterStatus))]
    private bool _isBusy;
    [ObservableProperty] private int _progressDone;
    [ObservableProperty] private int _progressTotal;
    public bool HasProgress => ProgressTotal > 0;
    partial void OnProgressTotalChanged(int value) => OnPropertyChanged(nameof(HasProgress));

    [RelayCommand]
    private Task RefreshAsync() => RunSearchAsync(SearchBatchesAsync);

    internal async Task RunSearchAsync(
        Func<List<FreeConfigEntry>, int, int, CancellationToken, Task<int>> scan)
    {
        if (IsBusy || _disposed) return;
        EnsureCacheLoaded();
        if (!_cacheLoaded) return;
        _searchOutcome = null;
        _searchIssue = SearchIssue.None;
        StatusText = string.Empty;
        _removedDuringSearch = new(StringComparer.OrdinalIgnoreCase);
        using var refreshCts = new CancellationTokenSource();
        _refreshCts = refreshCts;
        IsBusy = true;
        var ct = refreshCts.Token;

        var target = Math.Clamp(LatencyGoalTarget ?? 10, 1, 50);
        var maxPing = (UseLatencyGoal && LatencyGoalMaxPingMs.HasValue)
            ? Math.Clamp(LatencyGoalMaxPingMs.Value, 50, 2000)
            : 1000;

        var verifiedList = new List<FreeConfigEntry>();

        try
        {
            int processedCount = 0;
            bool cancelled = false;
            try
            {
                processedCount = await scan(verifiedList, target, maxPing, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { cancelled = true; }

            if (_disposed) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
                FinishSearch(verifiedList, target, processedCount, cancelled || ct.IsCancellationRequested));
            ReclaimPostSearchMemory();
        }
        catch (Exception ex)
        {
            _logger.Warning("FreeConfigs refresh failed ({Type})", ex.GetType().Name);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_disposed) return;
                if (_searchIssue != SearchIssue.LoadFailed) _searchIssue = SearchIssue.Failed;
                _searchOutcome = (0, target, 0, false);
                StatusText = string.Empty;
                if (_savedDirty) SaveSavedConfigsToCache();
            });
        }
        finally
        {
            Interlocked.CompareExchange(ref _refreshCts, null, refreshCts);
            _removedDuringSearch = null;
            if (!_disposed && _savedDisplayPending) RebuildSavedDisplayList();
            IsBusy = false;
            ProgressTotal = 0;
            ProgressDone = 0;
        }
    }

    private void FinishSearch(List<FreeConfigEntry> verified, int target, int processed, bool cancelled)
    {
        if (_disposed) return;
        _searchOutcome = (verified.Count, target, processed, cancelled);
        StatusText = string.Empty;
        if (_searchIssue == SearchIssue.LoadFailed)
        {
            // A failed fetch is not a new empty result. Keep the previous rows
            // and any pending explicit deletions in the saved list.
            if (_savedDirty) SaveSavedConfigsToCache();
            return;
        }
        _allConfigs = verified;
        ApplyFiltersAndStats();

        // The user can delete saved rows during a search. Only the current saved
        // list is authoritative, never the original pool or the results alone.
        var updatePool = verified.Count != 0 || !cancelled;
        // Even a search cancelled before the first reply may owe a deletion.
        if (updatePool || _savedDirty) SaveSavedConfigsToCache(updatePool);
    }

    private async Task<int> SearchBatchesAsync(
        List<FreeConfigEntry> verifiedList, int target, int maxPing, CancellationToken ct)
    {
        const int MaxBatchesInFlight = 2;
        var inFlightBatches = new List<Task>(MaxBatchesInFlight);
        Task<List<FreeConfigEntry>>? prefetchedTcp = null;
        using var deepSem = new SemaphoreSlim(ComputeAdaptiveDeepCap());
        try
        {
            _aggregator.RequireTlsHandshake = !FastScanMode;
            _deepVerifier.MeasureBandwidth = true;

            var sources = FreeConfigSources.GetAll(_getSettings?.Invoke());

            FreeConfigAggregator.PoolResult result;
            try { result = await FetchSearchPoolAsync(sources, ct); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                _searchIssue = SearchIssue.LoadFailed;
                throw;
            }
            ct.ThrowIfCancellationRequested();

            var pool = result.Entries;
            if (pool.Count == 0 && result.Requested != 0 && result.Loaded == 0)
            {
                _searchIssue = SearchIssue.LoadFailed;
                return 0;
            }
            bool CountryAllowed(FreeConfigEntry c) =>
                !ExcludeRu || !string.Equals(
                    c.CountryCode, "RU", StringComparison.OrdinalIgnoreCase);

            var cachedVerified = pool
                .Where(c => c.Status == FreeConfigStatus.Verified)
                .Where(CountryAllowed)
                .ToList();
            var cachedVerifiedIds = new HashSet<string>(
                cachedVerified.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);

            var queue = cachedVerified
                .Concat(pool.Where(c =>
                    !cachedVerifiedIds.Contains(c.Id) && CountryAllowed(c)))
                .ToList();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                StatusText = Strings.FcStatusBatchedSearchStart(target, pool.Count);
                _allConfigs = new List<FreeConfigEntry>(verifiedList);
                ApplyFiltersAndStats();
                ProgressTotal = target;
                ProgressDone = 0;
            });

            var batchSize = FreeConfigAggregator.DefaultBatchSize;
            var processedCount = 0;
            var totalBatches = (queue.Count + batchSize - 1) / batchSize;
            var unreachable = 0;

            for (int i = 0; i < queue.Count; i += batchSize)
            {
                if (ct.IsCancellationRequested || verifiedList.Count >= target) break;

                var currentBatchNum = (i / batchSize) + 1;

                List<FreeConfigEntry> batch;
                if (prefetchedTcp != null)
                {
                    try { batch = await prefetchedTcp; }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        _logger.Warning(ex, "[FreeConfigs] Prefetched TCP+TLS threw — skipping batch {n}", currentBatchNum);
                        prefetchedTcp = null;
                        continue;
                    }
                    prefetchedTcp = null;
                }
                else
                {
                    var slice = queue.Skip(i).Take(batchSize).ToList();
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        StatusText = Strings.FcStatusBatchedTcpTls(
                            verifiedList.Count, target, currentBatchNum, totalBatches);
                    });
                    try { batch = await RunTcpTlsBatchAsync(slice, currentBatchNum, totalBatches, target, verifiedList, ct); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        _logger.Warning(ex, "[FreeConfigs] Batch TCP+TLS test threw — skipping");
                        continue;
                    }
                }

                if (ct.IsCancellationRequested) break;

                var nextStart = i + batchSize;
                if (nextStart < queue.Count && verifiedList.Count < target)
                {
                    var nextSlice = queue.Skip(nextStart).Take(batchSize).ToList();
                    var nextBatchNum = (nextStart / batchSize) + 1;
                    prefetchedTcp = Task.Run(() => RunTcpTlsBatchAsync(
                        nextSlice, nextBatchNum, totalBatches, target, verifiedList, ct), ct);
                }

                // Record initial outcomes before deep verification updates the same entries.
                unreachable += batch.Count(IsConnectionUnavailable);
                var okSubset = batch
                    .Where(c => c.Status == FreeConfigStatus.Ok
                             || c.Status == FreeConfigStatus.Verified)
                    .OrderBy(c => c.LatencyMs > 0 ? c.LatencyMs : int.MaxValue)
                    .ToList();

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    StatusText = Strings.FcStatusBatchedDeepVerify(
                        verifiedList.Count, target, currentBatchNum, totalBatches,
                        okSubset.Count);
                });

                var batchVerifyTask = DeepVerifyBatchAsync(
                    okSubset, verifiedList, deepSem, target, maxPing, ct);
                inFlightBatches.Add(batchVerifyTask);
                processedCount += batch.Count;

                if (inFlightBatches.Count >= MaxBatchesInFlight)
                {
                    var finished = await Task.WhenAny(inFlightBatches);
                    inFlightBatches.Remove(finished);
                    try { await finished; }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        _logger.Warning(ex, "[FreeConfigs] Batch deep-verify wave threw");
                    }
                }
            }

            _searchIssue = pool.Count == 0 && result.Loaded < result.Requested
                ? SearchIssue.PartialLoad
                : ClassifySearch(pool.Count, queue.Count, processedCount, unreachable);
            return processedCount;
        }
        finally
        {
            // A cancelled prefetch can still have a verification wave in flight.
            // Finish its UI updates before saving or disposing the semaphore.
            if (inFlightBatches.Count > 0)
            {
                try { await Task.WhenAll(inFlightBatches); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex) { _logger.Warning(ex, "[FreeConfigs] Final verification wave failed"); }
            }
            if (prefetchedTcp != null)
            {
                try { await prefetchedTcp; }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex) { _logger.Warning(ex, "[FreeConfigs] Final prefetch failed"); }
            }
        }
    }

    internal static SearchIssue ClassifySearch(int loaded, int eligible, int tested, int unreachable) =>
        loaded == 0 ? SearchIssue.SourcesEmpty
        : eligible == 0 ? SearchIssue.RegionExcluded
        : tested == 0 ? SearchIssue.Failed
        : unreachable == tested ? SearchIssue.NoResponse
        : SearchIssue.None;

    internal static bool IsConnectionUnavailable(FreeConfigEntry entry) =>
        entry.Status is FreeConfigStatus.Timeout or FreeConfigStatus.Unreachable;

    [RelayCommand]
    private async Task RetestAsync()
    {
        if (IsBusy || _disposed) return;
        using var refreshCts = new CancellationTokenSource();
        _refreshCts = refreshCts;
        IsBusy = true;
        var token = refreshCts.Token;
        void Report(int done, int total) => Dispatcher.UIThread.Post(() =>
        {
            if (!CanReportSearchProgress(token)) return;
            ProgressDone = Math.Max(ProgressDone, done);
            ProgressTotal = total;
        });
        StatusText = Strings.FcRetesting;
        _aggregator.OnTestProgress += Report;
        try
        {
            var fresh = await Task.Run(() => _aggregator.RetestAsync(token));
            token.ThrowIfCancellationRequested();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_disposed) return;
                _allConfigs = fresh;
                ApplyFiltersAndStats();
                StatusText = Strings.FcStatusTested(fresh.Count);
            });
        }
        catch (OperationCanceledException)
        {
            if (!_disposed) await ReloadFromCacheAsync(Strings.FcStatusCancelled);
        }
        catch (Exception ex)
        {
            _logger.Warning("FreeConfigs retest failed ({Type})", ex.GetType().Name);
            StatusText = Strings.FcSearchProblem;
        }
        finally
        {
            _aggregator.OnTestProgress -= Report;
            Interlocked.CompareExchange(ref _refreshCts, null, refreshCts);
            IsBusy = false;
            ProgressTotal = 0;
            ProgressDone = 0;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        try { _refreshCts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    [RelayCommand]
    private void ClearFailed()
    {
        if (IsBusy) return;
        var before = _allConfigs.Count;
        _allConfigs = _allConfigs.Where(c =>
            c.Status == FreeConfigStatus.Verified ||
            c.Status == FreeConfigStatus.Ok       ||
            c.Status == FreeConfigStatus.Slow     ||
            c.Status == FreeConfigStatus.Unknown).ToList();
        PersistAllConfigs();
        ApplyFiltersAndStats();
        StatusText = Strings.FcStatusCleared(before - _allConfigs.Count, _allConfigs.Count);
    }

    [RelayCommand]
    private void KeepVerifiedOnly()
    {
        if (IsBusy) return;
        var before = _allConfigs.Count;
        _allConfigs = _allConfigs.Where(c => c.Status == FreeConfigStatus.Verified).ToList();
        PersistAllConfigs();
        ApplyFiltersAndStats();
        StatusText = Strings.FcStatusCleared(before - _allConfigs.Count, _allConfigs.Count);
    }

    [RelayCommand]
    private void ClearAll()
    {
        if (IsBusy) return;
        var before = _allConfigs.Count;
        _allConfigs = new List<FreeConfigEntry>();
        SelectedSearchItem = null;
        PersistAllConfigs();
        ApplyFiltersAndStats();
        StatusText = Strings.FcStatusCleared(before, 0);
    }

    [RelayCommand]
    private void OpenLogs()
    {
        try
        {
            var logsDir = VPNRouter.Core.AppPaths.LogsDir;
            Directory.CreateDirectory(logsDir);

            var psi = VPNRouter.App.Services.FileManagerHelper.BuildOpenDirectoryStartInfo(logsDir);
            System.Diagnostics.Process.Start(psi)?.Dispose();
        }
        catch (Exception ex)
        {
            _logger.Warning("Could not open logs ({Type})", ex.GetType().Name);
            StatusText = Strings.FcLogsFailed;
        }
    }

    private static bool IsMainVpnActive()
    {
        try
        {
            return VPNRouter.Core.Services.ProcessQuery.AnyAlive("sing-box");
        }
        catch
        {
            return false;
        }
    }

    [RelayCommand]
    private async Task ApplySelectedAsync()
    {
        var sel = SelectedItem;
        if (sel == null || _disposed) return;
        if (IsBusy) return;

        if (sel.Entry.Status != FreeConfigStatus.Verified)
        {
            StatusText = Strings.FcConnectNeedsVerify;
            return;
        }

        IsBusy = true;
        StatusText = Strings.FcStatusApplying(sel.Endpoint);
        try
        {
            var outcome = await _applyAsync(sel.Entry);
            if (_disposed) return;
            StatusText = outcome switch
            {
                PublicApplyOutcome.Connected => Strings.FcStatusApplied(sel.Endpoint),
                PublicApplyOutcome.Declined => Strings.FcApplyDeclined,
                _ => Strings.FcStatusApplyFailed
            };
        }
        catch (Exception ex)
        {
            _logger.Warning("FreeConfigs apply failed ({Type})", ex.GetType().Name);
            StatusText = Strings.FcStatusApplyFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<FreeConfigAggregator.PoolResult> LoadPoolAsync(IReadOnlyList<FreeConfigSource> sources, CancellationToken ct)
    {
        // A queued fetch message must not replace the verification stage,
        // the final result or a later search.
        var fetching = true;
        void Report(string stage) => Dispatcher.UIThread.Post(() =>
        {
            if (fetching && CanReportSearchProgress(ct)) StatusText = stage;
        });
        _aggregator.OnStageChanged += Report;
        try { return await Task.Run(() => _aggregator.FetchPoolWithStatusAsync(sources, ct)); }
        finally
        {
            fetching = false;
            _aggregator.OnStageChanged -= Report;
        }
    }

    private void ApplyFiltersAndStats()
    {
        try
        {
            var total = _allConfigs.Count;
            var working = 0;
            var verified = 0;
            var tlsFailed = 0;
            var implausible = 0;
            var timeout = 0;
            var unreachable = 0;

            var uniqueCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bestByHost = new Dictionary<string, FreeConfigEntry>(StringComparer.OrdinalIgnoreCase);

            var maxPing = (UseLatencyGoal && LatencyGoalMaxPingMs.HasValue)
                ? Math.Clamp(LatencyGoalMaxPingMs.Value, 50, 2000)
                : (int?)null;
            var filterCountry = SelectedCountry;
            var isAllCountry = string.IsNullOrEmpty(filterCountry) || string.Equals(filterCountry, "All", StringComparison.OrdinalIgnoreCase);

            for (var i = 0; i < _allConfigs.Count; i++)
            {
                var c = _allConfigs[i];
                switch (c.Status)
                {
                    case FreeConfigStatus.Ok: working++; break;
                    case FreeConfigStatus.Verified: verified++; break;
                    case FreeConfigStatus.TlsFailed: tlsFailed++; break;
                    case FreeConfigStatus.Implausible: implausible++; break;
                    case FreeConfigStatus.Timeout: timeout++; break;
                    case FreeConfigStatus.Unreachable: unreachable++; break;
                }

                if (!string.IsNullOrEmpty(c.CountryCode))
                {
                    uniqueCountries.Add(c.CountryCode);
                }

                if (c.Status != FreeConfigStatus.Verified)
                    continue;

                if (!isAllCountry && !string.Equals(c.CountryCode, filterCountry, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (ExcludeRu && string.Equals(c.CountryCode, "RU", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (maxPing.HasValue && (c.LatencyMs <= 0 || c.LatencyMs > maxPing.Value))
                    continue;

                var host = c.Host ?? string.Empty;
                if (bestByHost.TryGetValue(host, out var existing))
                {
                    if (FreeConfigItemViewModel.SortKeyFor(c) < FreeConfigItemViewModel.SortKeyFor(existing))
                    {
                        bestByHost[host] = c;
                    }
                }
                else
                {
                    bestByHost[host] = c;
                }
            }

            TotalCount       = total;
            WorkingCount     = working;
            VerifiedCount    = verified;
            TlsFailedCount   = tlsFailed;
            ImplausibleCount = implausible;
            TimeoutCount     = timeout;
            UnreachableCount = unreachable;

            if (_lastCountryCodes == null || !_lastCountryCodes.SetEquals(uniqueCountries))
            {
                _lastCountryCodes = uniqueCountries;
                var sortedCc = uniqueCountries.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
                Countries = new ObservableCollection<string>(new[] { "All" }.Concat(sortedCc));
                if (!Countries.Contains(SelectedCountry))
                    SelectedCountry = "All";
            }

            var items = bestByHost.Values
                .OrderBy(FreeConfigItemViewModel.SortKeyFor)
                .Take(300)
                .Select(c => new FreeConfigItemViewModel(c))
                .ToList();

            var prevSelectedId = SelectedSearchItem?.Id;
            DisplayedConfigs = new ObservableCollection<FreeConfigItemViewModel>(items);

            SelectedSearchItem = (!string.IsNullOrEmpty(prevSelectedId)
                ? DisplayedConfigs.FirstOrDefault(c => c.Id == prevSelectedId)
                : null)
                ?? DisplayedConfigs.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "ApplyFiltersAndStats failed");
            DisplayedConfigs = new ObservableCollection<FreeConfigItemViewModel>();
            SelectedSearchItem = null;
        }
        finally
        {
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(CanRepeatSearch));
            OnPropertyChanged(nameof(IsFilteredEmpty));
            OnPropertyChanged(nameof(IsListVisible));
            OnPropertyChanged(nameof(HasVisibleRows));
            OnPropertyChanged(nameof(FooterStatus));
            OnPropertyChanged(nameof(EmptySearchText));
        }
    }

    private static string FormatAge(TimeSpan t)
    {
        var ru = string.Equals(VPNRouter.App.Localization.Strings.Lang, "ru", StringComparison.OrdinalIgnoreCase);
        if (t.TotalMinutes < 1)   return ru ? "только что" : "just now";
        if (t.TotalMinutes < 60)  return ru ? $"{(int)t.TotalMinutes} мин назад" : $"{(int)t.TotalMinutes}m ago";
        if (t.TotalHours   < 24)  return ru ? $"{(int)t.TotalHours} ч назад" : $"{(int)t.TotalHours}h ago";
        return ru ? $"{(int)t.TotalDays} дн назад" : $"{(int)t.TotalDays}d ago";
    }
}
