using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.Core.Services;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.App.Localization;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    public bool IsZapretAvailable => OperatingSystem.IsWindows();

    [ObservableProperty] private bool _autostartVpn = false;
    [ObservableProperty] private bool _autostartZapret = false;
    [ObservableProperty] private bool _autostartTgProxy = false;
    [ObservableProperty] private bool _autostartUi = false;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblDpiToggle))]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroTitle))]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(LblZapretMagicButton))]
    [NotifyPropertyChangedFor(nameof(HasZapretStrategiesForQuickStart))]
    [NotifyPropertyChangedFor(nameof(IsOtherZapretEditionRunning))]
    private bool _zapretEnabled = false;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomStrategy))]
    private int _zapretStrategyIndex = 0;
    public bool IsCustomStrategy => ZapretStrategyIndex >= 0 && ZapretStrategyIndex < ZapretStrategies.Count
        && ZapretStrategies[ZapretStrategyIndex] == "custom";
    [ObservableProperty] private string _zapretCustomArgs = string.Empty;
    [ObservableProperty] private string _zapretStatus = Strings.Stopped;
    private bool _zapretStopPending = false;
    partial void OnZapretEnabledChanged(bool value)
    {
#if PLATFORM_WINDOWS
        _activeZapretOwner = value && _zapret?.HasOwnedProcess == true ? _zapret : null;
#endif
        Zapret2Vm?.NotifySiblingRunningStateChanged();
    }

    public string LblZapretEditionBadge => Strings.Zapret1EditionBadge(
        ZapretUpdater.IsInstalled() ? ZapretVersionText : null);

    public bool IsOtherZapretEditionRunning => Zapret2Vm?.ZapretEnabled == true && !ZapretEnabled;

    public string LblOtherZapretEditionNotice =>
        Strings.ZapretOtherEditionRunningNotice("Zapret 2", "Zapret 1");

    internal void NotifySiblingZapretRunningStateChanged() =>
        OnPropertyChanged(nameof(IsOtherZapretEditionRunning));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasZapretConflict))]
    [NotifyPropertyChangedFor(nameof(ZapretConflictDetails))]
    [NotifyPropertyChangedFor(nameof(CanResolveZapretConflict))]
    [NotifyPropertyChangedFor(nameof(IsZapretConflictProtected))]
    [NotifyPropertyChangedFor(nameof(LblZapretConflictConfirmPrompt))]
    private ZapretConflictSnapshot _zapretConflict = ZapretConflictSnapshot.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowZapretConflictInitialActions))]
    private bool _isZapretConflictConfirming;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowZapretConflictInitialActions))]
    [NotifyPropertyChangedFor(nameof(IsZapretConflictActionEnabled))]
    [NotifyPropertyChangedFor(nameof(IsZapretMagicButtonEnabled))]
    private bool _isResolvingZapretConflict;

    partial void OnIsResolvingZapretConflictChanged(bool value) =>
        Zapret2Vm?.NotifyRestartReservedChanged();

    public bool HasZapretConflict => ZapretConflict.HasConflict;
    public string ZapretConflictDetails => ZapretConflict.FormatDetails();
    public bool CanResolveZapretConflict => ZapretConflict.CanResolve;
    public bool IsZapretConflictProtected => ZapretConflict.HasProtectedVpnRouterConflict;
    public bool ShowZapretConflictInitialActions => !IsZapretConflictConfirming && !IsResolvingZapretConflict;
    public bool IsZapretConflictActionEnabled =>
        !IsResolvingZapretConflict && !IsZapretDownloading && !IsZapretProbing && (Zapret2Vm == null || !Zapret2Vm.IsBusy);
    public string LblZapretConflictConfirmPrompt =>
        Strings.ZapretConflictConfirmPrompt(ZapretConflict.FormatPlannedActions());

    public string L_ZapretConflictBannerTitle => Strings.ZapretConflictBannerTitle;
    public string L_ZapretConflictBannerIntro => Strings.ZapretConflictBannerIntro;
    public string L_ZapretConflictStopButton => Strings.ZapretConflictStopButton;
    public string L_ZapretConflictConfirmButton => Strings.ZapretConflictConfirmButton;
    public string L_ZapretConflictCancelButton => Strings.ZapretConflictCancelButton;
    public string L_ZapretConflictOpenServicesButton => Strings.ZapretConflictOpenServicesButton;
    public string L_ZapretConflictProtectedNotice => Strings.ZapretConflictProtectedNotice;
    public string L_ZapretConflictResolving => Strings.ZapretConflictResolving;

    private int? CurrentOwnedZapretPid()
    {
#if PLATFORM_WINDOWS
        return _zapret?.Pid ?? Zapret2Vm?.OwnedPid;
#else
        return null;
#endif
    }

    internal void RefreshZapretConflictBanner()
    {
        if (_disposed || IsResolvingZapretConflict || IsZapretConflictConfirming) return;
        var snapshot = ZapretConflictResolver.Inspect(CurrentOwnedZapretPid(), _logger);
        ZapretConflict = snapshot;
        if (!snapshot.HasConflict)
            IsZapretConflictConfirming = false;
    }

    internal void ClearZapretConflictBanner()
    {
        IsZapretConflictConfirming = false;
        ZapretConflict = ZapretConflictSnapshot.Empty;
    }

    [RelayCommand]
    private void DismissZapretConflict()
    {
        if (IsResolvingZapretConflict) return;
        ClearZapretConflictBanner();
    }

    [RelayCommand]
    private void BeginResolveZapretConflict()
    {
        if (!HasZapretConflict || !CanResolveZapretConflict || IsResolvingZapretConflict) return;
        IsZapretConflictConfirming = true;
    }

    [RelayCommand]
    private void CancelResolveZapretConflict()
    {
        IsZapretConflictConfirming = false;
    }

    [RelayCommand]
    private async Task ConfirmResolveZapretConflictAsync()
    {
        if (_disposed || IsResolvingZapretConflict || !IsZapretConflictConfirming || !ZapretConflict.CanResolve)
            return;

        var confirmedConflict = ZapretConflict;
        IsZapretConflictConfirming = false;
        IsResolvingZapretConflict = true;
        ZapretStatus = Strings.ZapretConflictResolving;
        if (Zapret2Vm != null) Zapret2Vm.ZapretStatus = Strings.ZapretConflictResolving;
        try
        {
            var result = await ZapretConflictResolver.ResolveAsync(
                confirmedConflict,
                CurrentOwnedZapretPid(),
                _logger);
            ZapretConflict = result.RemainingConflict;
            ZapretStatus = result.Summary;
            if (Zapret2Vm != null) Zapret2Vm.ZapretStatus = result.Summary;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] Zapret conflict resolution failed");
            ZapretStatus = ex.Message;
            if (Zapret2Vm != null) Zapret2Vm.ZapretStatus = ex.Message;
        }
        finally
        {
            IsResolvingZapretConflict = false;
        }
    }

    [RelayCommand]
    private void OpenWindowsServices()
    {
#if PLATFORM_WINDOWS
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var psi = new ProcessStartInfo(ZapretRuntimeDirectory.SystemFile("mmc.exe"))
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(ZapretRuntimeDirectory.SystemFile("services.msc"));
            ZapretRuntimeDirectory.SetProcessEnvironment(psi);
            using var viewer = Process.Start(psi);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] OpenWindowsServices failed");
            ZapretStatus = ex.Message;
        }
#endif
    }

#if PLATFORM_WINDOWS
    private ZapretManager? _activeZapretOwner;

    private void MarkOwnedZapretActive()
    {
        SetZapretStopPending(false);
        ClearZapretConflictBanner();
        ZapretEnabled = true;
        _activeZapretOwner = _zapret;
    }

    private void ReconcileOwnedZapretExit()
    {
        var owner = _zapret;
        if (owner == null || (!_zapretStopPending && !ReferenceEquals(_activeZapretOwner, owner))
            || owner.HasOwnedProcess)
            return;

        ClearZapretRunningState();
    }

    private void ClearZapretRunningState()
    {
        SetZapretStopPending(false);
        ZapretEnabled = false;
        ZapretWinningStrategy = string.Empty;
        ZapretProbePassCount = ZapretProbeTotalCount = 0;
        IsZapretFallback = false;
        ZapretStatus = Strings.Stopped;
    }

    private void SetZapretStopPending(bool pending)
    {
        if (pending) ZapretStatus = Core.Localization.Strings.ZapretStopPending;
        if (_zapretStopPending == pending) return;
        _zapretStopPending = pending;
        OnPropertyChanged(nameof(LblZapretMagicButton));
        OnPropertyChanged(nameof(LblZapretHeroTitle));
        OnPropertyChanged(nameof(LblZapretHeroLede));
        OnPropertyChanged(nameof(ZapretBadgeTooltip));
    }
#endif
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblDiscordHosts))]
    private bool _discordHostsInstalled = false;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretEditionBadge))]
    private string _zapretVersionText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretMagicButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(IsZapretConflictActionEnabled))]
    private bool _isZapretDownloading = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasZapretStrategiesForQuickStart))]
    private System.Collections.ObjectModel.ObservableCollection<string> _zapretStrategies = new();

    [ObservableProperty]
    private System.Collections.ObjectModel.ObservableCollection<ZapretStrategyDisplayItem> _zapretStrategiesDisplay = new();

    public bool HasZapretStrategiesForQuickStart =>
        ZapretStrategies != null
        && ZapretStrategies.Count > 0
        && !IsZapretProbing
        && !ZapretEnabled;
    [ObservableProperty] private bool _receivePrereleases = false;

    private bool _suppressZapretAvToast = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroTitle))]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(IsZapretMagicButtonEnabled))]
    [NotifyPropertyChangedFor(nameof(IsZapretConflictActionEnabled))]
    [NotifyPropertyChangedFor(nameof(HasZapretStrategiesForQuickStart))]
    private bool _isZapretProbing = false;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    private int _zapretProbeIndex = 0;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    private int _zapretProbeTotal = 0;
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
    private int _zapretProbePassCount = 0;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(LblZapretAirPill))]
    private int _zapretProbeTotalCount = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastProbeLog))]
    private string? _lastProbeLogPath = null;

    public bool HasLastProbeLog => !string.IsNullOrEmpty(LastProbeLogPath);

    public string LblOpenProbeLog =>
        IsRussian ? "Открыть лог проверки" : "Open probe log";

    public string LblStrategyBadgeLegend =>
        IsRussian
            ? "✓ работает   ⚠ частично   ✗ не работает   ◌ не проверена   ⏱ устарело"
            : "✓ working   ⚠ partial   ✗ failed   ◌ untested   ⏱ stale";

    public string LblZapretRunSelected =>
        IsRussian ? "Запустить" : "Run";

    [RelayCommand]
    private void OpenProbeLog()
    {
        var path = LastProbeLogPath;
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(path)) return;
        try
        {
            var root = ZapretRuntimeDirectory.PrepareRoot();
            if (!string.Equals(Path.GetDirectoryName(path), root, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(path).StartsWith("zapret-probe-", StringComparison.Ordinal) ||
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
            using var viewer = System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] OpenProbeLog failed for {Path}", path);
            ZapretStatus = ex.Message;
        }
    }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroTitle))]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    private bool _isZapretFallback = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasZapretAvBlockToast))]
    private string _zapretAvBlockToast = string.Empty;

    public bool HasZapretAvBlockToast => !string.IsNullOrWhiteSpace(ZapretAvBlockToast);

    private System.Threading.CancellationTokenSource? _zapretAvBlockToastCts;

    private void OnZapretImmediateExit()
    {
        if (_suppressZapretAvToast) return;

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            ZapretAvBlockToast = Strings.ZapretAvBlockToast;
            var oldCts = _zapretAvBlockToastCts;
            _zapretAvBlockToastCts = new System.Threading.CancellationTokenSource();
            var token = _zapretAvBlockToastCts.Token;
            if (oldCts != null)
            {
                try { oldCts.Cancel(); } catch (ObjectDisposedException) { }
                oldCts.Dispose();
            }
            _ = System.Threading.Tasks.Task.Delay(8000, token).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (!token.IsCancellationRequested) ZapretAvBlockToast = string.Empty;
                });
            }, System.Threading.Tasks.TaskScheduler.Default);
        });
    }

    [RelayCommand]
    private async Task CopyZapretWhitelistPathAsync()
    {
        var path = ZapretUpdater.PackageDisplayPath;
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
            _logger.Debug(ex, "[VM] Failed to copy Zapret whitelist path");
        }
    }

    [RelayCommand]
    private void DismissZapretAvBlockToast() => ZapretAvBlockToast = string.Empty;

    partial void OnAutostartZapretChanged(bool value)
    {
        if (_isLoadingUI) return;
        try { SaveSettings(); }
        catch (Exception ex) { _logger.Warning(ex, "[VM] Auto-save on AutostartZapret change failed"); }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretStatusSection))]
    [NotifyPropertyChangedFor(nameof(IsZapretStrategySection))]
    [NotifyPropertyChangedFor(nameof(IsZapretHostsSection))]
    [NotifyPropertyChangedFor(nameof(IsZapretFiltersSection))]
    [NotifyPropertyChangedFor(nameof(IsZapretAdvancedSection))]
    private int _selectedZapretSectionIndex;

    public bool IsZapretStatusSection => SelectedZapretSectionIndex == 0;
    public bool IsZapretStrategySection => SelectedZapretSectionIndex == 1;
    public bool IsZapretHostsSection => SelectedZapretSectionIndex == 2;
    public bool IsZapretFiltersSection => SelectedZapretSectionIndex == 3;
    public bool IsZapretAdvancedSection => SelectedZapretSectionIndex == 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblFlowsealHosts))]
    private bool _flowsealHostsInstalled;
    [ObservableProperty] private int _gameFilterModeIndex = -1;
    [ObservableProperty] private int _ipSetModeIndex;
    [ObservableProperty] private bool _zapretAutoUpdateCheck;
#if PLATFORM_WINDOWS
    private bool _isRefreshingZapretFilters;
#endif

    public string LblFlowsealHosts => IsRussian
        ? (FlowsealHostsInstalled ? "Убрать Flowseal hosts" : "Добавить Flowseal hosts")
        : (FlowsealHostsInstalled ? "Remove Flowseal hosts" : "Add Flowseal hosts");

    public bool IsZapretToolSelected => SelectedToolIndex == 0;
    public bool IsZapret2ToolSelected => SelectedToolIndex == 1;

    internal bool IsZapretV1OwnedOrRunning() => IsZapretRunning();

#if PLATFORM_WINDOWS
    internal bool TrySuspendOwnedZapretV1ForSwitch(out Action? restore)
    {
        restore = null;
        if (IsZapretDownloading || IsZapretProbing || IsZapretActionRunning
            || StartZapretWithSelectedStrategyCommand.IsRunning || ToggleZapretCommand.IsRunning)
        {
            Zapret2Vm.ZapretStatus = Core.Localization.Strings.ZapretRestartPending;
            return false;
        }
        ReconcileOwnedZapretExit();
        if (_zapretStopPending)
        {
            Zapret2Vm.ZapretStatus = Core.Localization.Strings.ZapretStopPending;
            return false;
        }
        if (!ZapretEnabled && !IsZapretRunning()) return true;

        Action? restart;
        try { restart = _zapret?.SuspendOwnedStrategy(); }
        catch (InvalidOperationException ex)
        {
            _logger.Warning(ex, "[VM] Could not suspend Zapret for the edition switch");
            SetZapretStopPending(true);
            Zapret2Vm.ZapretStatus = Core.Localization.Strings.ZapretStopPending;
            return false;
        }

        var strategy = ZapretWinningStrategy;
        var (passed, total) = (ZapretProbePassCount, ZapretProbeTotalCount);
        if (restart != null)
        {
            restore = () =>
            {
                if (_disposed || _restartReserved) return;
                try
                {
                    restart();
                    if (_zapret?.Pid is int pid)
                    {
                        MarkOwnedZapretActive();
                        ZapretWinningStrategy = strategy;
                        (ZapretProbePassCount, ZapretProbeTotalCount) = (passed, total);
                        ZapretStatus = Strings.ZapretRunningSelected(strategy, pid);
                    }
                    else if (!StopZapret()) return;
                    else ZapretStatus = Strings.ZapretSelectedStrategyFailed(strategy);
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "[VM] Could not restore Zapret after the edition switch failed");
                    ZapretStatus = Strings.ZapretSelectedStrategyFailed(strategy) + " (" + ex.Message + ")";
                }
                SaveSettings();
            };
        }
        ClearZapretRunningState();
        SaveSettings();
        return true;
    }
#endif

    private bool StopZapret()
    {
#if PLATFORM_WINDOWS
        if (_zapret?.TryStop() == false)
        {
            SetZapretStopPending(true);
            return false;
        }
        SetZapretStopPending(false);
#endif
        return true;
    }

    private bool IsZapretRunning()
    {
#if PLATFORM_WINDOWS
        return _zapret?.HasOwnedProcess == true;
#else
        return false;
#endif
    }

    private void LoadZapretStrategies()
    {
        var names = new List<string>();

#if PLATFORM_WINDOWS
        var zapretActuallyInstalled = ZapretUpdater.IsInstalled();
        if (zapretActuallyInstalled)
        {
            _parsedStrategies = VPNRouter.Core.Services.ZapretUpdater.ParseStrategies();
            names.AddRange(_parsedStrategies.Select(s => s.Name));
            ZapretVersionText = VPNRouter.Core.Services.ZapretUpdater.GetLocalVersion() ?? "?";
        }
        else
        {
            _parsedStrategies = new();
            ZapretVersionText = IsRussian ? "Не установлен" : "Not installed";
        }
#else
        var zapretActuallyInstalled = false;
#endif
        if (_parsedStrategies.Count == 0 && !zapretActuallyInstalled)
        {
            names.Add("multisplit");
            names.Add("fake+multisplit");
        }
        else if (_parsedStrategies.Count == 0 && zapretActuallyInstalled)
        {
            _logger.Warning(
                "[VM] LoadZapretStrategies: Zapret install dir exists but ParseStrategies returned 0 — likely install corruption");
        }
        names.Add("custom");

        ZapretStrategies = new System.Collections.ObjectModel.ObservableCollection<string>(names);

        RefreshZapretStrategiesDisplay();

        TryRestoreLastProbeLog();

        var saved = _settings.App.ZapretStrategy;
        var idx = names.IndexOf(saved);
        if (idx < 0
            && _parsedStrategies.Count > 0
            && (string.Equals(saved, "multisplit", StringComparison.OrdinalIgnoreCase)
                || string.Equals(saved, "fake+multisplit", StringComparison.OrdinalIgnoreCase)))
        {
            _logger.Information(
                "[VM] Migrating saved ZapretStrategy '{Old}' (stub, no longer listed) → '{New}'",
                saved, _parsedStrategies[0].Name);
            idx = names.IndexOf(_parsedStrategies[0].Name);
        }
        ZapretStrategyIndex = idx >= 0 ? idx : 0;
    }

    private void TryRestoreLastProbeLog()
    {
        try
        {
            var logsDir = ZapretRuntimeDirectory.Root;
            if (!Directory.Exists(logsDir)) return;
            logsDir = ZapretRuntimeDirectory.PrepareRoot();
            var newest = Directory.GetFiles(logsDir, "zapret-probe-*.log")
                .Where(p => (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(p => File.GetLastWriteTimeUtc(p))
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(newest))
            {
                LastProbeLogPath = newest;
                _logger.Debug("[VM] TryRestoreLastProbeLog: {Path}", newest);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[VM] TryRestoreLastProbeLog failed (non-fatal)");
        }
    }

    private void RefreshZapretStrategiesDisplay()
    {
        ZapretProbeCacheEntry? cached = null;
#if PLATFORM_WINDOWS
        cached = ZapretProbeCache.TryLoad(_logger);
#endif

        var newDisplay = new ObservableCollection<ZapretStrategyDisplayItem>();
        foreach (var name in ZapretStrategies)
        {
            if (cached == null)
            {
                newDisplay.Add(FormatZapretStrategyScore(name, 0, 0));
            }
            else if (name == cached.Strategy && cached.LastAttempt == ZapretProbeAttempt.Verified)
            {
                newDisplay.Add(cached.IsStale()
                    ? new ZapretStrategyDisplayItem { NameText = name, Glyph = "⏱", Kind = ZapretStrategyDisplayKind.Stale }
                    : FormatZapretStrategyScore(name, cached.TargetsPassed, cached.TargetsTotal));
            }
            else if ((name != cached.Strategy || cached.LastAttempt == ZapretProbeAttempt.SweepWithoutWinner)
                && cached.PerStrategyResults.TryGetValue(name, out var result))
            {
                newDisplay.Add(FormatZapretStrategyScore(name, result.Passed, result.Total));
            }
            else
            {
                newDisplay.Add(FormatZapretStrategyScore(name, 0, 0));
            }
        }
        ZapretStrategiesDisplay = newDisplay;
    }

    private static ZapretStrategyDisplayItem FormatZapretStrategyScore(string name, int passed, int total)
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

#if PLATFORM_WINDOWS
    internal Func<Serilog.ILogger, ZapretUpdater> CreateZapretUpdater { get; set; } = logger => new(logger);
#endif

    [RelayCommand]
    private Task UpdateZapretAsync() => TryUpdateZapretAsync();

    private enum ZapretUpdateOutcome { Blocked, Installed, AcquisitionFailed }

    private async Task<ZapretUpdateOutcome> TryUpdateZapretAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed) return ZapretUpdateOutcome.Blocked;
        IsZapretDownloading = true;
        bool hadOwnedProcess = _zapret?.HasOwnedProcess == true;
        bool published = false;
        ZapretStatus = IsRussian ? "Загрузка zapret..." : "Downloading zapret...";

        try
        {
            if (_zapret == null)
            {
                _zapret = new ZapretManager(_logger);
                _zapret.ImmediateExitDetected += OnZapretImmediateExit;
            }
            if (_zapret.HasDriverConflict())
            {
                ZapretStatus = Core.Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict);
                RefreshZapretConflictBanner();
                return ZapretUpdateOutcome.Blocked;
            }
            var updater = CreateZapretUpdater(_logger);
            updater.StatusChanged += s =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (IsZapretDownloading) ZapretStatus = s; });

            await updater.DownloadAndExtractAsync(System.Threading.CancellationToken.None, _zapret);
            published = true;
            ZapretEnabled = false;
            if (_disposed || _restartReserved) return ZapretUpdateOutcome.Blocked;

            using (var packagePin = ZapretRuntimeDirectory.TryLockInstallation(ZapretRuntimeDirectory.Root))
            {
                if (packagePin == null)
                {
                    ZapretStatus = ZapretDownloadBusyStatus;
                    return ZapretUpdateOutcome.Blocked;
                }
                LoadZapretStrategies();
                OnPropertyChanged(nameof(LblUpdateZapret));
                SetProperty(ref _gameFilterModeIndex, (int?)ZapretActions.GetConfiguredGameFilterMode() ?? -1, nameof(GameFilterModeIndex));
                SetProperty(ref _ipSetModeIndex, (int)ZapretActions.GetIpSetMode(), nameof(IpSetModeIndex));
                SetProperty(ref _zapretAutoUpdateCheck, ZapretActions.IsAutoUpdateCheckEnabled(), nameof(ZapretAutoUpdateCheck));
            }

            var migration = await ZapretLegacyServices.RetryAsync(_logger);
            ZapretStatus = migration.Message ?? (IsRussian
                ? $"zapret {ZapretVersionText} установлен"
                : $"zapret {ZapretVersionText} installed");
            return ZapretUpdateOutcome.Installed;
        }
        catch (VPNRouter.Core.Services.ZapretDownloadException zex)
        {
            _logger.Warning("[VM] Zapret download failed: {Category} {Msg}", zex.Category, zex.Message);
            ZapretStatus = FormatZapretError(zex);
            if (!published && zex.Category is (ZapretErrorCategory.GitHubRateLimit or ZapretErrorCategory.GitHubServerError
                or ZapretErrorCategory.Network or ZapretErrorCategory.Corrupted or ZapretErrorCategory.Invalid))
                return ZapretUpdateOutcome.AcquisitionFailed;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[VM] Zapret download failed (uncategorized)");
            ZapretStatus = IsRussian
                ? $"Ошибка загрузки: {ex.Message}"
                : $"Download error: {ex.Message}";
            if (!published && ex is (System.Net.Http.HttpRequestException or System.Text.Json.JsonException))
                return ZapretUpdateOutcome.AcquisitionFailed;
        }
        finally
        {
            if (hadOwnedProcess && _zapret?.HasOwnedProcess == false) ZapretEnabled = false;
            IsZapretDownloading = false;
        }
#endif
        return ZapretUpdateOutcome.Blocked;
    }

#if PLATFORM_WINDOWS
    private string ZapretDownloadBusyStatus => IsRussian
        ? "Загрузка уже идёт — дождитесь завершения."
        : "Download already in progress — wait for it to finish.";

    private string FormatZapretError(VPNRouter.Core.Services.ZapretDownloadException zex)
    {
        return zex.Category switch
        {
            VPNRouter.Core.Services.ZapretErrorCategory.Concurrent => ZapretDownloadBusyStatus,
            VPNRouter.Core.Services.ZapretErrorCategory.Blocked => zex.Message,
            VPNRouter.Core.Services.ZapretErrorCategory.GitHubRateLimit => IsRussian
                ? "GitHub временно ограничил запросы. Попробуйте через ~15 минут."
                : "GitHub rate-limited us. Try again in ~15 minutes.",
            VPNRouter.Core.Services.ZapretErrorCategory.GitHubServerError => IsRussian
                ? "GitHub недоступен. Повторите попытку через минуту."
                : "GitHub is temporarily down. Try again in a minute.",
            VPNRouter.Core.Services.ZapretErrorCategory.Network => IsRussian
                ? $"Сбой сети: {zex.Message}"
                : zex.Message,
            VPNRouter.Core.Services.ZapretErrorCategory.Corrupted => IsRussian
                ? "Скачанный файл повреждён. Нажмите «Скачать» ещё раз."
                : "Downloaded file is corrupted. Click Download to retry.",
            VPNRouter.Core.Services.ZapretErrorCategory.Invalid => IsRussian
                ? $"Формат релиза изменился: {zex.Message}"
                : zex.Message,
            VPNRouter.Core.Services.ZapretErrorCategory.FileSystem => IsRussian
                ? $"Ошибка файловой системы: {zex.Message}"
                : zex.Message,
            _ => IsRussian
                ? $"Ошибка: {zex.Message}"
                : $"Error: {zex.Message}",
        };
    }
#endif

    [RelayCommand]
    private async Task ToggleZapretAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed) return;
        ReconcileOwnedZapretExit();
        if (ZapretEnabled || IsZapretRunning())
        {
            if (!StopZapret()) return;
            ClearZapretRunningState();
            SaveSettings();
            return;
        }

        if (!VPNRouter.Core.Services.ZapretUpdater.IsInstalled())
        {
            if (await TryUpdateZapretAsync() != ZapretUpdateOutcome.Installed) return;
            if (_disposed || _restartReserved || !VPNRouter.Core.Services.ZapretUpdater.IsInstalled()) return;
        }

        Action? restore = null;
        IDisposable? packagePin = null;
        try
        {
            if (_zapret == null)
            {
                _zapret = new ZapretManager(_logger);
                _zapret.ImmediateExitDetected += OnZapretImmediateExit;
            }
            var strategyName = ZapretStrategyIndex >= 0 && ZapretStrategyIndex < ZapretStrategies.Count
                ? ZapretStrategies[ZapretStrategyIndex] : "multisplit";

            packagePin = ZapretRuntimeDirectory.TryLockInstallation(ZapretRuntimeDirectory.Root);
            if (packagePin == null)
            {
                ZapretStatus = ZapretDownloadBusyStatus;
                return;
            }
            var parsed = _parsedStrategies.FirstOrDefault(s => s.Name == strategyName);
            if (parsed == null && strategyName is not ("custom" or "multisplit" or "fake+multisplit"))
            {
                ZapretStatus = $"Strategy not found: {strategyName}";
                return;
            }
            var args = strategyName switch
            {
                "custom" => ZapretCustomArgs,
                "multisplit" or "fake+multisplit" => ZapretManager.BuildLegacyArgs(strategyName),
                _ => parsed!.Arguments,
            };
            var launch = _zapret.PrepareStrategyStart(parsed?.BatPath, args, verifyPackage: Zapret2Vm.IsRunning());
            if (!Zapret2Vm.TrySuspendOwnedForSwitch(out restore)) return;
            launch();

            await Task.Delay(1500);
            if (_zapret.Pid is int pid)
            {
                MarkOwnedZapretActive();
                ZapretWinningStrategy = strategyName;
                ZapretStatus = IsRussian
                    ? $"Работает [{strategyName}] (PID {pid})"
                    : $"Running [{strategyName}] (PID {pid})";
            }
            else if (_zapret.HasOwnedProcess)
            {
                SetZapretStopPending(true);
            }
            else
            {
                ZapretEnabled = false;
                ZapretStatus = IsRussian
                    ? "Ошибка: winws.exe завершился сразу. Проверьте стратегию."
                    : "Error: winws.exe exited immediately. Check strategy.";
            }
            SaveSettings();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[VM] Zapret start failed");
            ZapretStatus = $"Error: {ex.Message}";
            ZapretEnabled = false;
        }
        finally
        {
            using (packagePin)
                if (_zapret != null) ZapretEditionSwitch.RestoreIfFailed(restore, ZapretEnabled, _zapret, StopZapret);
        }
#endif
    }

    public string LblZapretMagicButton => ZapretEnabled || _zapretStopPending
        ? Strings.ZapretOneTapStopButton
        : Strings.ZapretOneTapStartButton;

    public bool IsZapretMagicButtonEnabled =>
        !_restartReserved && !IsZapretDownloading && !IsZapretProbing && !IsZapretActionRunning && !IsResolvingZapretConflict;

    public string L_ZapretOneTapTune => Strings.ZapretOneTapTune;

    public string L_ZapretOneTapStep1 => Strings.ZapretOneTapStep1;
    public string L_ZapretOneTapStep2 => Strings.ZapretOneTapStep2;
    public string L_ZapretOneTapStep3 => Strings.ZapretOneTapStep3;

    public string L_ZapretForceFreshProbeButton => Strings.ZapretForceFreshProbeButton;
    public string L_ZapretClearCacheButton => Strings.ZapretClearCacheButton;

    public string L_ZapretReverifyButton => Strings.ZapretReverifyButton;
    public string L_ZapretReverifyHint => Strings.ZapretReverifyHint;
    public string L_ZapretSummaryDetailsButton => Strings.ZapretSummaryDetailsButton;
    public string L_ZapretSummaryStaleHint => Strings.ZapretSummaryStaleHint;
    public string L_ZapretCancelProbeButton => Strings.ZapretCancelProbeButton;

    [RelayCommand]
    private async Task ZapretOneClickAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed) return;
        ReconcileOwnedZapretExit();
        if (ZapretEnabled || IsZapretRunning())
        {
            if (!StopZapret()) return;
            ClearZapretRunningState();
            SaveSettings();
            return;
        }
        if (!Zapret2Vm.IsRunning() && ReportOtherZapretInstance()) return;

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
                    ZapretStatus = ZapretDownloadBusyStatus;
                    return;
                }
                if (ZapretRuntimeDirectory.HasWinws2(root))
                {
                    ZapretStatus = Core.Localization.Strings.ZapretWinws2PackageRetained;
                    return;
                }
                installed = ZapretUpdater.IsInstalled();
                if (installed)
                {
                    needsRepair = !ZapretRuntimeDirectory.WithPackage(ZapretUpdater.HasUsableInstalledPackage);
                    localTag = ZapretUpdater.GetLocalVersion();
                    updateOlderPackage = ZapretUpdater.ShouldUpdateToCompatibleRelease(localTag)
                        && ZapretActions.IsAutoUpdateCheckEnabled();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The updater can repair an unreadable installation under its own lock.
            _logger.Debug(ex, "[VM] OneTap: could not read the installed Zapret package");
        }

        var outcome = ZapretUpdateOutcome.Installed;
        if (!installed)
        {
            ZapretStatus = Strings.ZapretOneTapDownloading;
            if (await TryUpdateZapretAsync() != ZapretUpdateOutcome.Installed) return;
        }
        else if (needsRepair || updateOlderPackage)
        {
            const string targetTag = ZapretUpdater.CompatibleReleaseTag;
            _logger.Information("[VM] OneTap: acquiring Zapret {Target} for installed version {Local}, repair={Repair}",
                targetTag, localTag, needsRepair);
            ZapretStatus = needsRepair ? Strings.ZapretOneTapDownloading
                : IsRussian ? $"Обновление Zapret до {targetTag}…" : $"Updating Zapret to {targetTag}…";
            outcome = await TryUpdateZapretAsync();
        }

        if (outcome == ZapretUpdateOutcome.Blocked || _disposed || !IsZapretMagicButtonEnabled) return;
        bool fallback = outcome == ZapretUpdateOutcome.AcquisitionFailed;
        try
        {
            var root = ZapretRuntimeDirectory.Root;
            if (!Directory.Exists(root)) return;
            using var packagePin = ZapretRuntimeDirectory.TryLockInstallation(root);
            if (packagePin == null)
            {
                if (!fallback) ZapretStatus = ZapretDownloadBusyStatus;
                return;
            }
            if (ZapretRuntimeDirectory.HasWinws2(root))
            {
                if (!fallback) ZapretStatus = Core.Localization.Strings.ZapretWinws2PackageRetained;
                return;
            }
            if (fallback)
            {
                if ((ZapretRuntimeDirectory.TestRoot == null && !ZapretAutoStrategy.IsRunningAsAdmin()) ||
                    _zapret is not { HasOwnedProcess: false } || _zapret.HasDriverConflict() ||
                    (!Zapret2Vm.IsRunning() && ZapretAutoStrategy.AnyWinwsRunning()) ||
                    !ZapretRuntimeDirectory.WithPackage(ZapretUpdater.HasUsableInstalledPackage))
                    return;
                _logger.Information("[VM] OneTap: continuing with installed Zapret after update failure");
            }
            else if (!ZapretUpdater.IsInstalled()) return;

            await PrepareOneClickZapretAsync();
            await ProbeAndStartZapretAsync(packagePinned: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning(ex, "[VM] OneTap: could not pin the installed Zapret package");
            if (!fallback) ZapretStatus = IsRussian ? $"Ошибка: {ex.Message}" : $"Error: {ex.Message}";
        }
#endif
    }

#if PLATFORM_WINDOWS
    internal async Task EnsureOneClickHostsInstalledAsync()
    {
        if (!DiscordHostsInstalled)
        {
            try
            {
                ToggleDiscordHosts();
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[VM] OneTap: Discord hosts install failed (non-fatal, continuing to probe)");
            }
        }

        if (!FlowsealHostsInstalled)
        {
            try
            {
                await ToggleFlowsealHostsAsync();
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[VM] OneTap: Flowseal hosts install failed (non-fatal, continuing to probe)");
            }
        }
    }

    private async Task PrepareOneClickZapretAsync()
    {
        if (!DiscordHostsInstalled)
            ZapretStatus = Strings.ZapretOneTapInstallingHosts;
        await EnsureOneClickHostsInstalledAsync();

        try
        {
            if (ZapretActions.SetOneClickGameFilterDefault())
            {
                // The setting was committed under the package lock. Only refresh the binding here.
                SetProperty(ref _gameFilterModeIndex, (int)ZapretActions.GameFilterMode.All, nameof(GameFilterModeIndex));
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] OneTap: Game filter default-set failed (non-fatal)");
        }
    }

    private bool _forceFreshProbe;
#endif

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LblZapretHeroLede))]
    [NotifyPropertyChangedFor(nameof(LblZapretProbeElapsed))]
    private int _zapretProbeElapsedSeconds;

    private DateTime _zapretProbeStartTime;
    private System.Threading.Timer? _zapretProbeElapsedTimer;

    public string L_ZapretStartSelectedStrategyButton => Strings.ZapretStartSelectedStrategyButton;
    public string L_ZapretStartSelectedStrategyHint => Strings.ZapretStartSelectedStrategyHint;

    [RelayCommand]
    private async Task StartZapretWithSelectedStrategyAsync()
    {
#if PLATFORM_WINDOWS
        var idx = ZapretStrategyIndex;
        if (idx < 0 || idx >= ZapretStrategies.Count)
        {
            _logger.Warning("[VM] StartZapretWithSelectedStrategy: invalid index {Idx}", idx);
            return;
        }
        var strategyName = ZapretStrategies[idx];
        if (string.IsNullOrEmpty(strategyName))
        {
            _logger.Warning("[VM] StartZapretWithSelectedStrategy: empty name at {Idx}", idx);
            return;
        }

        if (!IsZapretMagicButtonEnabled || _disposed) return;
        ReconcileOwnedZapretExit();
        if (_zapretStopPending) return;
        if (_zapret == null)
        {
            _zapret = new ZapretManager(_logger);
            _zapret.ImmediateExitDetected += OnZapretImmediateExit;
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
                ZapretStatus = ZapretDownloadBusyStatus;
                return;
            }
            var launch = _zapret.PrepareStrategyStart(parsed?.BatPath, parsed?.Arguments ?? ZapretCustomArgs,
                verifyPackage: Zapret2Vm.IsRunning());
            if (!Zapret2Vm.TrySuspendOwnedForSwitch(out restore)) return;
            launch();

            await Task.Delay(1500);
            if (_zapret.Pid is int pid)
            {
                MarkOwnedZapretActive();
                ZapretWinningStrategy = strategyName;
                ZapretProbePassCount = 0;
                ZapretProbeTotalCount = 0;
                IsZapretFallback = false;
                ZapretStatus = Strings.ZapretRunningSelected(strategyName, pid);
                SaveSettings();
            }
            else if (_zapret.HasOwnedProcess)
            {
                SetZapretStopPending(true);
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
            _logger.Error(ex, "[VM] StartZapretWithSelectedStrategy threw");
            if (ex is InvalidOperationException) RefreshZapretConflictBanner();
            ZapretStatus = Strings.ZapretSelectedStrategyFailed(strategyName) + " (" + ex.Message + ")";
        }
        finally
        {
            using (packagePin)
                ZapretEditionSwitch.RestoreIfFailed(restore, ZapretEnabled, _zapret, StopZapret);
        }
        NotifyZapretSummaryChanged();
#else
        await Task.CompletedTask;
#endif
    }

    private void StartZapretProbeElapsedTimer()
    {
        _zapretProbeStartTime = DateTime.UtcNow;
        ZapretProbeElapsedSeconds = 0;
        _zapretProbeElapsedTimer?.Dispose();
        _zapretProbeElapsedTimer = new System.Threading.Timer(_ =>
        {
            if (_disposed) return;
            try
            {
                var elapsed = (int)(DateTime.UtcNow - _zapretProbeStartTime).TotalSeconds;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    ZapretProbeElapsedSeconds = elapsed;
                });
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "[VM] Probe elapsed tick failed");
            }
        }, null, dueTime: TimeSpan.FromSeconds(1), period: TimeSpan.FromSeconds(1));
    }

    private void StopZapretProbeElapsedTimer()
    {
        _zapretProbeElapsedTimer?.Dispose();
        _zapretProbeElapsedTimer = null;
        ZapretProbeElapsedSeconds = 0;
    }

    private void NotifyZapretSummaryChanged()
    {
        OnPropertyChanged(nameof(IsZapretSummaryVisible));
        OnPropertyChanged(nameof(IsZapretCacheStale));
        OnPropertyChanged(nameof(LblZapretSummaryHeader));
        OnPropertyChanged(nameof(LblZapretSummarySubtext));
        OnPropertyChanged(nameof(LblZapretCacheStatus));
    }

    private void RefreshZapretProbeEvidence()
    {
        RefreshZapretStrategiesDisplay();
        NotifyZapretSummaryChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretTab0))]
    [NotifyPropertyChangedFor(nameof(IsZapretTab1))]
    [NotifyPropertyChangedFor(nameof(IsZapretTab2))]
    [NotifyPropertyChangedFor(nameof(IsZapretTab3))]
    private int _zapretActiveTabIndex;

    private CancellationTokenSource? _zapretProbeCts = null;

    [RelayCommand]
    private void CancelZapretProbe()
    {
        try
        {
            _zapretProbeCts?.Cancel();
            _logger.Information("[VM] Zapret probe cancellation requested by user");
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] CancelZapretProbe failed");
        }
    }

    public bool IsZapretTab0 => ZapretActiveTabIndex == 0;
    public bool IsZapretTab1 => ZapretActiveTabIndex == 1;
    public bool IsZapretTab2 => ZapretActiveTabIndex == 2;
    public bool IsZapretTab3 => ZapretActiveTabIndex == 3;

    [RelayCommand]
    private void SetZapretTab(string indexStr)
    {
        if (int.TryParse(indexStr, out var idx) && idx >= 0 && idx <= 3)
            ZapretActiveTabIndex = idx;
    }

    [RelayCommand]
    private void ExpandZapretTuneSection()
    {
        ZapretActiveTabIndex = 3;
    }

    [RelayCommand]
    private void ClearZapretCache()
    {
        try
        {
            VPNRouter.Core.Services.ZapretProbeCache.Clear(_logger);
            RefreshZapretProbeEvidence();
            if (!_zapretStopPending) ZapretStatus = Strings.ZapretCacheCleared;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] ClearZapretCache failed");
        }
    }

    [RelayCommand]
    private async Task ForceFreshProbeAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed) return;
        _forceFreshProbe = true;
        try
        {
            await ProbeAndStartZapretAsync();
        }
        finally
        {
            _forceFreshProbe = false;
            NotifyZapretSummaryChanged();
        }
#else
        await Task.CompletedTask;
#endif
    }
#if PLATFORM_WINDOWS

    private bool ReportOtherZapretInstance()
    {
        if (IsZapretRunning() || !ZapretAutoStrategy.AnyWinwsRunning()) return false;
        ZapretEnabled = false;
        ZapretStatus = Core.Localization.Strings.ZapretOtherHelper;
        RefreshZapretConflictBanner();
        return true;
    }

    internal static Func<ZapretManager, IProgress<ZapretAutoStrategy.StrategyProgress>?, Serilog.ILogger?,
        CancellationToken, Task<ZapretAutoStrategy.StrategySweepResult>> InstalledProbe { get; set; } =
            ZapretAutoStrategy.RunInstalledProbeAsync;

    private async Task ProbeAndStartZapretAsync(bool packagePinned = false)
    {
        if (!IsZapretMagicButtonEnabled || _disposed) return;
        if (!Zapret2Vm.IsRunning() && ReportOtherZapretInstance()) return;
        if (_zapret == null)
        {
            _zapret = new ZapretManager(_logger);
            _zapret.ImmediateExitDetected += OnZapretImmediateExit;
        }

        using var cancellation = new CancellationTokenSource();
        _zapretProbeCts = cancellation;
        var ct = cancellation.Token;
        IsZapretProbing = true;
        _suppressZapretAvToast = true;
        StartZapretProbeElapsedTimer();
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
            if (!ZapretUpdater.IsInstalled())
            {
                ReportSweepWithoutWinner("missing_package");
                return;
            }
            if (_zapret.HasDriverConflict())
            {
                ZapretStatus = Core.Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict);
                RefreshZapretConflictBanner();
                return;
            }
            if (Zapret2Vm.IsRunning() && !ZapretRuntimeDirectory.WithPackage(ZapretUpdater.HasUsableInstalledPackage))
            {
                ReportSweepWithoutWinner("missing_package");
                return;
            }
            if (!Zapret2Vm.TrySuspendOwnedForSwitch(out restore) || ReportOtherZapretInstance()) return;

            if (_forceFreshProbe && (ZapretEnabled || IsZapretRunning()))
            {
                if (!StopZapret()) return;
                ZapretEnabled = false;
            }
            IsZapretFallback = false;
            ZapretWinningStrategy = string.Empty;
            ZapretProbePassCount = ZapretProbeTotalCount = 0;
            var cached = _forceFreshProbe ? null : ZapretProbeCache.TryLoad(_logger);
            if (cached?.IsRecentAndReliable() == true)
            {
                if (await TryApplyCachedWinnerAsync(cached.Strategy, ct))
                {
                    ZapretProbeCache.RecordSuccess(cached.Strategy, ZapretProbePassCount, ZapretProbeTotalCount, _logger);
                    RefreshZapretProbeEvidence();
                    return;
                }
                ZapretProbeCache.RecordFailure(cached.Strategy, _logger);
                RefreshZapretProbeEvidence();
                if (_zapretStopPending) return;
            }

            var progress = new Progress<ZapretAutoStrategy.StrategyProgress>(p =>
            {
                if (_zapretProbeCts != cancellation) return;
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
                SetZapretStopPending(true);
                return;
            }
            ct.ThrowIfCancellationRequested();
            if ((sweep.Diagnostic is null or "missing_package") && sweep.PerStrategyResults is { Count: > 0 } scores)
            {
                ZapretProbeCache.RecordSweepResults(sweep.Winner, scores, _logger);
                RefreshZapretProbeEvidence();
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
            _logger.Error(ex, "[VM] Zapret strategy probe failed");
            if (_zapretStopPending) return;
            if (!IsZapretRunning())
            {
                ZapretEnabled = false;
                IsZapretFallback = true;
            }
            ZapretStatus = $"Error: {ex.Message}";
        }
        finally
        {
            using (installLock)
                ZapretEditionSwitch.RestoreIfFailed(restore, ZapretEnabled, _zapret, StopZapret);

            _zapretProbeCts = null;
            IsZapretProbing = false;
            _suppressZapretAvToast = false;
            ZapretProbeIndex = ZapretProbeTotal = 0;
            ZapretProbeStrategy = string.Empty;
            StopZapretProbeElapsedTimer();
            if (_zapretStopPending || !ZapretEnabled)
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
            _logger.Warning(ex, "[VM] Could not start the selected installed strategy");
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
                    SetZapretStopPending(true);
                    return;
                }
                IsZapretFallback = true;
                ZapretEnabled = false;
                ZapretStatus = IsRussian
                    ? $"Стратегия {parsed.Name} не запустилась"
                    : $"Strategy {parsed.Name} failed to start";
                return;
            }

            MarkOwnedZapretActive();
            ZapretWinningStrategy = parsed.Name;
            ZapretStatus = IsRussian
                ? $"Работает [{parsed.Name}] (PID {pid})"
                : $"Running [{parsed.Name}] (PID {pid})";
            ZapretStrategyIndex = ZapretStrategies.IndexOf(parsed.Name);
            if (sweep.PerStrategyResults?.TryGetValue(parsed.Name, out var winnerScore) == true)
                (ZapretProbePassCount, ZapretProbeTotalCount) = (winnerScore.Passed, winnerScore.Total);
            else
                ZapretProbePassCount = ZapretProbeTotalCount = 0;
            SaveSettings();
        }
        catch
        {
            StopZapret();
            throw;
        }
    }

    private void ReportSweepWithoutWinner(string? diagnostic)
    {
        if (_zapretStopPending) return;
        if (diagnostic == "helper_active" && IsZapretRunning())
        {
            SetZapretStopPending(true);
            return;
        }
        if (!IsZapretRunning())
        {
            IsZapretFallback = true;
            ZapretEnabled = false;
        }
        if (diagnostic is "helper_active" or "driver_conflict")
            RefreshZapretConflictBanner();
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
                    MarkOwnedZapretActive();
                    ZapretProbePassCount = passed;
                    ZapretProbeTotalCount = results.Length;
                    ZapretStatus = IsRussian
                        ? $"Работает [{strategy}] (PID {pid}, warm)"
                        : $"Running [{strategy}] (PID {pid}, warm)";
                    ZapretStrategyIndex = ZapretStrategies.IndexOf(strategy);
                    SaveSettings();
                    keep = true;
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning(ex, "[VM] Could not apply cached Zapret strategy");
        }
        finally
        {
            if (started && !keep && !StopZapret())
                _logger.Warning("[VM] Could not confirm cached Zapret trial stopped");
        }
        return false;
    }
#endif

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZapretMagicButtonEnabled))]
    private bool _isZapretActionRunning;
    [ObservableProperty] private string _zapretActionTitle = string.Empty;
    public ObservableCollection<string> ZapretActionOutput { get; } = new();

    [RelayCommand]
    private async Task RunZapretDiagnosticsAsync()
    {
#if PLATFORM_WINDOWS
        await RunZapretActionAsync(Strings.RunDiagnostics,
            ct => ZapretActions.RunDiagnosticsAsync(ct));
#endif
    }

    [RelayCommand]
    private async Task ClearDiscordCacheAsync()
    {
#if PLATFORM_WINDOWS
        await RunZapretActionAsync(Strings.ClearDiscordCache,
            ct => ZapretActions.ClearDiscordCacheAsync(ct));
#endif
    }

    [RelayCommand]
    private async Task UpdateZapretHostsAsync()
    {
#if PLATFORM_WINDOWS
        await RunZapretActionAsync(Strings.UpdateHostsFile,
            ct => ZapretActions.UpdateHostsAsync(ct));
#endif
    }

    private async Task RunZapretActionAsync(string title,
        Func<CancellationToken, IAsyncEnumerable<string>> action)
    {
        if (_disposed || _restartReserved || IsZapretActionRunning) return;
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
            _logger.Error(ex, "[VM] Zapret action failed");
            await Dispatcher.UIThread.InvokeAsync(() => ZapretActionOutput.Add($"ERROR: {ex.Message}"));
        }
        finally { IsZapretActionRunning = false; }
    }

    [RelayCommand]
    private async Task ToggleFlowsealHostsAsync()
    {
#if PLATFORM_WINDOWS
        try
        {
            if (FlowsealHostsInstalled)
            {
                var (ok, msg) = VPNRouter.Core.Services.HostsManager.UninstallFlowseal(_logger);
                FlowsealHostsInstalled = VPNRouter.Core.Services.HostsManager.IsFlowsealInstalled();
                ZapretStatus = ok ? (IsRussian ? "Flowseal hosts удалены" : "Flowseal hosts removed") : msg;
            }
            else
            {
                var (ok, msg) = await VPNRouter.Core.Services.HostsManager.InstallFlowsealAsync(_logger);
                FlowsealHostsInstalled = VPNRouter.Core.Services.HostsManager.IsFlowsealInstalled();
                ZapretStatus = ok ? msg : msg;
            }
        }
        catch (Exception ex) { ZapretStatus = $"Error: {ex.Message}"; }
#endif
    }

    [RelayCommand]
    private async Task UpdateIpSetListAsync()
    {
#if PLATFORM_WINDOWS
        await RunZapretActionAsync(IsRussian ? "Обновить IPSet" : "Update IPSet list",
            ct => ZapretActions.UpdateIpSetListAsync(ct));
        RefreshIpSetModeFromDisk();
#endif
    }

#if PLATFORM_WINDOWS
    internal void RefreshIpSetModeFromDisk(Func<ZapretActions.IpSetMode?>? readMode = null)
    {
        var refreshed = readMode is not null
            ? readMode()
            : (ZapretActions.TryGetIpSetMode(out var diskMode) ? diskMode : (ZapretActions.IpSetMode?)null);
        if (refreshed is null) return;
        _isRefreshingZapretFilters = true;
        try { IpSetModeIndex = (int)refreshed.Value; }
        finally { _isRefreshingZapretFilters = false; }
    }
#endif

    public string L_ZapretApplyServiceStrategy => Strings.ZapretApplyServiceStrategy;

    [RelayCommand]
    private async Task ApplyZapretServiceStrategyAsync()
    {
#if PLATFORM_WINDOWS
        if (!IsZapretMagicButtonEnabled || _disposed) return;
        if (IsZapretRunning() || Zapret2Vm.IsRunning())
        {
            ZapretStatus = Core.Localization.Strings.ZapretOtherHelper;
            return;
        }
        string? selection = ZapretStrategyIndex >= 0 && ZapretStrategyIndex < ZapretStrategies.Count
            ? ZapretStrategies[ZapretStrategyIndex] : null;
        await RunZapretActionAsync(Strings.ZapretApplyServiceStrategy,
            ct => ZapretActions.ApplyServiceStrategyAsync(selection, ct));
#endif
    }

    [RelayCommand]
    private async Task RunZapretTestsAsync()
    {
#if PLATFORM_WINDOWS
        await RunZapretActionAsync(Strings.RunTestsLabel, ZapretActions.RunTestsAsync);
#endif
    }

    [RelayCommand]
    private async Task RemoveZapretServiceAsync()
    {
#if PLATFORM_WINDOWS
        await RunZapretActionAsync(IsRussian ? "Удалить службу zapret" : "Remove zapret service",
            ct => ZapretActions.RemoveZapretServiceAsync(ct));
#endif
    }

#if PLATFORM_WINDOWS
    partial void OnGameFilterModeIndexChanged(int value)
    {
        if (_isLoadingUI || _isRefreshingZapretFilters || value < 0) return;
        ZapretActions.SetGameFilterMode((ZapretActions.GameFilterMode)value);
    }

    partial void OnIpSetModeIndexChanged(int value)
    {
        if (_isLoadingUI || _isRefreshingZapretFilters) return;
        ZapretActions.SetIpSetMode((ZapretActions.IpSetMode)value);
    }

    partial void OnZapretAutoUpdateCheckChanged(bool value)
    {
        if (_isLoadingUI || _isRefreshingZapretFilters) return;
        ZapretActions.SetAutoUpdateCheck(value);
    }
#endif

    [RelayCommand]
    private void ToggleDiscordHosts()
    {
#if PLATFORM_WINDOWS
        try
        {
            if (DiscordHostsInstalled)
            {
                var (ok, msg) = VPNRouter.Core.Services.HostsManager.Uninstall(_logger);
                DiscordHostsInstalled = !ok || VPNRouter.Core.Services.HostsManager.IsInstalled();
                ZapretStatus = ok ? (IsRussian ? "Discord hosts удалены" : "Discord hosts removed")
                                  : msg;
            }
            else
            {
                var (ok, msg) = VPNRouter.Core.Services.HostsManager.Install(_logger);
                DiscordHostsInstalled = VPNRouter.Core.Services.HostsManager.IsInstalled();
                ZapretStatus = ok ? (IsRussian ? "Discord hosts добавлены (200 серверов)" : "Discord hosts added (200 servers)")
                                  : msg;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[VM] Discord hosts toggle failed");
            ZapretStatus = $"Hosts error: {ex.Message}";
        }
#endif
    }

    [RelayCommand]
    private void OpenZapretFolder()
    {
        OpenFolderInExplorer(ZapretUpdater.ZapretDir);
    }

    [RelayCommand]
    private void OpenZapretGitHub()
    {
        OpenUrl("https://github.com/Flowseal/zapret-discord-youtube");
    }

    private List<VPNRouter.Core.Services.ZapretStrategy> _parsedStrategies = new();

    public string LblZapretHeroTitle
    {
        get
        {
            if (IsZapretProbing) return Strings.ZapretOneTapTitleProbing;
            if (_zapretStopPending) return Core.Localization.Strings.ZapretStopPendingTitle;
            if (ZapretEnabled && !string.IsNullOrEmpty(ZapretWinningStrategy))
                return Strings.ZapretOneTapTitleRunning(ZapretWinningStrategy);
            if (IsZapretFallback) return Strings.ZapretOneTapTitleFallback;
            return Strings.ZapretOneTapTitleStopped;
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
            if (_zapretStopPending) return Core.Localization.Strings.ZapretStopPending;
            if (ZapretEnabled)
                return ZapretProbeTotalCount > 0
                    ? Core.Localization.Strings.ZapretRunningProbeScore(ZapretProbePassCount, ZapretProbeTotalCount)
                    : Strings.ZapretOneTapLedeRunning;
            if (IsZapretFallback) return Strings.ZapretOneTapLedeFallback;
            return Strings.ZapretOneTapLedeStopped;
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
            var entry = VPNRouter.Core.Services.ZapretProbeCache.TryLoad(_logger);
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
            var e = VPNRouter.Core.Services.ZapretProbeCache.TryLoad(_logger);
            return e != null && e.LastAttempt != ZapretProbeAttempt.None;
        }
    }

    public bool IsZapretCacheStale
    {
        get
        {
            var e = VPNRouter.Core.Services.ZapretProbeCache.TryLoad(_logger);
            return e?.LastAttempt == ZapretProbeAttempt.Verified && e.IsStale();
        }
    }

    public string LblZapretSummaryHeader
    {
        get
        {
            var e = VPNRouter.Core.Services.ZapretProbeCache.TryLoad(_logger);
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
            var e = VPNRouter.Core.Services.ZapretProbeCache.TryLoad(_logger);
            return e?.LastAttempt switch
            {
                ZapretProbeAttempt.Verified => Strings.ZapretSummarySubtextWithScore(
                    e.TargetsPassed, e.TargetsTotal, FormatRelativeTime(e.LastSuccessAt)),
                ZapretProbeAttempt.WarmCheckFailed => Core.Localization.Strings.ZapretSummaryAttemptAt(
                    Core.Localization.Strings.ZapretSummaryRecheckFailed, FormatRelativeTime(e.LastAttemptAt)),
                ZapretProbeAttempt.SweepWithoutWinner => Core.Localization.Strings.ZapretSummaryAttemptAt(
                    Core.Localization.Strings.ZapretSummaryNoWinner, FormatRelativeTime(e.LastAttemptAt)),
                _ => string.Empty,
            };
        }
    }
}
