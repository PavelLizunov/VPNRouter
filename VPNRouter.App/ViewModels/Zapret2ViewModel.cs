using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using VPNRouter.App.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.App.ViewModels.Internals;

namespace VPNRouter.App.ViewModels;

public partial class Zapret2ViewModel : ViewModelBase, IDisposable
{
    private readonly ILogger _logger;
    private bool _disposed;
    private bool _stopPending = false;
    private List<ZapretStrategy> _parsedStrategies = new();
#if PLATFORM_WINDOWS
    private bool _isRefreshingFilters = false;
    private bool _suppressAvToast = false;
    private DateTime _probeStartTime;
    private System.Threading.Timer? _probeElapsedTimer;
    private CancellationTokenSource? _probeCts;
    private CancellationTokenSource? _avBlockToastCts;
    private ZapretManager? _zapret;
    private ZapretManager? _activeOwner;
    private bool _forceFreshProbe;

    internal Func<ILogger, ZapretUpdater> CreateZapretUpdater { get; set; } =
        logger => new(logger, ZapretEdition.V2);

    internal static Func<ZapretManager, IProgress<ZapretAutoStrategy.StrategyProgress>?, ILogger?,
        CancellationToken, Task<ZapretAutoStrategy.StrategySweepResult>> InstalledProbe { get; set; } =
            ZapretAutoStrategy.RunInstalledProbeAsync;
#endif

    public MainWindowViewModel Parent { get; }

    internal Zapret2ViewModel(MainWindowViewModel parent, ILogger logger)
    {
        Parent = parent;
        _logger = logger;
    }

    private bool IsRussian => Parent.IsRussian;

    internal bool IsStopPending => _stopPending;

    internal bool IsBusy => IsZapretDownloading || IsZapretProbing || IsZapretActionRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroTitle))]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(LblZapretMagicButton))]
    [NotifyPropertyChangedFor(nameof(HasZapretStrategiesForQuickStart))]
    [NotifyPropertyChangedFor(nameof(IsOtherZapretEditionRunning))]
    private bool _zapretEnabled;

    partial void OnZapretEnabledChanged(bool value)
    {
#if PLATFORM_WINDOWS
        _activeOwner = value && _zapret?.HasOwnedProcess == true ? _zapret : null;
#endif
        Parent.NotifySiblingZapretRunningStateChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomStrategy))]
    private int _zapretStrategyIndex;

    public bool IsCustomStrategy => ZapretStrategyIndex >= 0
        && ZapretStrategyIndex < ZapretStrategies.Count
        && ZapretStrategies[ZapretStrategyIndex] == "custom";

    [ObservableProperty] private string _zapretCustomArgs = string.Empty;
    [ObservableProperty] private string _zapretStatus = Strings.Stopped;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretInstalled))]
    [NotifyPropertyChangedFor(nameof(IsQuickControlVisible))]
    [NotifyPropertyChangedFor(nameof(LblZapretEditionBadge))]
    [NotifyPropertyChangedFor(nameof(LblZapretMagicButton))]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    private string _zapretVersionText = string.Empty;

    [ObservableProperty]
    private bool _isAdvancedExpanded;

    [RelayCommand]
    private void ToggleAdvanced() => IsAdvancedExpanded = !IsAdvancedExpanded;

    public bool IsZapretInstalled => _parsedStrategies.Count > 0 || ZapretUpdater.IsInstalled(ZapretEdition.V2);

    public bool IsQuickControlVisible => IsZapretInstalled && !IsZapretProbing;

    public string LblZapretEditionBadge => Strings.Zapret2EditionBadge(
        IsZapretInstalled ? ZapretVersionText : null);

    public bool IsOtherZapretEditionRunning => Parent.ZapretEnabled && !ZapretEnabled;

    public string LblOtherZapretEditionNotice =>
        Strings.ZapretOtherEditionRunningNotice("Zapret 1", "Zapret 2");

    internal void NotifySiblingRunningStateChanged() =>
        OnPropertyChanged(nameof(IsOtherZapretEditionRunning));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretMagicButtonEnabled))]
    private bool _isZapretDownloading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasZapretStrategiesForQuickStart))]
    private ObservableCollection<string> _zapretStrategies = new();

    [ObservableProperty]
    private ObservableCollection<ZapretStrategyDisplayItem> _zapretStrategiesDisplay = new();

    public bool HasZapretStrategiesForQuickStart =>
        _parsedStrategies.Count > 0
        && ZapretStrategies != null
        && ZapretStrategies.Count > 0
        && !IsZapretProbing
        && !ZapretEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroTitle))]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(IsZapretMagicButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(HasZapretStrategiesForQuickStart))]
    [NotifyPropertyChangedFor(nameof(IsQuickControlVisible))]
    private bool _isZapretProbing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    private int _zapretProbeIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    private int _zapretProbeTotal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    private string _zapretProbeStrategy = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroTitle))]
    [NotifyPropertyChangedFor(nameof(LblZapretAirPill))]
    private string _zapretWinningStrategy = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(LblZapretAirPill))]
    private int _zapretProbePassCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(LblZapretAirPill))]
    private int _zapretProbeTotalCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastProbeLog))]
    private string? _lastProbeLogPath;

    public bool HasLastProbeLog => !string.IsNullOrEmpty(LastProbeLogPath);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroTitle))]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    private bool _isZapretFallback;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasZapretAvBlockToast))]
    private string _zapretAvBlockToast = string.Empty;

    public bool HasZapretAvBlockToast => !string.IsNullOrWhiteSpace(ZapretAvBlockToast);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(LblZapretProbeElapsed))]
    private int _zapretProbeElapsedSeconds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretTab0))]
    [NotifyPropertyChangedFor(nameof(IsZapretTab1))]
    [NotifyPropertyChangedFor(nameof(IsZapretTab2))]
    private int _zapretActiveTabIndex;

    public bool IsZapretTab0 => ZapretActiveTabIndex == 0;
    public bool IsZapretTab1 => ZapretActiveTabIndex == 1;
    public bool IsZapretTab2 => ZapretActiveTabIndex == 2;

    [ObservableProperty] private int _gameFilterModeIndex = -1;
    [ObservableProperty] private int _ipSetModeIndex;
    [ObservableProperty] private int _youtubeWsModeIndex = (int)ZapretActions.YoutubeWsMode.WsDisorder;
    [ObservableProperty] private bool _zapretAutoUpdateCheck;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretMagicButtonEnabled))]
    private bool _isZapretActionRunning;

    [ObservableProperty] private string _zapretActionTitle = string.Empty;
    public ObservableCollection<string> ZapretActionOutput { get; } = new();

    public string LblZapretMagicButton => ZapretEnabled || _stopPending
        ? Strings.Zapret2StopButton
        : (IsZapretInstalled ? Strings.Zapret2StartButtonInstalled : Strings.Zapret2StartButtonNotInstalled);

    public bool IsZapretMagicButtonEnabled =>
        !Parent.IsRestartReserved && !Parent.IsResolvingZapretConflict && !IsZapretDownloading && !IsZapretProbing && !IsZapretActionRunning;

    public string LblUpdateZapret => IsRussian
        ? (ZapretUpdater.IsInstalled(ZapretEdition.V2) ? "Обновить" : "Скачать")
        : (ZapretUpdater.IsInstalled(ZapretEdition.V2) ? "Update" : "Download");

    public string LblOpenProbeLog =>
        IsRussian ? "Открыть лог проверки" : "Open probe log";

    public string LblStrategyBadgeLegend =>
        IsRussian
            ? "✓ работает   ⚠ частично   ✗ не работает   ◌ не проверена   ⏱ устарело"
            : "✓ working   ⚠ partial   ✗ failed   ◌ untested   ⏱ stale";

    public string LblZapretRunSelected => IsRussian ? "Запустить" : "Run";
    public string LblLegendWorking => Parent.LblLegendWorking;
    public string LblLegendPartial => Parent.LblLegendPartial;
    public string LblLegendFailed => Parent.LblLegendFailed;
    public string LblLegendUntested => Parent.LblLegendUntested;
    public string LblLegendStale => Parent.LblLegendStale;
    public string LblAutostartSection => Parent.LblAutostartSection;

    public string L_ZapretAvBlockCopyPath => Strings.ZapretAvBlockCopyPath;
    public string L_TipDismiss => Strings.TipDismiss;
    public string L_ZapretCancelProbeButton => Strings.ZapretCancelProbeButton;
    public string L_ZapretSecStrategy => Strings.ZapretSecStrategy;
    public string L_ZapretSecStrategyDesc => Strings.ZapretSecStrategyDesc;
    public string L_ZapretSecHosts => Strings.ZapretSecHosts;
    public string L_ZapretSecHostsDesc => Strings.ZapretSecHostsDesc;
    public string L_ZapretSecFilters => Strings.ZapretSecFilters;
    public string L_ZapretSecFiltersDesc => Strings.ZapretSecFiltersDesc;
    public string L_ZapretSecAdvanced => Strings.ZapretSecAdvanced;
    public string L_ZapretStartSelectedStrategyHint => Strings.ZapretStartSelectedStrategyHint;
    public string L_ZapretReverifyButton => Strings.ZapretReverifyButton;
    public string L_ZapretReverifyHint => Strings.ZapretReverifyHint;
    public string L_UpdateIpSet => Strings.UpdateIpSet;
    public string L_WmZapretCustomArgs => Strings.WmZapret2CustomArgs;
    public string L_AutoUpdateCheckLabel => Strings.AutoUpdateCheckLabel;
    public string L_TipZapretAutoUpdate => Strings.TipZapretAutoUpdate;
    public string L_GameFilter => Strings.GameFilter;
    public string L_GameFilterDefault => Core.Localization.Strings.GameFilterDefault;
    public string L_GameFilterOff => Strings.GameFilterOff;
    public string L_GameFilterAll => Strings.GameFilterAll;
    public string L_GameFilterTcp => Strings.GameFilterTcp;
    public string L_GameFilterUdp => Strings.GameFilterUdp;
    public string L_IpSetFilter => Strings.IpSetFilter;
    public string L_IpSetAny => Strings.IpSetAny;
    public string L_IpSetLoaded => Strings.IpSetLoaded;
    public string L_IpSetNone => Strings.IpSetNone;
    public string L_YoutubeWsFilter => Strings.YoutubeWsFilter;
    public string L_YoutubeWsDisabled => Strings.YoutubeWsDisabled;
    public string L_YoutubeWsDisorder => Strings.YoutubeWsDisorder;
    public string L_YoutubeWsDisorder2 => Strings.YoutubeWsDisorder2;
    public string L_YoutubeWsFake => Strings.YoutubeWsFake;
    public string L_RunDiagnostics => Strings.RunDiagnostics;
    public string L_ClearDiscordCache => Strings.ClearDiscordCache;
    public string L_RunTestsLabel => Strings.RunTestsLabel;
    public string L_RemoveServiceLabel => Strings.RemoveServiceLabel;
    public string L_OpenServiceMenu => Strings.OpenServiceMenu;
    public string L_TipOpenServiceMenu => Strings.TipOpenServiceMenu;
    public string L_ZapretApplyServiceStrategy => Strings.ZapretApplyServiceStrategy;
    public string L_OpenFolder => Strings.OpenFolder;
    public string L_OpenGitHub => Strings.OpenGitHub;
    public string L_ZapretForceFreshProbeButton => Strings.ZapretForceFreshProbeButton;
    public string L_ZapretClearCacheButton => Strings.ZapretClearCacheButton;
    public string L_Zapret2QuickControlHeader => Strings.Zapret2QuickControlHeader;
    public string L_Zapret2AdvancedToggle => Strings.Zapret2AdvancedToggle;
    public string L_Zapret2TabFiltersHosts => Strings.Zapret2TabFiltersHosts;
    public string L_Zapret2TabPackageService => Strings.Zapret2TabPackageService;
    public string L_Zapret2TabDiagnostics => Strings.Zapret2TabDiagnostics;

    internal void NotifyRestartReservedChanged() => OnPropertyChanged(nameof(IsZapretMagicButtonEnabled));

    internal void NotifyLocalizationChanged()
    {
        if (!ZapretUpdater.IsInstalled(ZapretEdition.V2))
            ZapretVersionText = IsRussian ? "Не установлен" : "Not installed";
        if (!ZapretEnabled && !_stopPending && !IsZapretDownloading && !IsZapretProbing
            && (ZapretStatus == "Stopped" || ZapretStatus == "Остановлен"))
            ZapretStatus = Strings.Stopped;
        OnPropertyChanged(string.Empty);
    }

    internal void LoadFromSettings(AppConfig app)
    {
        LoadStrategies(app.Zapret2Strategy);
        ZapretCustomArgs = app.Zapret2CustomArgs ?? string.Empty;
        if (IsRunning())
        {
            ZapretEnabled = true;
            ZapretStatus = IsRussian ? "Работает (из предыдущей сессии)" : "Running (from previous session)";
        }
        else
        {
            ZapretEnabled = false;
            ZapretStatus = Strings.Stopped;
        }
    }

    internal void LoadWindowsFilters()
    {
#if PLATFORM_WINDOWS
        _isRefreshingFilters = true;
        try
        {
            GameFilterModeIndex = (int?)ZapretActions.GetConfiguredGameFilterMode(ZapretEdition.V2) ?? -1;
            if (ZapretUpdater.IsInstalled(ZapretEdition.V2))
            {
                IpSetModeIndex = (int)ZapretActions.GetIpSetMode(ZapretEdition.V2);
                YoutubeWsModeIndex = (int)ZapretActions.GetYoutubeWsMode(ZapretEdition.V2);
                ZapretAutoUpdateCheck = ZapretActions.IsAutoUpdateCheckEnabled(ZapretEdition.V2);
            }
            else
            {
                YoutubeWsModeIndex = (int)ZapretActions.YoutubeWsMode.WsDisorder;
            }
        }
        finally
        {
            _isRefreshingFilters = false;
        }
#endif
    }

    internal void ApplyToSettings(AppConfig app)
    {
        app.Zapret2Enabled = ZapretEnabled;
        app.Zapret2Strategy = ZapretStrategyIndex >= 0 && ZapretStrategyIndex < ZapretStrategies.Count
            ? ZapretStrategies[ZapretStrategyIndex]
            : string.Empty;
        app.Zapret2CustomArgs = ZapretCustomArgs;
    }

    internal bool IsRunning()
    {
#if PLATFORM_WINDOWS
        return _zapret?.HasOwnedProcess == true;
#else
        return false;
#endif
    }

#if PLATFORM_WINDOWS
    internal int? OwnedPid => _zapret?.Pid;

    private void MarkOwnedActive()
    {
        SetStopPending(false);
        Parent.ClearZapretConflictBanner();
        ZapretEnabled = true;
        _activeOwner = _zapret;
    }

    private void ReconcileOwnedExit()
    {
        var owner = _zapret;
        if (owner == null || (!_stopPending && !ReferenceEquals(_activeOwner, owner))
            || owner.HasOwnedProcess)
            return;

        ClearRunningState();
    }

    private void ClearRunningState()
    {
        SetStopPending(false);
        ZapretEnabled = false;
        ZapretWinningStrategy = string.Empty;
        ZapretProbePassCount = ZapretProbeTotalCount = 0;
        IsZapretFallback = false;
        ZapretStatus = Strings.Stopped;
    }

    private void SetStopPending(bool pending)
    {
        if (pending) ZapretStatus = Core.Localization.Strings.ZapretStopPending;
        if (_stopPending == pending) return;
        _stopPending = pending;
        OnPropertyChanged(nameof(LblZapretMagicButton));
        OnPropertyChanged(nameof(LblZapretHeroTitle));
        OnPropertyChanged(nameof(LblZapretHeroLede));
        Parent.NotifyZapret2BadgeTooltipChanged();
    }

    private bool StopOwned()
    {
        if (_zapret?.TryStop() == false)
        {
            SetStopPending(true);
            return false;
        }
        SetStopPending(false);
        return true;
    }

    internal Action? SuspendOwnedStrategy() => _zapret?.SuspendOwnedStrategy();

    internal void RefreshAfterFailedRestore(string errorMessage)
    {
        ZapretEnabled = IsRunning();
        ZapretStatus = errorMessage;
    }

    internal bool SyncWithRuntime(bool parentDisposed)
    {
        if (!parentDisposed && !_disposed && IsZapretMagicButtonEnabled
            && !StartZapretWithSelectedStrategyCommand.IsRunning)
        {
            ReconcileOwnedExit();
        }
        return _zapret?.IsRunning == true;
    }

    internal bool TrySuspendOwnedForSwitch(out Action? restore)
    {
        restore = null;
        if (IsBusy || StartZapretWithSelectedStrategyCommand.IsRunning)
        {
            Parent.ZapretStatus = Core.Localization.Strings.ZapretRestartPending;
            return false;
        }
        ReconcileOwnedExit();
        if (_stopPending)
        {
            Parent.ZapretStatus = Core.Localization.Strings.ZapretStopPending;
            return false;
        }
        if (!ZapretEnabled && !IsRunning()) return true;

        Action? restart;
        try { restart = _zapret?.SuspendOwnedStrategy(); }
        catch (InvalidOperationException ex)
        {
            _logger.Warning(ex, "[VM] Could not suspend Zapret2 for the edition switch");
            SetStopPending(true);
            Parent.ZapretStatus = Core.Localization.Strings.ZapretStopPending;
            return false;
        }

        var strategy = ZapretWinningStrategy;
        var (passed, total) = (ZapretProbePassCount, ZapretProbeTotalCount);
        if (restart != null)
        {
            restore = () =>
            {
                if (_disposed || Parent.IsDisposed || Parent.IsRestartReserved) return;
                try
                {
                    restart();
                    if (_zapret?.Pid is int pid)
                    {
                        MarkOwnedActive();
                        ZapretWinningStrategy = strategy;
                        (ZapretProbePassCount, ZapretProbeTotalCount) = (passed, total);
                        ZapretStatus = Strings.ZapretRunningSelected(strategy, pid);
                    }
                    else if (!StopOwned()) return;
                    else ZapretStatus = Strings.ZapretSelectedStrategyFailed(strategy);
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "[VM] Could not restore Zapret2 after the edition switch failed");
                    ZapretStatus = Strings.ZapretSelectedStrategyFailed(strategy) + " (" + ex.Message + ")";
                }
                Parent.SaveSettingsFromChild();
            };
        }
        ClearRunningState();
        Parent.SaveSettingsFromChild();
        return true;
    }

    internal bool TryReleaseForShutdown()
    {
        if (IsZapretDownloading) return false;
        if (_probeCts != null)
        {
            _probeCts.Cancel();
            return false;
        }
        if (_zapret == null || _zapret.TryDispose())
        {
            if (_zapret != null) _zapret.ImmediateExitDetected -= OnImmediateExit;
            _zapret = null;
            return true;
        }
        return false;
    }

    private void OnImmediateExit()
    {
        if (_suppressAvToast) return;

        Dispatcher.UIThread.Post(() =>
        {
            ZapretAvBlockToast = Strings.ZapretAvBlockToast;
            var oldCts = _avBlockToastCts;
            _avBlockToastCts = new CancellationTokenSource();
            var token = _avBlockToastCts.Token;
            if (oldCts != null)
            {
                try { oldCts.Cancel(); } catch (ObjectDisposedException) { }
                oldCts.Dispose();
            }
            _ = Task.Delay(8000, token).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (!token.IsCancellationRequested) ZapretAvBlockToast = string.Empty;
                });
            }, TaskScheduler.Default);
        });
    }

    partial void OnGameFilterModeIndexChanged(int value)
    {
        if (Parent.IsLoadingUI || _isRefreshingFilters || value < 0) return;
        ZapretActions.SetGameFilterMode((ZapretActions.GameFilterMode)value, ZapretEdition.V2);
        if (ZapretUpdater.IsInstalled(ZapretEdition.V2))
            LoadStrategies(SelectedStrategyName());
    }

    partial void OnIpSetModeIndexChanged(int value)
    {
        if (Parent.IsLoadingUI || _isRefreshingFilters) return;
        ZapretActions.SetIpSetMode((ZapretActions.IpSetMode)value, ZapretEdition.V2);
    }

    partial void OnYoutubeWsModeIndexChanged(int value)
    {
        if (Parent.IsLoadingUI || _isRefreshingFilters || value < 0) return;
        ZapretActions.SetYoutubeWsMode((ZapretActions.YoutubeWsMode)value, ZapretEdition.V2);
        if (ZapretUpdater.IsInstalled(ZapretEdition.V2))
            LoadStrategies(SelectedStrategyName());
        if (ZapretEnabled)
            ZapretStatus = Strings.Zapret2YoutubeWsRestartHint;
    }

    partial void OnZapretAutoUpdateCheckChanged(bool value)
    {
        if (Parent.IsLoadingUI || _isRefreshingFilters) return;
        ZapretActions.SetAutoUpdateCheck(value, ZapretEdition.V2);
    }
#else
    internal bool TryReleaseForShutdown() => !IsZapretDownloading;
#endif

    private string? SelectedStrategyName() =>
        ZapretStrategyIndex >= 0 && ZapretStrategyIndex < ZapretStrategies.Count
            ? ZapretStrategies[ZapretStrategyIndex]
            : null;

    internal void LoadStrategies(string? preferredStrategy = null)
    {
        var names = new List<string>();
#if PLATFORM_WINDOWS
        var installed = ZapretUpdater.IsInstalled(ZapretEdition.V2);
        if (installed)
        {
            _parsedStrategies = ZapretUpdater.ParseStrategies(ZapretEdition.V2);
            names.AddRange(_parsedStrategies.Select(s => s.Name));
            ZapretVersionText = ZapretUpdater.GetLocalVersion(ZapretEdition.V2) ?? "?";
        }
        else
        {
            _parsedStrategies = new();
            ZapretVersionText = IsRussian ? "Не установлен" : "Not installed";
        }
#else
        var installed = false;
        _parsedStrategies = new();
        ZapretVersionText = IsRussian ? "Не установлен" : "Not installed";
#endif
        if (_parsedStrategies.Count == 0 && installed)
        {
            _logger.Warning(
                "[VM] Zapret2 LoadStrategies: install dir exists but ParseStrategies returned 0");
        }
        names.Add("custom");

        ZapretStrategies = new ObservableCollection<string>(names);
        OnPropertyChanged(nameof(IsZapretInstalled));
        OnPropertyChanged(nameof(IsQuickControlVisible));
        OnPropertyChanged(nameof(HasZapretStrategiesForQuickStart));
        OnPropertyChanged(nameof(LblZapretEditionBadge));
        OnPropertyChanged(nameof(LblZapretMagicButton));
        OnPropertyChanged(nameof(LblZapretHeroLede));
        RefreshStrategiesDisplay();
        TryRestoreLastProbeLog();

        var saved = preferredStrategy ?? string.Empty;
        var idx = string.IsNullOrEmpty(saved) ? -1 : names.IndexOf(saved);
        ZapretStrategyIndex = idx >= 0 ? idx : 0;
    }

    private void TryRestoreLastProbeLog()
    {
        try
        {
            var logsDir = ZapretRuntimeDirectory.Root;
            if (!Directory.Exists(logsDir)) return;
            logsDir = ZapretRuntimeDirectory.PrepareRoot();
            var newest = Directory.GetFiles(logsDir, "zapret2-probe-*.log")
                .Where(p => (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(p => File.GetLastWriteTimeUtc(p))
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(newest))
            {
                LastProbeLogPath = newest;
                _logger.Debug("[VM] Zapret2 TryRestoreLastProbeLog: {Path}", newest);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[VM] Zapret2 TryRestoreLastProbeLog failed (non-fatal)");
        }
    }

    private void RefreshStrategiesDisplay()
    {
        ZapretProbeCacheEntry? cached = null;
#if PLATFORM_WINDOWS
        cached = ZapretProbeCache.TryLoad(_logger, ZapretEdition.V2);
#endif
        var newDisplay = new ObservableCollection<ZapretStrategyDisplayItem>();
        foreach (var name in ZapretStrategies)
        {
            if (cached == null)
            {
                newDisplay.Add(FormatStrategyScore(name, 0, 0));
            }
            else if (name == cached.Strategy && cached.LastAttempt == ZapretProbeAttempt.Verified)
            {
                newDisplay.Add(cached.IsStale()
                    ? new ZapretStrategyDisplayItem { NameText = name, Glyph = "⏱", Kind = ZapretStrategyDisplayKind.Stale }
                    : FormatStrategyScore(name, cached.TargetsPassed, cached.TargetsTotal));
            }
            else if ((name != cached.Strategy || cached.LastAttempt == ZapretProbeAttempt.SweepWithoutWinner)
                && cached.PerStrategyResults.TryGetValue(name, out var result))
            {
                newDisplay.Add(FormatStrategyScore(name, result.Passed, result.Total));
            }
            else
            {
                newDisplay.Add(FormatStrategyScore(name, 0, 0));
            }
        }
        ZapretStrategiesDisplay = newDisplay;
    }

    private static ZapretStrategyDisplayItem FormatStrategyScore(string name, int passed, int total)
    {
        var (glyph, kind) = (passed, total) switch
        {
            (_, <= 0) => ("◌", ZapretStrategyDisplayKind.Muted),
            (0, _) => ($"✗ 0/{total}", ZapretStrategyDisplayKind.Danger),
            _ when passed == total => ($"✓ {passed}/{total}", ZapretStrategyDisplayKind.Success),
            _ => ($"⚠ {passed}/{total}", ZapretStrategyDisplayKind.Warning),
        };
        return new ZapretStrategyDisplayItem { NameText = name, Glyph = glyph, Kind = kind };
    }

    [RelayCommand]
    private void SetZapretTab(string indexStr)
    {
        if (int.TryParse(indexStr, out var idx) && idx >= 0 && idx <= 2)
            ZapretActiveTabIndex = idx;
    }

    [RelayCommand]
    private void DismissZapretAvBlockToast() => ZapretAvBlockToast = string.Empty;

    [RelayCommand]
    private async Task CopyZapretWhitelistPathAsync()
    {
        var path = ZapretUpdater.GetPackageDisplayPath(ZapretEdition.V2);
        try
        {
            var window = Avalonia.Application.Current?.ApplicationLifetime
                is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
                    ? desktop.MainWindow : null;
            if (window?.Clipboard != null)
                await window.Clipboard.SetTextAsync(path);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[VM] Failed to copy Zapret2 whitelist path");
        }
    }

    [RelayCommand]
    private void OpenProbeLog()
    {
        var path = LastProbeLogPath;
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(path)) return;
        try
        {
            var root = ZapretRuntimeDirectory.PrepareRoot();
            if (!string.Equals(Path.GetDirectoryName(path), root, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(path).StartsWith("zapret2-probe-", StringComparison.Ordinal) ||
                !path.EndsWith(".log", StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException(Core.Localization.Strings.ZapretRepairPackage);

            var psi = new ProcessStartInfo(ZapretRuntimeDirectory.SystemFile("notepad.exe"))
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(path);
            ZapretRuntimeDirectory.SetProcessEnvironment(psi);
            using var viewer = Process.Start(psi);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] Zapret2 OpenProbeLog failed for {Path}", path);
            ZapretStatus = ex.Message;
        }
    }

    [RelayCommand]
    private void CancelZapretProbe()
    {
#if PLATFORM_WINDOWS
        try
        {
            _probeCts?.Cancel();
            _logger.Information("[VM] Zapret2 probe cancellation requested by user");
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] Zapret2 CancelZapretProbe failed");
        }
#endif
    }

    [RelayCommand]
    private void ClearZapretCache()
    {
        try
        {
            ZapretProbeCache.Clear(_logger, ZapretEdition.V2);
            RefreshProbeEvidence();
            if (!_stopPending) ZapretStatus = Strings.ZapretCacheCleared;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] Zapret2 ClearZapretCache failed");
        }
    }

    [RelayCommand]
    private void OpenZapretFolder()
    {
        Parent.OpenFolderForChild(ZapretUpdater.GetZapretDir(ZapretEdition.V2));
    }

    [RelayCommand]
    private void OpenZapretGitHub()
    {
        Parent.OpenUrlForChild("https://github.com/Flowseal/zapret-discord-youtube");
    }

    [RelayCommand]
    private void ToggleDiscordHosts()
    {
        Parent.ToggleDiscordHostsCommand.Execute(null);
        ZapretStatus = Parent.ZapretStatus;
    }

    [RelayCommand]
    private async Task ToggleFlowsealHostsAsync()
    {
        await Parent.ToggleFlowsealHostsCommand.ExecuteAsync(null);
        ZapretStatus = Parent.ZapretStatus;
    }

    private enum UpdateOutcome { Blocked, Installed, AcquisitionFailed }

    [RelayCommand]
    private Task UpdateZapretAsync() => TryUpdateAsync();

    private async Task<UpdateOutcome> TryUpdateAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed || Parent.IsDisposed) return UpdateOutcome.Blocked;
        IsZapretDownloading = true;
        bool hadOwnedProcess = _zapret?.HasOwnedProcess == true;
        bool published = false;
        ZapretStatus = IsRussian ? "Загрузка zapret2..." : "Downloading zapret2...";

        try
        {
            if (_zapret == null)
            {
                _zapret = new ZapretManager(ZapretEdition.V2, _logger);
                _zapret.ImmediateExitDetected += OnImmediateExit;
            }
            if (_zapret.HasDriverConflict())
            {
                ZapretStatus = Core.Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict);
                Parent.RefreshZapretConflictBanner();
                return UpdateOutcome.Blocked;
            }
            var updater = CreateZapretUpdater(_logger);
            updater.StatusChanged += s =>
                Dispatcher.UIThread.Post(() => { if (IsZapretDownloading) ZapretStatus = s; });

            await updater.DownloadAndExtractAsync(CancellationToken.None, _zapret);
            published = true;
            ZapretEnabled = false;
            if (_disposed || Parent.IsDisposed || Parent.IsRestartReserved) return UpdateOutcome.Blocked;

            using (var packagePin = ZapretRuntimeDirectory.TryLockInstallation(ZapretRuntimeDirectory.Root))
            {
                if (packagePin == null)
                {
                    ZapretStatus = DownloadBusyStatus;
                    return UpdateOutcome.Blocked;
                }
                LoadStrategies(SelectedStrategyName());
                OnPropertyChanged(nameof(LblUpdateZapret));
                _isRefreshingFilters = true;
                try
                {
                    SetProperty(ref _gameFilterModeIndex,
                        (int?)ZapretActions.GetConfiguredGameFilterMode(ZapretEdition.V2) ?? -1,
                        nameof(GameFilterModeIndex));
                    SetProperty(ref _ipSetModeIndex,
                        (int)ZapretActions.GetIpSetMode(ZapretEdition.V2),
                        nameof(IpSetModeIndex));
                    SetProperty(ref _youtubeWsModeIndex,
                        (int)ZapretActions.GetYoutubeWsMode(ZapretEdition.V2),
                        nameof(YoutubeWsModeIndex));
                    SetProperty(ref _zapretAutoUpdateCheck,
                        ZapretActions.IsAutoUpdateCheckEnabled(ZapretEdition.V2),
                        nameof(ZapretAutoUpdateCheck));
                }
                finally
                {
                    _isRefreshingFilters = false;
                }
            }

            ZapretStatus = IsRussian
                ? $"zapret2 {ZapretVersionText} установлен"
                : $"zapret2 {ZapretVersionText} installed";
            return UpdateOutcome.Installed;
        }
        catch (ZapretDownloadException zex)
        {
            _logger.Warning("[VM] Zapret2 download failed: {Category} {Msg}", zex.Category, zex.Message);
            ZapretStatus = FormatDownloadError(zex);
            if (!published && zex.Category is (ZapretErrorCategory.GitHubRateLimit or ZapretErrorCategory.GitHubServerError
                or ZapretErrorCategory.Network or ZapretErrorCategory.Corrupted or ZapretErrorCategory.Invalid))
                return UpdateOutcome.AcquisitionFailed;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[VM] Zapret2 download failed (uncategorized)");
            ZapretStatus = IsRussian
                ? $"Ошибка загрузки: {ex.Message}"
                : $"Download error: {ex.Message}";
            if (!published && ex is (System.Net.Http.HttpRequestException or System.Text.Json.JsonException))
                return UpdateOutcome.AcquisitionFailed;
        }
        finally
        {
            if (hadOwnedProcess && _zapret?.HasOwnedProcess == false) ZapretEnabled = false;
            IsZapretDownloading = false;
        }
#else
        await Task.CompletedTask;
#endif
        return UpdateOutcome.Blocked;
    }

#if PLATFORM_WINDOWS
    private string DownloadBusyStatus => IsRussian
        ? "Загрузка уже идёт — дождитесь завершения."
        : "Download already in progress — wait for it to finish.";

    private string FormatDownloadError(ZapretDownloadException zex) => zex.Category switch
    {
        ZapretErrorCategory.Concurrent => DownloadBusyStatus,
        ZapretErrorCategory.Blocked => zex.Message,
        ZapretErrorCategory.GitHubRateLimit => IsRussian
            ? "GitHub временно ограничил запросы. Попробуйте через ~15 минут."
            : "GitHub rate-limited us. Try again in ~15 minutes.",
        ZapretErrorCategory.GitHubServerError => IsRussian
            ? "GitHub недоступен. Повторите попытку через минуту."
            : "GitHub is temporarily down. Try again in a minute.",
        ZapretErrorCategory.Network => IsRussian ? $"Сбой сети: {zex.Message}" : zex.Message,
        ZapretErrorCategory.Corrupted => IsRussian
            ? "Скачанный файл повреждён. Нажмите «Скачать» ещё раз."
            : "Downloaded file is corrupted. Click Download to retry.",
        ZapretErrorCategory.Invalid => IsRussian ? $"Формат релиза изменился: {zex.Message}" : zex.Message,
        ZapretErrorCategory.FileSystem => IsRussian ? $"Ошибка файловой системы: {zex.Message}" : zex.Message,
        _ => IsRussian ? $"Ошибка: {zex.Message}" : $"Error: {zex.Message}",
    };

    private bool ReportOtherZapretInstance()
    {
        if (IsRunning() || !ZapretAutoStrategy.AnyWinwsRunning()) return false;
        ZapretEnabled = false;
        ZapretStatus = Core.Localization.Strings.ZapretOtherHelper;
        Parent.RefreshZapretConflictBanner();
        return true;
    }
#endif

    [RelayCommand]
    private async Task ZapretOneClickAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed || Parent.IsDisposed) return;
        ReconcileOwnedExit();
        if (ZapretEnabled || IsRunning())
        {
            if (!StopOwned()) return;
            ClearRunningState();
            Parent.SaveSettingsFromChild();
            return;
        }
        if (!Parent.IsZapretV1OwnedOrRunning() && ReportOtherZapretInstance()) return;

        bool installed = false;
        bool needsRepair = false;
        bool updateOlderPackage = false;
        string? localTag = null;
        try
        {
            var root = ZapretRuntimeDirectory.Root;
            if (Directory.Exists(root))
            {
                using var selectionPin = ZapretRuntimeDirectory.TryLockInstallation(root);
                if (selectionPin == null)
                {
                    ZapretStatus = DownloadBusyStatus;
                    return;
                }
                installed = ZapretUpdater.IsInstalled(ZapretEdition.V2);
                if (installed)
                {
                    needsRepair = !ZapretRuntimeDirectory.WithPackage(ZapretEdition.V2,
                        package => ZapretUpdater.HasUsableInstalledPackage(package, ZapretEdition.V2));
                    localTag = ZapretUpdater.GetLocalVersion(ZapretEdition.V2);
                    updateOlderPackage = ZapretUpdater.ShouldUpdateToCompatibleRelease(localTag, ZapretEdition.V2)
                        && ZapretActions.IsAutoUpdateCheckEnabled(ZapretEdition.V2);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Debug(ex, "[VM] Zapret2 OneTap: could not read installed package");
        }

        var outcome = UpdateOutcome.Installed;
        if (!installed)
        {
            ZapretStatus = Strings.ZapretOneTapDownloading;
            if (await TryUpdateAsync() != UpdateOutcome.Installed) return;
        }
        else if (needsRepair || updateOlderPackage)
        {
            const string targetTag = ZapretUpdater.CompatibleV2ReleaseTag;
            _logger.Information("[VM] Zapret2 OneTap: acquiring {Target} for local {Local}, repair={Repair}",
                targetTag, localTag, needsRepair);
            ZapretStatus = needsRepair
                ? Strings.ZapretOneTapDownloading
                : IsRussian ? $"Обновление Zapret2 до {targetTag}..." : $"Updating Zapret2 to {targetTag}...";
            outcome = await TryUpdateAsync();
        }

        if (outcome == UpdateOutcome.Blocked || _disposed || Parent.IsDisposed || !IsZapretMagicButtonEnabled) return;
        bool fallback = outcome == UpdateOutcome.AcquisitionFailed;
        try
        {
            var root = ZapretRuntimeDirectory.Root;
            if (!Directory.Exists(root)) return;
            using var packagePin = ZapretRuntimeDirectory.TryLockInstallation(root);
            if (packagePin == null)
            {
                if (!fallback) ZapretStatus = DownloadBusyStatus;
                return;
            }
            if (fallback)
            {
                if ((ZapretRuntimeDirectory.TestRoot == null && !ZapretAutoStrategy.IsRunningAsAdmin()) ||
                    _zapret is not { HasOwnedProcess: false } || _zapret.HasDriverConflict() ||
                    (!Parent.IsZapretV1OwnedOrRunning() && ZapretAutoStrategy.AnyWinwsRunning()) ||
                    !ZapretRuntimeDirectory.WithPackage(ZapretEdition.V2,
                        package => ZapretUpdater.HasUsableInstalledPackage(package, ZapretEdition.V2)))
                    return;
                _logger.Information("[VM] Zapret2 OneTap: continuing with installed package after update failure");
            }
            else if (!ZapretUpdater.IsInstalled(ZapretEdition.V2)) return;

            await PrepareOneClickAsync();
            await ProbeAndStartAsync(packagePinned: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning(ex, "[VM] Zapret2 OneTap: could not pin installed package");
            if (!fallback) ZapretStatus = IsRussian ? $"Ошибка: {ex.Message}" : $"Error: {ex.Message}";
        }
#else
        await Task.CompletedTask;
#endif
    }

#if PLATFORM_WINDOWS
    private async Task PrepareOneClickAsync()
    {
        if (!Parent.DiscordHostsInstalled)
            ZapretStatus = Strings.ZapretOneTapInstallingHosts;
        await Parent.EnsureOneClickHostsInstalledAsync();

        try
        {
            if (ZapretActions.SetOneClickGameFilterDefault(ZapretEdition.V2))
            {
                _isRefreshingFilters = true;
                try
                {
                    SetProperty(ref _gameFilterModeIndex, (int)ZapretActions.GameFilterMode.All, nameof(GameFilterModeIndex));
                }
                finally
                {
                    _isRefreshingFilters = false;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] Zapret2 OneTap: Game filter default-set failed (non-fatal)");
        }
    }
#endif

    [RelayCommand]
    private async Task StartZapretWithSelectedStrategyAsync()
    {
#if PLATFORM_WINDOWS
        var idx = ZapretStrategyIndex;
        if (idx < 0 || idx >= ZapretStrategies.Count)
        {
            _logger.Warning("[VM] Zapret2 StartSelected: invalid index {Idx}", idx);
            return;
        }
        var strategyName = ZapretStrategies[idx];
        if (string.IsNullOrEmpty(strategyName)) return;

        if (!IsZapretMagicButtonEnabled || _disposed || Parent.IsDisposed) return;
        ReconcileOwnedExit();
        if (_stopPending) return;
        if (_zapret == null)
        {
            _zapret = new ZapretManager(ZapretEdition.V2, _logger);
            _zapret.ImmediateExitDetected += OnImmediateExit;
        }

        ZapretStatus = Strings.ZapretStartingSelected(strategyName);

        Action? restore = null;
        IDisposable? packagePin = null;
        try
        {
            var parsed = _parsedStrategies.FirstOrDefault(s => s.Name == strategyName);
            if (parsed == null && string.IsNullOrWhiteSpace(ZapretCustomArgs))
            {
                ZapretStatus = IsRussian
                    ? $"Стратегия «{strategyName}» не настроена (пустые аргументы). Выбери другую."
                    : $"Strategy '{strategyName}' is not configured (empty arguments). Pick another.";
                return;
            }
            var root = ZapretRuntimeDirectory.Root;
            if (!Directory.Exists(root))
            {
                ZapretStatus = Core.Localization.Strings.ZapretRepairPackage;
                return;
            }
            packagePin = ZapretRuntimeDirectory.TryLockInstallation(root);
            if (packagePin == null)
            {
                ZapretStatus = DownloadBusyStatus;
                return;
            }
            var launch = _zapret.PrepareStrategyStart(parsed?.BatPath, parsed?.Arguments ?? ZapretCustomArgs,
                verifyPackage: Parent.IsZapretV1OwnedOrRunning());
            if (!Parent.TrySuspendOwnedZapretV1ForSwitch(out restore)) return;
            launch();

            await Task.Delay(1500);
            if (_zapret.Pid is int pid)
            {
                MarkOwnedActive();
                ZapretWinningStrategy = strategyName;
                ZapretProbePassCount = 0;
                ZapretProbeTotalCount = 0;
                IsZapretFallback = false;
                ZapretStatus = Strings.ZapretRunningSelected(strategyName, pid);
                Parent.SaveSettingsFromChild();
            }
            else if (_zapret.HasOwnedProcess)
            {
                SetStopPending(true);
            }
            else
            {
                ZapretEnabled = false;
                IsZapretFallback = true;
                ZapretStatus = Strings.ZapretSelectedStrategyFailed(strategyName);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[VM] Zapret2 StartSelected threw");
            if (ex is InvalidOperationException) Parent.RefreshZapretConflictBanner();
            ZapretStatus = Strings.ZapretSelectedStrategyFailed(strategyName) + " (" + ex.Message + ")";
        }
        finally
        {
            using (packagePin)
                ZapretEditionSwitch.RestoreIfFailed(restore, ZapretEnabled, _zapret, StopOwned);
        }
        NotifySummaryChanged();
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task ForceFreshProbeAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed || Parent.IsDisposed) return;
        _forceFreshProbe = true;
        try
        {
            await ProbeAndStartAsync();
        }
        finally
        {
            _forceFreshProbe = false;
            NotifySummaryChanged();
        }
#else
        await Task.CompletedTask;
#endif
    }

#if PLATFORM_WINDOWS
    private async Task ProbeAndStartAsync(bool packagePinned = false)
    {
        if (!IsZapretMagicButtonEnabled || _disposed || Parent.IsDisposed) return;
        if (!Parent.IsZapretV1OwnedOrRunning() && ReportOtherZapretInstance()) return;
        if (_zapret == null)
        {
            _zapret = new ZapretManager(ZapretEdition.V2, _logger);
            _zapret.ImmediateExitDetected += OnImmediateExit;
        }

        using var cancellation = new CancellationTokenSource();
        _probeCts = cancellation;
        var ct = cancellation.Token;
        IsZapretProbing = true;
        _suppressAvToast = true;
        StartProbeElapsedTimer();
        Action? restore = null;
        IDisposable? installLock = null;
        try
        {
            if (ZapretRuntimeDirectory.TestRoot == null && !ZapretAutoStrategy.IsRunningAsAdmin())
            {
                ReportSweepWithoutWinner("not_admin");
                return;
            }
            if (!Directory.Exists(ZapretRuntimeDirectory.Root))
            {
                ReportSweepWithoutWinner("missing_package");
                return;
            }
            installLock = packagePinned ? null : ZapretRuntimeDirectory.LockInstallation(ZapretRuntimeDirectory.Root);
            if (!ZapretUpdater.IsInstalled(ZapretEdition.V2))
            {
                ReportSweepWithoutWinner("missing_package");
                return;
            }
            if (_zapret.HasDriverConflict())
            {
                ZapretStatus = Core.Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict);
                Parent.RefreshZapretConflictBanner();
                return;
            }
            if (Parent.IsZapretV1OwnedOrRunning() && !ZapretRuntimeDirectory.WithPackage(ZapretEdition.V2,
                    package => ZapretUpdater.HasUsableInstalledPackage(package, ZapretEdition.V2)))
            {
                ReportSweepWithoutWinner("missing_package");
                return;
            }
            if (!Parent.TrySuspendOwnedZapretV1ForSwitch(out restore) || ReportOtherZapretInstance()) return;

            if (_forceFreshProbe && (ZapretEnabled || IsRunning()))
            {
                if (!StopOwned()) return;
                ZapretEnabled = false;
            }
            IsZapretFallback = false;
            ZapretWinningStrategy = string.Empty;
            ZapretProbePassCount = ZapretProbeTotalCount = 0;
            var cached = _forceFreshProbe ? null : ZapretProbeCache.TryLoad(_logger, ZapretEdition.V2);
            if (cached?.IsRecentAndReliable() == true)
            {
                if (await TryApplyCachedWinnerAsync(cached.Strategy, ct))
                {
                    ZapretProbeCache.RecordSuccess(cached.Strategy, ZapretProbePassCount, ZapretProbeTotalCount,
                        _logger, ZapretEdition.V2);
                    RefreshProbeEvidence();
                    return;
                }
                ZapretProbeCache.RecordFailure(cached.Strategy, _logger, ZapretEdition.V2);
                RefreshProbeEvidence();
                if (_stopPending) return;
            }

            var progress = new Progress<ZapretAutoStrategy.StrategyProgress>(p =>
            {
                if (_probeCts != cancellation) return;
                ZapretProbeIndex = p.CurrentIndex - 1;
                ZapretProbeTotal = p.TotalCount;
                if (!string.IsNullOrEmpty(p.StrategyName)) ZapretProbeStrategy = p.StrategyName;
                ZapretProbePassCount = p.OkCount;
                ZapretProbeTotalCount = p.TotalChecks;
            });
            var sweep = await InstalledProbe(_zapret, progress, _logger, ct);
            LastProbeLogPath = sweep.ProbeLogPath;
            if (sweep.Diagnostic == ZapretAutoStrategy.StopPendingDiagnostic)
            {
                SetStopPending(true);
                return;
            }
            ct.ThrowIfCancellationRequested();
            if ((sweep.Diagnostic is null or "missing_package") && sweep.PerStrategyResults is { Count: > 0 } scores)
            {
                ZapretProbeCache.RecordSweepResults(sweep.Winner, scores, _logger, ZapretEdition.V2);
                RefreshProbeEvidence();
            }
            if (sweep.Winner != null)
                await StartSweepWinnerAsync(sweep, ct);
            else
                ReportSweepWithoutWinner(sweep.Diagnostic);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            ReportSweepWithoutWinner("canceled");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[VM] Zapret2 strategy probe failed");
            if (_stopPending) return;
            if (!IsRunning())
            {
                ZapretEnabled = false;
                IsZapretFallback = true;
            }
            ZapretStatus = $"Error: {ex.Message}";
        }
        finally
        {
            using (installLock)
                ZapretEditionSwitch.RestoreIfFailed(restore, ZapretEnabled, _zapret, StopOwned);

            _probeCts = null;
            IsZapretProbing = false;
            _suppressAvToast = false;
            ZapretProbeIndex = ZapretProbeTotal = 0;
            ZapretProbeStrategy = string.Empty;
            StopProbeElapsedTimer();
            if (_stopPending || !ZapretEnabled)
                ZapretProbePassCount = ZapretProbeTotalCount = 0;
        }
    }

    private async Task StartSweepWinnerAsync(ZapretAutoStrategy.StrategySweepResult sweep, CancellationToken ct)
    {
        if (ReportOtherZapretInstance()) return;
        var parsed = _parsedStrategies.FirstOrDefault(s => s.Name == sweep.Winner);
        if (parsed?.BatPath is not string path)
        {
            ReportSweepWithoutWinner("missing_package");
            return;
        }
        try
        {
            _zapret!.StartFromBat(path, parsed.Arguments);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] Could not start selected Zapret2 strategy");
            ReportSweepWithoutWinner("missing_package");
            return;
        }

        try
        {
            await Task.Delay(1500, ct);
            if (_zapret.Pid is not int pid)
            {
                if (_zapret.HasOwnedProcess)
                {
                    SetStopPending(true);
                    return;
                }
                IsZapretFallback = true;
                ZapretEnabled = false;
                ZapretStatus = IsRussian
                    ? $"Стратегия {parsed.Name} не запустилась"
                    : $"Strategy {parsed.Name} failed to start";
                return;
            }

            MarkOwnedActive();
            ZapretWinningStrategy = parsed.Name;
            ZapretStatus = IsRussian
                ? $"Работает [{parsed.Name}] (PID {pid})"
                : $"Running [{parsed.Name}] (PID {pid})";
            ZapretStrategyIndex = ZapretStrategies.IndexOf(parsed.Name);
            if (sweep.PerStrategyResults?.TryGetValue(parsed.Name, out var winnerScore) == true)
                (ZapretProbePassCount, ZapretProbeTotalCount) = (winnerScore.Passed, winnerScore.Total);
            else
                ZapretProbePassCount = ZapretProbeTotalCount = 0;
            Parent.SaveSettingsFromChild();
        }
        catch
        {
            StopOwned();
            throw;
        }
    }

    private void ReportSweepWithoutWinner(string? diagnostic)
    {
        if (_stopPending) return;
        if (diagnostic == "helper_active" && IsRunning())
        {
            SetStopPending(true);
            return;
        }
        if (!IsRunning())
        {
            IsZapretFallback = true;
            ZapretEnabled = false;
        }
        if (diagnostic is "helper_active" or "driver_conflict")
            Parent.RefreshZapretConflictBanner();
        ZapretStatus = diagnostic switch
        {
            "not_admin" => IsRussian
                ? "Нужны права администратора для подбора стратегии. Перезапустите VPNRouter от админа."
                : "Administrator rights required to probe strategies. Restart VPNRouter as admin.",
            "sweep_timeout" => IsRussian
                ? "Подбор стратегии превысил 10 минут. Проверьте интернет и попробуйте ещё раз."
                : "Strategy probe exceeded 10 min cap. Check network and retry.",
            "missing_package" => Core.Localization.Strings.ZapretRepairPackage,
            "helper_active" => Core.Localization.Strings.ZapretOtherHelper,
            "driver_conflict" => Core.Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict),
            "canceled" => IsRussian ? "Подбор отменён." : "Probe canceled.",
            _ => Strings.ZapretOneTapAllFailedToast,
        };
    }

    private async Task<bool> TryApplyCachedWinnerAsync(string strategy, CancellationToken ct)
    {
        var parsed = _parsedStrategies.FirstOrDefault(s => s.Name == strategy);
        if (parsed?.BatPath is not string path) return false;

        ZapretProbeStrategy = strategy;
        ZapretProbeTotal = 1;
        bool started = false;
        bool keep = false;
        try
        {
            _zapret!.StartFromBat(path, parsed.Arguments);
            started = true;
            await Task.Delay(1500, ct);
            if (_zapret.IsRunning)
            {
                var results = await ZapretAutoStrategy.CheckTargetsAsync(_logger, ct);
                ct.ThrowIfCancellationRequested();
                var passed = results.Count(o => o == ZapretAutoStrategy.ProbeOutcome.Success);
                if (_zapret.Pid is int pid && ZapretAutoStrategy.IsUsable(passed, results.Length))
                {
                    ZapretWinningStrategy = strategy;
                    MarkOwnedActive();
                    ZapretProbePassCount = passed;
                    ZapretProbeTotalCount = results.Length;
                    ZapretStatus = IsRussian
                        ? $"Работает [{strategy}] (PID {pid}, warm)"
                        : $"Running [{strategy}] (PID {pid}, warm)";
                    ZapretStrategyIndex = ZapretStrategies.IndexOf(strategy);
                    Parent.SaveSettingsFromChild();
                    keep = true;
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning(ex, "[VM] Could not apply cached Zapret2 strategy");
        }
        finally
        {
            if (started && !keep && !StopOwned())
                _logger.Warning("[VM] Could not confirm cached Zapret2 trial stopped");
        }
        return false;
    }
#endif

    [RelayCommand]
    private async Task RunZapretDiagnosticsAsync()
    {
#if PLATFORM_WINDOWS
        await RunActionAsync(Strings.RunDiagnostics,
            ct => ZapretActions.RunDiagnosticsAsync(ct, ZapretEdition.V2));
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task ClearDiscordCacheAsync()
    {
#if PLATFORM_WINDOWS
        await RunActionAsync(Strings.ClearDiscordCache,
            ct => ZapretActions.ClearDiscordCacheAsync(ct));
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task UpdateIpSetListAsync()
    {
#if PLATFORM_WINDOWS
        await RunActionAsync(IsRussian ? "Обновить IPSet" : "Update IPSet list",
            ct => ZapretActions.UpdateIpSetListAsync(ct, ZapretEdition.V2));
        _isRefreshingFilters = true;
        try { IpSetModeIndex = (int)ZapretActions.GetIpSetMode(ZapretEdition.V2); }
        finally { _isRefreshingFilters = false; }
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task ApplyZapretServiceStrategyAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed || Parent.IsDisposed) return;
        if (IsRunning() || Parent.IsZapretV1OwnedOrRunning())
        {
            ZapretStatus = Core.Localization.Strings.ZapretOtherHelper;
            return;
        }
        string? selection = SelectedStrategyName();
        await RunActionAsync(Strings.ZapretApplyServiceStrategy,
            ct => ZapretActions.ApplyServiceStrategyAsync(selection, ct, ZapretEdition.V2));
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task RunZapretTestsAsync()
    {
#if PLATFORM_WINDOWS
        await RunActionAsync(Strings.RunTestsLabel, ZapretActions.RunTestsAsync);
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private async Task RemoveZapretServiceAsync()
    {
#if PLATFORM_WINDOWS
        await RunActionAsync(IsRussian ? "Удалить службу zapret" : "Remove zapret service",
            ct => ZapretActions.RemoveZapretServiceAsync(ct));
#else
        await Task.CompletedTask;
#endif
    }

#if PLATFORM_WINDOWS
    private void StartProbeElapsedTimer()
    {
        _probeStartTime = DateTime.UtcNow;
        ZapretProbeElapsedSeconds = 0;
        _probeElapsedTimer?.Dispose();
        _probeElapsedTimer = new System.Threading.Timer(_ =>
        {
            if (_disposed) return;
            try
            {
                var elapsed = (int)(DateTime.UtcNow - _probeStartTime).TotalSeconds;
                Dispatcher.UIThread.Post(() => ZapretProbeElapsedSeconds = elapsed);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "[VM] Zapret2 probe elapsed tick failed");
            }
        }, null, dueTime: TimeSpan.FromSeconds(1), period: TimeSpan.FromSeconds(1));
    }

    private void StopProbeElapsedTimer()
    {
        _probeElapsedTimer?.Dispose();
        _probeElapsedTimer = null;
        ZapretProbeElapsedSeconds = 0;
    }

    private async Task RunActionAsync(string title,
        Func<CancellationToken, IAsyncEnumerable<string>> action)
    {
        if (_disposed || Parent.IsDisposed || Parent.IsRestartReserved || IsZapretActionRunning) return;
        IsZapretActionRunning = true;
        ZapretActionTitle = title;
        ZapretActionOutput.Clear();
        try
        {
            await Task.Run(async () =>
            {
                await foreach (var line in action(CancellationToken.None))
                {
                    var captured = line;
                    await Dispatcher.UIThread.InvokeAsync(() => ZapretActionOutput.Add(captured));
                }
            });
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[VM] Zapret2 action failed");
            await Dispatcher.UIThread.InvokeAsync(() => ZapretActionOutput.Add($"ERROR: {ex.Message}"));
        }
        finally { IsZapretActionRunning = false; }
    }
#endif

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(IsZapretSummaryVisible));
        OnPropertyChanged(nameof(IsZapretCacheStale));
        OnPropertyChanged(nameof(LblZapretSummaryHeader));
        OnPropertyChanged(nameof(LblZapretSummarySubtext));
        OnPropertyChanged(nameof(LblZapretCacheStatus));
    }

    private void RefreshProbeEvidence()
    {
        RefreshStrategiesDisplay();
        NotifySummaryChanged();
    }

    public string LblZapretHeroTitle
    {
        get
        {
            if (IsZapretProbing) return Strings.Zapret2TitleProbing;
            if (_stopPending) return Core.Localization.Strings.ZapretStopPendingTitle;
            if (ZapretEnabled && !string.IsNullOrEmpty(ZapretWinningStrategy))
                return Strings.Zapret2TitleRunning(ZapretWinningStrategy);
            if (IsZapretFallback) return Strings.ZapretOneTapTitleFallback;
            return Strings.Zapret2TitleStopped;
        }
    }

    public string LblZapretHeroLede
    {
        get
        {
            if (IsZapretProbing && ZapretProbeTotal > 0)
            {
                var name = string.IsNullOrEmpty(ZapretProbeStrategy) ? "..." : ZapretProbeStrategy;
                if (ZapretProbeTotalCount > 0)
                    return Strings.ZapretOneTapLedeProbingScored(
                        ZapretProbeIndex + 1, ZapretProbeTotal, name,
                        ZapretProbePassCount, ZapretProbeTotalCount);
                return Strings.ZapretOneTapLedeProbing(
                    ZapretProbeIndex + 1, ZapretProbeTotal, name);
            }
            if (_stopPending) return Core.Localization.Strings.ZapretStopPending;
            if (ZapretEnabled)
                return ZapretProbeTotalCount > 0
                    ? Core.Localization.Strings.ZapretRunningProbeScore(ZapretProbePassCount, ZapretProbeTotalCount)
                    : Strings.Zapret2LedeRunning;
            if (IsZapretFallback) return Strings.ZapretOneTapLedeFallback;
            return IsZapretInstalled ? Strings.Zapret2LedeStoppedInstalled : Strings.Zapret2LedeStoppedNotInstalled;
        }
    }

    public string LblZapretAirPill
    {
        get
        {
            var name = string.IsNullOrEmpty(ZapretWinningStrategy) ? "..." : ZapretWinningStrategy;
            if (ZapretProbeTotalCount > 0)
                return Strings.ZapretOneTapAirPillScored(name, ZapretProbePassCount, ZapretProbeTotalCount);
#if PLATFORM_WINDOWS
            var pid = _zapret?.Pid ?? 0;
#else
            const int pid = 0;
#endif
            return Strings.ZapretOneTapAirPill(name, pid);
        }
    }

    public string LblZapretProbeElapsed
    {
        get
        {
            if (!IsZapretProbing || ZapretProbeElapsedSeconds <= 0)
                return string.Empty;
            int? etaSec = null;
            if (ZapretProbeIndex > 0 && ZapretProbeTotal > 0)
            {
                var perConfig = (double)ZapretProbeElapsedSeconds / Math.Max(1, ZapretProbeIndex);
                var remaining = Math.Max(0, ZapretProbeTotal - ZapretProbeIndex);
                etaSec = (int)(perConfig * remaining);
            }
            return Strings.ZapretProbeElapsedAndEta(ZapretProbeElapsedSeconds, etaSec);
        }
    }

    public string LblZapretCacheStatus
    {
        get
        {
            var entry = ZapretProbeCache.TryLoad(_logger, ZapretEdition.V2);
            if (entry?.LastAttempt == ZapretProbeAttempt.SweepWithoutWinner)
                return Core.Localization.Strings.ZapretSummaryNoWinner;
            if (entry?.HasVerifiedScore() != true)
                return Strings.ZapretCacheEmpty;
            return Strings.ZapretCacheInfo(entry.Strategy, entry.SuccessRunCount);
        }
    }

    public bool IsZapretSummaryVisible
    {
        get
        {
            var e = ZapretProbeCache.TryLoad(_logger, ZapretEdition.V2);
            return e != null && e.LastAttempt != ZapretProbeAttempt.None;
        }
    }

    public bool IsZapretCacheStale
    {
        get
        {
            var e = ZapretProbeCache.TryLoad(_logger, ZapretEdition.V2);
            return e?.LastAttempt == ZapretProbeAttempt.Verified && e.IsStale();
        }
    }

    public string LblZapretSummaryHeader
    {
        get
        {
            var e = ZapretProbeCache.TryLoad(_logger, ZapretEdition.V2);
            return e?.LastAttempt switch
            {
                ZapretProbeAttempt.Verified when e.IsStale() => Strings.ZapretSummaryHeaderStale(e.Strategy),
                ZapretProbeAttempt.Verified => Core.Localization.Strings.ZapretSummaryVerified(e.Strategy),
                ZapretProbeAttempt.WarmCheckFailed => Core.Localization.Strings.ZapretSummaryRecheckFailed,
                ZapretProbeAttempt.SweepWithoutWinner => Core.Localization.Strings.ZapretSummaryNoWinner,
                _ => string.Empty,
            };
        }
    }

    public string LblZapretSummarySubtext
    {
        get
        {
            var e = ZapretProbeCache.TryLoad(_logger, ZapretEdition.V2);
            return e?.LastAttempt switch
            {
                ZapretProbeAttempt.Verified => Strings.ZapretSummarySubtextWithScore(
                    e.TargetsPassed, e.TargetsTotal, Parent.FormatRelativeTimeForChild(e.LastSuccessAt)),
                ZapretProbeAttempt.WarmCheckFailed => Core.Localization.Strings.ZapretSummaryAttemptAt(
                    Core.Localization.Strings.ZapretSummaryRecheckFailed, Parent.FormatRelativeTimeForChild(e.LastAttemptAt)),
                ZapretProbeAttempt.SweepWithoutWinner => Core.Localization.Strings.ZapretSummaryAttemptAt(
                    Core.Localization.Strings.ZapretSummaryNoWinner, Parent.FormatRelativeTimeForChild(e.LastAttemptAt)),
                _ => string.Empty,
            };
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
#if PLATFORM_WINDOWS
        StopProbeElapsedTimer();
        try
        {
            _avBlockToastCts?.Cancel();
            _avBlockToastCts?.Dispose();
            _avBlockToastCts = null;
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[VM] Zapret2 Dispose: toast CTS cleanup failed");
        }
#endif
    }
}
