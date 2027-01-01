#nullable enable
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.Core.Services.Diagnostics;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private const int ResetConfigArmedTimeoutMs = 5000;

    public string AppVersionShortText => $"v{AppVersion.Version}";

    [RelayCommand]
    private void OpenLeakTest()
    {
        OpenUrl("https://ipleak.net/");
    }

    [RelayCommand]
    private void OpenSetupWizard()
    {
        try
        {
            var dialog = new VPNRouter.App.Views.SetupWizardWindow(CreateSetupWizard());

            var app = Application.Current?.ApplicationLifetime
                as IClassicDesktopStyleApplicationLifetime;
            if (app?.MainWindow is { } owner)
                dialog.ShowDialog(owner);
            else
                dialog.Show();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[ViewModel] Failed to open setup wizard");
        }
    }

    partial void OnTunMtuChanged(int value)
    {
        DiscardMtuDraft();
        if (_isLoadingUI || value < TunSettings.MinimumMtu) return;
        try { SaveSettings(); }
        catch (Exception ex) { _logger.Warning(ex, "[VM] Auto-save on TunMtu change failed"); }
        MarkRoutingSettingsChanged();
    }

    internal SetupWizardViewModel CreateSetupWizard(Func<IReadOnlyList<HealthCheck.Result>>? checks = null)
    {
        var opening = Snapshot();
        var expected = opening;
        var routing = !opening.Split ? WizardRouting.Full
            : IsRoutingAppsModeExclude ? WizardRouting.Exclude : WizardRouting.Include;
        return new SetupWizardViewModel(opening.Mtu, routing, SaveChoice,
            checks ?? (() => HealthCheck.RunAll(firstLaunchAsInfo: true)), ExportDiagnosticsAsync)
        {
            ExportStatus = ExportStatus,
        };

        (int Mtu, bool Split, string ListMode, string Profile) Snapshot() =>
            (TunMtu, IsSplitTunnel, RoutingAppsMode, _settings.ActiveProfile);

        bool CanPublish() => !_disposed && !_isLoadingUI && !IsApplying && !IsConnecting &&
            !SafeMode.Enabled && Snapshot() == expected;

        void SaveChoice(int mtu, WizardRouting choice)
        {
            if (!CanPublish()) throw new SetupWizardSelectionChangedException();
            var split = choice != WizardRouting.Full;
            // Full tunnel keeps the previous direction, including when undoing a switch from full.
            var listMode = choice switch
            {
                WizardRouting.Include => "include",
                WizardRouting.Exclude => "exclude",
                WizardRouting.Full => opening.ListMode,
                _ => throw new ArgumentOutOfRangeException(nameof(choice))
            };
            var listChanged = listMode != expected.ListMode;
            var modeChanged = split != expected.Split || listChanged;
            var before = SettingsLoader.GetSubmittedRevision(_settings);
            var candidate = SettingsLoader.Copy(_settings);
            candidate.Tun.Mtu = mtu;
            candidate.App.RoutingMode = split ? "split" : "full";
            candidate.App.RoutingAppsMode = listMode;
            if (split == opening.Split) candidate.ActiveProfile = opening.Profile;
            else if (split) EnsureSimpleSplitProfile(candidate);

            // Publish the full choice before any UI setter can trigger a reconnect or an autosave.
            BackupConfigFile();
            if (!_settingsStore.TrySave(candidate, AppPaths.ConfigYamlPath, write =>
                {
                    if (!CanPublish() || SettingsLoader.GetSubmittedRevision(_settings) != before) return false;
                    write();
                    return true;
                }))
                throw new SetupWizardSelectionChangedException();

            _isLoadingUI = true;
            try
            {
                _settings.Tun.Mtu = TunMtu = mtu;
                _settings.App.RoutingMode = candidate.App.RoutingMode;
                _settings.ActiveProfile = candidate.ActiveProfile;
                IsSplitTunnel = split;
                if (listChanged)
                {
                    _settings.App.RoutingAppsMode = RoutingAppsMode = listMode;
                    AppsListEditorMode = listMode;
                    RefreshAppCheckboxes();
                }
            }
            finally { _isLoadingUI = false; }
            expected = Snapshot();
            RefreshBackgroundProbeConfigSnapshot();
            MarkRoutingSettingsChanged();
            if (modeChanged && IsSimpleMode && IsConnected && !IsServiceManagedVpn && !_suppressRoutingAutoApply)
                _ = ApplyPendingChangesInternalAsync(forceRestart: true);
        }
    }

    [RelayCommand]
    private void RunHealthCheck()
    {
        try
        {
            var results = VPNRouter.Core.Services.HealthCheck.RunAll();
            var report  = VPNRouter.Core.Services.HealthCheck.FormatReport(results);

            var reportPath = Path.Combine(AppPaths.DataDir, "last-health-check.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            File.WriteAllText(reportPath, report);

            ProcessStartInfo psi;
            if (OperatingSystem.IsWindows())
            {
                psi = new ProcessStartInfo
                {
                    FileName = "notepad.exe",
                    UseShellExecute = false
                };
            }
            else
            {
                var opener = OperatingSystem.IsMacOS()
                    ? "/usr/bin/open"
                    : "xdg-open";
                psi = new ProcessStartInfo
                {
                    FileName = opener,
                    UseShellExecute = false
                };
            }
            psi.ArgumentList.Add(reportPath);
            System.Diagnostics.Process.Start(psi);
            ShowRulesToast(VPNRouter.App.Localization.Strings.HealthCheckSavedToast);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[ViewModel] Health check failed");
        }
    }

    [RelayCommand]
    private async Task AutoTuneMtu()
    {
        if (!OperatingSystem.IsWindows())
        {
            MtuAutoTuneStatus = Strings.MtuAutoTuneWindowsOnly;
            return;
        }

        if (!CommitMtuDraft()) return;
        var before = TunMtu;
        IsMtuAutoTuneRunning = true;
        MtuAutoTuneStatus = Strings.MtuAutoTuneRunning;
        try
        {
            var probe = await Task.Run(VPNRouter.Core.Services.HealthCheck.ProbePathMtuPayload);
            if (probe.SkippedTunnelUp)
            {
                MtuAutoTuneStatus = Strings.MtuAutoTuneDisconnectFirst;
                return;
            }
            if (probe.PlainPingBlocked)
            {
                MtuAutoTuneStatus = Strings.MtuAutoTuneBlocked;
                return;
            }

            if (probe.BestPayload is not { } payload)
            {
                MtuAutoTuneStatus = Strings.MtuAutoTuneNoResult;
                return;
            }

            if (payload < 1332)
            {
                MtuAutoTuneStatus = Strings.MtuAutoTuneTooLow(payload);
                return;
            }

            if (_disposed || before != TunMtu || _mtuDraft != null || IsConnected || IsConnecting)
            {
                MtuAutoTuneStatus = string.Empty;
                return;
            }
            MtuDraft = Math.Clamp(payload, TunSettings.MinimumMtu, TunSettings.DefaultMtu)
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (CommitMtuDraft()) MtuAutoTuneStatus = Strings.MtuAutoTuneApplied(TunMtu);
            else MtuAutoTuneStatus = string.Empty;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[ViewModel] MTU auto-tune failed");
            MtuAutoTuneStatus = Strings.MtuAutoTuneNoResult;
        }
        finally
        {
            IsMtuAutoTuneRunning = false;
        }
    }

    [RelayCommand]
    private void OpenAbout()
    {
        try
        {
            var dlg = new VPNRouter.App.Views.AboutWindow
            {
                DataContext = this
            };

            var app = Avalonia.Application.Current?.ApplicationLifetime
                as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
            var owner = app?.MainWindow;
            if (owner != null)
                dlg.ShowDialog(owner);
            else
                dlg.Show();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[ViewModel] Failed to open About dialog");
        }
    }

    [ObservableProperty] private bool _resetConfigArmed;
    public string ResetConfigMenuHeader =>
        ResetConfigArmed
            ? VPNRouter.App.Localization.Strings.SmpMenuResetConfirm
            : VPNRouter.App.Localization.Strings.SmpMenuResetConfig;

    partial void OnResetConfigArmedChanged(bool value)
        => OnPropertyChanged(nameof(ResetConfigMenuHeader));

    [RelayCommand]
    private void RestartInSafeMode() => RestartFromMenu(safeMode: true);

    internal Action<ProcessStartInfo> LaunchRestart { get; set; } = info =>
    {
        using var child = Process.Start(info) ?? throw new InvalidOperationException("Could not restart VPNRouter.");
    };

    internal Action<int> ExitAfterMenuRestart { get; set; } = Environment.Exit;

    private void RestartFromMenu(bool safeMode)
    {
        Action<bool>? finish = null;
        var launched = false;
        try
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Could not locate VPNRouter.");
            var linux = OperatingSystem.IsLinux();
            var info = new ProcessStartInfo(linux ? "/usr/bin/setsid" : exe) { UseShellExecute = false, CreateNoWindow = true };
            if (linux)
            {
                info.ArgumentList.Add("--fork");
                info.ArgumentList.Add(exe);
            }
            if (safeMode) info.ArgumentList.Add("--safe");

            if (!safeMode)
            {
                var reportsCleared = SaveReportsConsent(false, resetting: true);
                var probesCleared = SaveBackgroundProbesConsent(false, resetting: true);
                if (!reportsCleared || !probesCleared) return;
            }

            finish = ReserveRestart();
            if (!safeMode)
            {
                var backup = _settingsStore.ResetToDefaults();
                _logger.Warning("[ViewModel] Config reset to defaults; backup at {Backup}", backup ?? "(none)");
            }
            LaunchRestart(info);
            launched = true;
            try { VPNRouter.Core.Services.LockFile.Release(); } catch { }
            ExitAfterMenuRestart(0);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] Restart did not finish");
            StatusText = ex.Message;
        }
        finally
        {
            try { finish?.Invoke(launched); }
            catch (Exception ex)
            {
                _logger.Error(ex, "[VM] Could not restore the Zapret strategy");
                StatusText = ZapretStatus = ex.Message;
            }
        }
    }

    private System.Threading.CancellationTokenSource? _resetDisarmCts;

    [RelayCommand]
    private void ResetConfig()
    {
        if (!ResetConfigArmed)
        {
            ResetConfigArmed = true;
            _resetDisarmCts = new System.Threading.CancellationTokenSource();
            var token = _resetDisarmCts.Token;
            _ = Task.Delay(ResetConfigArmedTimeoutMs, token).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (!token.IsCancellationRequested) DisarmConfigReset();
                });
            }, System.Threading.Tasks.TaskScheduler.Default);
            return;
        }
        DisarmConfigReset();
        RestartFromMenu(safeMode: false);
    }

    internal void DisarmConfigReset()
    {
        ResetConfigArmed = false;
        _resetDisarmCts?.Cancel();
        _resetDisarmCts?.Dispose();
        _resetDisarmCts = null;
    }

    [RelayCommand]
    private void OpenLogs()
    {
        try
        {
            var logsDir = AppPaths.LogsDir;
            Directory.CreateDirectory(logsDir);

            var psi = VPNRouter.App.Services.FileManagerHelper.BuildOpenDirectoryStartInfo(logsDir);
            System.Diagnostics.Process.Start(psi);
        }
        catch { }
    }

    [ObservableProperty]
    private bool _isExportingDiagnostics;
    public DiagnosticsExportState ExportStatus { get; } = new();
    internal Func<DateTime, bool, DiagnosticsExporter.Result> CollectDiagnostics { get; set; } =
        (time, connected) => DiagnosticsExporter.Export(time, connected);

    [RelayCommand]
    private async Task ExportDiagnosticsAsync()
    {
        if (IsExportingDiagnostics) return;
        IsExportingDiagnostics = true;
        ExportStatus.Dismiss();
        try
        {
            var connected = IsConnected;
            var now = DateTime.Now;
            var result = await Task.Run(() => CollectDiagnostics(now, connected));
            _logger.Information("[VM] Diagnostics exported ({Entries} entries, {Warnings} warnings)",
                result.Entries.Count, result.Warnings.Count);
            if (!_disposed) ExportStatus.Complete(result.ZipPath, result.Warnings.Count);
        }
        catch (Exception ex)
        {
            _logger.Error("[VM] Diagnostics export failed ({ExceptionType})", ex.GetType().Name);
            if (!_disposed) ExportStatus.ReportFailure();
        }
        finally
        {
            IsExportingDiagnostics = false;
        }
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        SetThemePreference(IsDarkTheme ? "light" : "dark");
    }

    [RelayCommand]
    private void ToggleLanguage()
    {
        _logger.Information("[VM] ToggleLanguage → {Lang}", IsRussian ? "en" : "ru");
        var selectionUnavailable = SmpErrorText == Core.Localization.Strings.SmpSelectionUnavailable;
        IsRussian = !IsRussian;
        Strings.Lang = IsRussian ? "ru" : "en";
        ExportStatus.RefreshLabels();
        if (HasConflictingVpnWarning) ConflictingVpnWarningText = DescribeConflict();
        if (selectionUnavailable) SmpErrorText = Core.Localization.Strings.SmpSelectionUnavailable;
        FreeConfigsVm?.RefreshLabels();
        if (_ruleDraftBase != null) RecomputeRulesEditorState();
        if (!string.IsNullOrWhiteSpace(NewRuleValue)) ValidateNewRuleValue(NewRuleValue);
        SaveSettings();
        RefreshLocalization();
        RefreshL10nProxies();
        OnPropertyChanged(nameof(UiModeToggleText));
        OnPropertyChanged(nameof(ResetConfigMenuHeader));
    }

    [RelayCommand]
    private void SetThemeLight() => SetThemePreference("light");

    [RelayCommand]
    private void SetThemeDark() => SetThemePreference("dark");

    [RelayCommand]
    private void SetThemeSystem() => SetThemePreference("system");

    private void SetThemePreference(string pref)
    {
        pref = NormalizeThemePref(pref);
        if (string.Equals(ThemePreference, pref, StringComparison.OrdinalIgnoreCase)) return;
        _logger.Information("[VM] SetTheme → {Pref}", pref);
        ThemePreference = pref;
        ApplyTheme();
        RefreshLocalization();
        SaveSettings();
    }

    [RelayCommand]
    private void SetLanguageRussian()
    {
        if (IsRussian) return;
        ToggleLanguage();
    }

    [RelayCommand]
    private void SetLanguageEnglish()
    {
        if (!IsRussian) return;
        ToggleLanguage();
    }

    [RelayCommand]
    private void ToggleUiMode()
    {
        IsSimpleMode = !IsSimpleMode;
        _settings.App.UiMode = IsSimpleMode ? "simple" : "advanced";
        SaveSettingsFromControls(preserveConfigMode: true);
    }

    [RelayCommand]
    private void OpenAutostartSettings()
    {
        IsSimpleMode = false;
        _settings.App.UiMode = "advanced";
        SelectedTabIndex = 2;
        SelectedSettingsIndex = 5;
        SaveSettings();
    }

    [RelayCommand]
    private void InstallServiceForAutostart()
    {
        if (ServiceVm.IsInstalled || ServiceVm.IsBusy) return;
        ServiceVm.AutostartChecked = true;
    }

    [RelayCommand]
    private void ApplySettings()
    {
        SaveSettings();
        StatusText = IsRussian ? "Настройки сохранены" : "Settings saved";
    }

    [RelayCommand]
    private void ShowWindow()
    {
        var window = GetMainWindow();
        if (window != null)
        {
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        }
    }

    [ObservableProperty] private bool _hasPendingAppChanges;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyAppChanges))]
    [NotifyPropertyChangedFor(nameof(CanToggleConnection))]
    [NotifyPropertyChangedFor(nameof(CanResolveVpnConflict))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsOn))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsWarn))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusIsOff))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusTitle))]
    [NotifyPropertyChangedFor(nameof(SimpleStatusDescription))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaText))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsConnecting))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsConnected))]
    [NotifyPropertyChangedFor(nameof(SimpleCtaIsDisconnected))]
    [NotifyPropertyChangedFor(nameof(CanCancelSimpleConnect))]
    [NotifyPropertyChangedFor(nameof(SmpWaitCtaText))]
    private bool _isApplying;
    private int _routingSettingsRevision;
    public bool CanApplyAppChanges => IsConnected && !IsConnecting && !IsApplying;

    private void MarkRoutingSettingsChanged()
    {
        Interlocked.Increment(ref _routingSettingsRevision);
        if (IsConnected) HasPendingAppChanges = true;
    }

    private void ClearPendingIfRevisionUnchanged(int appliedRevision)
    {
        if (Volatile.Read(ref _routingSettingsRevision) == appliedRevision)
            HasPendingAppChanges = false;
    }

    partial void OnAutostartVpnChanged(bool value)
    {
        SaveSwitch(value, a => a.AutostartVpn, (a, v) => a.AutostartVpn = v,
            () => AutostartVpn, v => AutostartVpn = v, affectsTunnel: false);
        OnPropertyChanged(nameof(SmpAutostartChecked));
    }

    partial void OnSuperStrictModeChanged(bool value)
    {
        if (!_isLoadingUI) _ = ChangeSuperStrictModeAsync(value);
    }

    private async Task ChangeSuperStrictModeAsync(bool enabled)
    {
        var previous = _settings.App.SuperStrictMode;
        var wasPending = HasPendingAppChanges;
        var revision = _routingSettingsRevision;
        var serviceManaged = IsServiceManagedVpn;
        SetStrictError(StrictError.None);
        try
        {
            if (!CanToggleConnection || SafeMode.Enabled)
                throw new InvalidOperationException("Cannot change network protection at this time.");

            if (IsConnected)
            {
                MarkRoutingSettingsChanged();
                revision = _routingSettingsRevision;
                if (!await ApplyPendingChangesInternalAsync(forceRestart: true, explicitServiceApply: true))
                    throw new InvalidOperationException("The tunnel did not confirm the protection change.");
            }
            else
            {
                SaveSettings();
                IsApplying = true;
                try
                {
                    var settings = _settings;
                    if (enabled)
                    {
                        var guard = await Task.Run(() => _engine.EnsureSuperStrictGuardArmed(settings));
                        if (!guard.Applied || !guard.Verified)
                        {
                            if (guard.Applied && !await Task.Run(_engine.ReleaseSuperStrictGuard))
                            {
                                SetStrictError(StrictError.Unverified);
                                return;
                            }
                            throw new InvalidOperationException("Could not verify the firewall policy.");
                        }
                    }
                    else if (!await Task.Run(_engine.ReleaseSuperStrictGuard))
                    {
                        throw new InvalidOperationException("Could not release the firewall policy.");
                    }
                }
                finally { IsApplying = false; }
            }

            UpdateSuperStrictStatus(serviceManaged
                ? (enabled ? SuperStrictStatus.Protected : SuperStrictStatus.Off)
                : _engine.SuperStrictState);
        }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Super-strict change failed ({ErrorType})", ex.GetType().Name);
            if (_disposed || SuperStrictMode != enabled) return;
            RestoreControl(() => SuperStrictMode = previous);
            if (_settings.App.SuperStrictMode != previous)
            {
                _settings.App.SuperStrictMode = previous;
                try { _settingsStore.Save(_settings, AppPaths.ConfigYamlPath); }
                catch (Exception error)
                {
                    _logger.Error("[VM] Super-strict rollback failed ({ErrorType})", error.GetType().Name);
                    StatusText = Strings.ApplyFailed;
                }
                RefreshBackgroundProbeConfigSnapshot();
            }
            if (revision == _routingSettingsRevision) HasPendingAppChanges = wasPending;
            SetStrictError(StrictError.ApplyFailed);
            UpdateSuperStrictStatus(previous ? SuperStrictStatus.Unverified : _engine.SuperStrictState);
        }
    }

    private void OnEngineSuperStrictStateChanged(SuperStrictStatus state)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() => UpdateSuperStrictStatus(state));
    }

    private void RestoreDisconnectedGuard()
    {
        if (!SuperStrictMode || IsConnected || IsServiceManagedVpn || _engine.HasActiveTunnel) return;
        try
        {
            // Reserve the TUN during startup so a second process cannot lose its dial permissions.
            if (OperatingSystem.IsMacOS() && System.Net.NetworkInformation.NetworkInterface
                .GetAllNetworkInterfaces().Any(n => n.Name == "utun99")) return;
            using var reservation = new TunOwnershipLock(_logger);
            if (!OperatingSystem.IsMacOS() && !reservation.TryReserveForCleanup()) return;
            var result = _engine.EnsureSuperStrictGuardArmed(_settings);
            UpdateSuperStrictStatus(result.Applied && result.Verified
                ? _engine.SuperStrictState : SuperStrictStatus.Unverified);
        }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Cannot restore Super-strict protection ({ErrorType})", ex.GetType().Name);
            UpdateSuperStrictStatus(SuperStrictStatus.Unverified);
        }
    }

    private SuperStrictStatus _displayedStrictState;
    private enum StrictError { None, Unverified, ApplyFailed }
    private StrictError _strictError;

    public string SuperStrictErrorText => _strictError switch
    {
        StrictError.Unverified => Strings.SuperStrictStatusUnverified,
        StrictError.ApplyFailed => Strings.ApplyFailed,
        _ => string.Empty,
    };

    private void SetStrictError(StrictError error) =>
        SetProperty(ref _strictError, error, nameof(SuperStrictErrorText));

    public string SuperStrictStatusText => _displayedStrictState switch
    {
        SuperStrictStatus.Protected => Strings.SuperStrictStatusProtected,
        SuperStrictStatus.NetworkBlocked => Strings.SuperStrictStatusBlocked,
        SuperStrictStatus.Unverified => Strings.SuperStrictStatusUnverified,
        _ => string.Empty,
    };

    private void UpdateSuperStrictStatus(SuperStrictStatus state)
    {
        if (SuperStrictMode && state == SuperStrictStatus.Off) state = SuperStrictStatus.Unverified;
        SetProperty(ref _displayedStrictState, state, nameof(SuperStrictStatusText));
        RaiseSimpleAlertProps();
    }

    private void LoadSettingsIntoUI()
    {
        _isLoadingUI = true;
        try
        {
            LoadAppearanceIntoUI();
            LoadRoutingIntoUI();
            LoadNetworkOptionsIntoUI();
            LoadZapretIntoUI();
            LoadWindowsToolsIntoUI();

            ReceivePrereleases = _settings.Update.IsExperimental;

            LoadServersIntoUI();
            LoadSubscriptionsIntoUI();
            LoadCustomConfigsIntoUI();

            LoadApps();

            RefreshBackgroundProbeConfigSnapshot();
            RefreshLocalization();
        }
        finally
        {
            _isLoadingUI = false;
        }
    }

    private void LoadAppearanceIntoUI()
    {
        var storedLang = _settings.App.Language ?? string.Empty;
        if (string.IsNullOrWhiteSpace(storedLang))
        {
            var osLang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            storedLang = string.Equals(osLang, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";
            _settings.App.Language = storedLang;
            try { _settingsStore.Save(_settings); } catch { }
        }
        IsRussian = storedLang.Equals("ru", StringComparison.OrdinalIgnoreCase);
        Strings.Lang = IsRussian ? "ru" : "en";

        ThemePreference = NormalizeThemePref(_settings.App.Theme);
        ApplyTheme();
    }

    private void LoadRoutingIntoUI()
    {
        IsSimpleMode = true;

        var configMode = _settings.App.ConfigMode?.Trim() ?? "generated";
        IsSubscribeMode = IsSubscribeConfig(configMode);
        SmpInput = IsSubscribeMode && SimpleServerPreference == null
            ? _settings.App.Subscriptions.FirstOrDefault(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url))?.Url ?? string.Empty
            : string.Empty;
        IsVlessMode = !configMode.Equals("custom", StringComparison.OrdinalIgnoreCase) && !IsSubscribeMode;
        SubscriptionUrl = _settings.App.SubscriptionUrl ?? "";
        SelectedTabIndex = IsSubscribeMode ? 1 : 0;

        IsSplitTunnel = !(_settings.App.RoutingMode ?? "split")
            .Equals("full", StringComparison.OrdinalIgnoreCase);

        RoutingAppsMode = (_settings.App.RoutingAppsMode ?? "include").Trim().ToLowerInvariant();

        BypassRussianTraffic = _settings.App.BypassRussianTraffic;
        CustomRulesAboveToggles = string.Equals(
            _settings.App.CustomRulesPriority,
            "custom_first",
            System.StringComparison.OrdinalIgnoreCase);

        _isSyncingCustomRules = true;
        try
        {
            CustomRulesText = VPNRouter.Core.Services.CustomRulesParser
                .SerializeToText(_settings.App.CustomRules);
        }
        finally { _isSyncingCustomRules = false; }
        RebuildCustomRulesList();
    }

    private void LoadNetworkOptionsIntoUI()
    {
        StrictMode = _settings.App.StrictMode;
        SuperStrictMode = _settings.App.SuperStrictMode;
        UpdateSuperStrictStatus(_engine.SuperStrictState);
        TunMtu = _settings.Tun.Mtu;

        ForceIpv4Only = _settings.App.ForceIpv4Only;
        FlushDnsOnStart = _settings.App.FlushDnsOnStart;
        StrictDns = _settings.App.StrictDns;
        BlockAds = _settings.App.BlockAds;
        AutoSelectBestServer = SimpleServerPreference == null && _settings.Vless.AutoSelectBestServer;
        ConnectionIntentIndex = IntentToIndex(_settings.App.ConnectionIntent);
        IsDnsLeakLockdownEnabled = _settings.App.DnsLeakLockdown;

        AutostartVpn = _settings.App.AutostartVpn;
        AutostartZapret = _settings.App.AutostartZapret;
        AutostartTgProxy = _settings.App.AutostartTgProxy;
#if PLATFORM_WINDOWS
        var registered = QueryLoginRegistration();
        AutostartUi = registered ?? _settings.App.AutostartUi;
        SetLoginIssue(registered == null ? () => Strings.LoginOSUnknown : null);
#endif
    }

    private void LoadZapretIntoUI()
    {
        LoadZapretStrategies();
        ZapretCustomArgs = _settings.App.ZapretCustomArgs;
        if (IsZapretRunning())
        {
            ZapretEnabled = true;
            ZapretStatus = IsRussian ? "Работает (из предыдущей сессии)" : "Running (from previous session)";
        }
        else
        {
            ZapretEnabled = false;
            ZapretStatus = Strings.Stopped;
        }
        Zapret2Vm.LoadFromSettings(_settings.App);
    }

    private void LoadWindowsToolsIntoUI()
    {
#if PLATFORM_WINDOWS
        RefreshHostsState();

        if (DiscordHostsInstalled && FlowsealHostsInstalled)
        {
            try { VPNRouter.Core.Services.HostsManager.ReconcileDiscordDuplicates(_logger); }
            catch (Exception ex) { _logger.Warning(ex, "[VM] Discord/Flowseal hosts reconcile failed (non-fatal)"); }
        }

        var filters = ZapretActions.ReadFilterSettings(ZapretEdition.V1);
        GameFilterModeIndex = (int?)filters.Game ?? -1;
        if (filters.Installed)
        {
            IpSetModeIndex = (int)filters.IpSet;
            ZapretAutoUpdateCheck = filters.AutoUpdate;
        }
        Zapret2Vm.LoadWindowsFilters();

        TgProxyPort = _settings.App.TgProxyPort > 0 ? _settings.App.TgProxyPort : 1443;
        TgProxySecret = _settings.App.TgProxySecret;
        var hasTgRuntime = TgProxyUpdater.HasRuntimeFiles();
        TgProxyVersionText = hasTgRuntime
            ? (TgProxyUpdater.GetLocalVersion() ?? "?")
            : (IsRussian ? "Не установлен" : "Not installed");
        if (_tgProxy?.IsRunning == true)
        {
            TgProxyEnabled = true;
            TgProxyStatus = $"{Strings.StatusRunning} (PID {_tgProxy.Pid})";
            if (!string.IsNullOrEmpty(TgProxySecret))
                TgProxyLink = TgProxyManager.BuildProxyLink("127.0.0.1", TgProxyPort, TgProxySecret);
        }
        else
        {
            TgProxyEnabled = false;
            TgProxyStatus = hasTgRuntime && !TgProxyUpdater.IsInstalled()
                ? VPNRouter.Core.Localization.Strings.TgProxyUpdateRequired : Strings.Stopped;
        }
#endif
    }

    private void LoadServersIntoUI()
    {
        Servers.Clear();
        ServerViewModel? activeServer = null;
        var effectiveEntries = new List<VlessServerEntry>();
        foreach (var entry in _settings.Vless.GetEffectiveServers())
        {
            if (!entry.IsRetiredDnsTunnel())
                effectiveEntries.Add(entry);
        }
        var healthRecords = ServerHealthStore.GetFreshRecords(effectiveEntries);
        for (int i = 0; i < effectiveEntries.Count; i++)
        {
            var entry = effectiveEntries[i];
            var vm = new ServerViewModel(entry, healthRecords[i]?.Verdict);
            Servers.Add(vm);
            if (activeServer == null && !string.IsNullOrEmpty(_settings.Vless.ActiveServer) &&
                entry.Name?.Equals(_settings.Vless.ActiveServer, StringComparison.OrdinalIgnoreCase) == true)
                activeServer = vm;
        }
        ServerViewModel.RefreshUdpSiblingFlags(Servers);
        ServerViewModel.RefreshProviderRiskFlags(Servers, healthRecords);
        SelectedServer = VlessServersResolver.HasRetiredManualSelection(_settings.Vless)
            ? null
            : Servers.FirstOrDefault(row => _settings.Vless.IsExactActiveServer(row.SourceEntry)) ??
                activeServer ?? Servers.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay);

        MarkOrphanServers();
    }

    private void LoadSubscriptionsIntoUI()
    {
        if (_settings.App.Subscriptions.Count == 0
            && !string.IsNullOrWhiteSpace(_settings.App.SubscriptionUrl))
        {
            _settings.App.Subscriptions.Add(new SubscriptionEntry
            {
                Name = "Default",
                Url = _settings.App.SubscriptionUrl,
                Enabled = true,
                Servers = _settings.App.SubscriptionServers ?? new(),
                LastServerCount = (_settings.App.SubscriptionServers ?? new()).Count
            });
            _logger.Information("[VM] Migrated legacy subscription_url → Subscriptions[0]");
        }

        SubscriptionServerPreference.PreserveManualAwg(_settings);
        Subscriptions.Clear();
        foreach (var entry in _settings.App.Subscriptions)
            Subscriptions.Add(CreateSubscriptionView(entry));

        RebuildSubscriptionPool();
        if (IsSubscribeMode && SelectedSubscriptionServer?.SubscriptionId is { } id)
            SmpInput = Subscriptions.First(s => s.Id == id).Url;
        else if (IsSubscribeMode && VlessServersResolver.FindRetiredSubscriptionSelection(
                     _settings.App, _settings.Vless.ActiveServer) is { } retired)
            SmpInput = retired.Feed?.Url ?? _settings.App.SubscriptionUrl ?? string.Empty;
    }

    private int PreferredServerTab() => CustomConfigs.Count > 0 && (Servers.Count == 0 || UsesCustomProfile) ? 1 : 0;

    private void LoadCustomConfigsIntoUI()
    {
        CustomConfigs.Clear();
        CustomConfigViewModel? activeConfig = null;
        foreach (var entry in _settings.App.CustomConfigs ?? new())
        {
            var isActive = entry.Name == _settings.App.ActiveCustomConfig;
            var vm = new CustomConfigViewModel(entry, isActive);
            CustomConfigs.Add(vm);
            if (isActive) activeConfig = vm;
        }
        if (activeConfig == null && CustomConfigs.Count > 0)
        {
            activeConfig = CustomConfigs[0];
            activeConfig.IsActive = true;
            _settings.App.ActiveCustomConfig = activeConfig.Name;
        }
        SelectedCustomConfig = activeConfig;

        var subTabIndex = PreferredServerTab();
        SelectedServerModeIndex = subTabIndex;
        _logger.Information(
            "[VM] Sub-tab init: ServerModeIndex={Idx} (manual={M}, custom={C}, configMode={CM})",
            subTabIndex, Servers.Count, CustomConfigs.Count, _settings.App.ConfigMode);
    }

    [RelayCommand]
    private Task ApplyPendingChangesAsync() => ApplyPendingChangesInternalAsync(forceRestart: false, explicitServiceApply: true);

    [RelayCommand]
    private void SwitchToSplitTunnel()
    {
        if (IsSplitTunnel) return;
        IsSplitTunnel = true;
        MarkRoutingSettingsChanged();
        SaveSettings();
    }

    /// <returns>True when the active tunnel manager confirmed the settings.</returns>
    private async Task<bool> ApplyPendingChangesInternalAsync(bool forceRestart, bool explicitServiceApply = false)
    {
        if (!CanApplyAppChanges) return false;
        CancelCategoryVerification();
        IsApplying = true;
        var appliedRevision = Volatile.Read(ref _routingSettingsRevision);
        try
        {
            if (IsServiceManagedVpn)
            {
                if (!explicitServiceApply)
                {
                    SaveSettings();
                    return false;
                }
#if PLATFORM_WINDOWS
                var service = await Task.Run(Services.WindowsServiceHelper.GetState);
                var serviceName = Services.WindowsServiceHelper.ServiceName;
                var previous = ServiceSettingsReceipt.Read(serviceName)?.FirstOrDefault();
#endif
                if (!await VerifyServiceCategoryBeforeApplyAsync(appliedRevision)) return false;
#if PLATFORM_WINDOWS
                var submittedToService = false;
                if (service.Running && service.Pid is int managerPid &&
                    SaveSettingsFromControls(serviceManagerPid: managerPid) is { } revision)
                {
                    submittedToService = true;
                    var elapsed = Stopwatch.StartNew();
                    while (elapsed.Elapsed < TimeSpan.FromSeconds(60))
                    {
                        await Task.Delay(250);
                        if (_disposed) return false;
                        var result = ServiceSettingsReceipt.Match(
                            ServiceSettingsReceipt.Read(serviceName), previous, managerPid, revision);
                        if (result == null) continue;
                        var current = await Task.Run(Services.WindowsServiceHelper.GetState);
                        if (!current.Running || current.Pid != managerPid) break;
                        if (SettingsLoader.GetRevision(File.ReadAllText(AppPaths.ConfigYamlPath)) != revision) break;
                        if (!result.Value)
                        {
                            StatusText = Strings.ApplyFailed;
                            return false;
                        }
                        if (Volatile.Read(ref _routingSettingsRevision) != appliedRevision) return false;
                        ClearPendingIfRevisionUnchanged(appliedRevision);
                        RestoreConnectedStatus();
                        return true;
                    }
                }
                if (!submittedToService)
                {
                    StatusText = Strings.ApplyFailed;
                    return false;
                }
#else
                SaveSettings();
#endif
                StatusText = IsRussian
                    ? "Настройки сохранены. Служба не подтвердила их применение."
                    : "Settings saved. The service has not confirmed the change.";
                return false;
            }

            SaveSettings();
            _settings = _settingsStore.Load(AppPaths.ConfigYamlPath);
            RefreshBackgroundProbeConfigSnapshot();
            var capturedSettings = CaptureConnectionSettings();
            if (RejectRetiredDesktopSelection(capturedSettings)) return false;
            var ok = await Task.Run(() => _engine.ApplyGuardedSettingsAsync(capturedSettings,
                () => CanSubmitDesktopSettings(capturedSettings), CancellationToken.None, forceRestart));
            if (ok)
            {
                ClearPendingIfRevisionUnchanged(appliedRevision);
                RestoreConnectedStatus();
            }
            else
            {
                StatusText = IsRussian ? "Не удалось применить" : "Apply failed";
            }
            return ok;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            _logger.Error("[VM] ApplyPendingChanges failed ({ErrorType})", ex.GetType().Name);
            StatusText = Strings.ApplyFailed;
            return false;
        }
        finally { IsApplying = false; }
    }

    private async Task<bool> VerifyServiceCategoryBeforeApplyAsync(int appliedRevision)
    {
        if (_disposed || !IsServiceManagedVpn || appliedRevision != _routingSettingsRevision) return false;
        if (SelectedSubscriptionServer == null && IsSubscribeConfig(_settings.App.ConfigMode) &&
            RejectRetiredDesktopSelection(_settings)) return false;
        if (SimpleServerPreference?.GetCategory() is not { } category) return true;

        var generation = _connectionGeneration;
        var choiceUnchanged = CaptureSimpleChoice(out _, includePresentation: false);
        var winner = await VerifyCategoryRowsAsync(GetCategoryRows(category));
        if (_disposed || !IsServiceManagedVpn || generation != _connectionGeneration ||
            appliedRevision != _routingSettingsRevision || !choiceUnchanged()) return false;
        if (winner == null || !SubscriptionServers.Contains(winner))
        {
            ShowCategoryVerificationFailure();
            return false;
        }

        ClearCategoryVerificationFailure();
        SetSubscriptionPickerRow(winner);
        return true;
    }

    private void SaveSettings() => SaveSettingsFromControls();

    // Review is tied to the visible list. Stage on a detached copy so a refused write
    // cannot remove the selection, close a draft or trigger a reconnect.
    private bool TryCommitSourceList(Action<AppSettings> change, Func<bool>? stillCurrent = null)
    {
        if (_disposed || _isLoadingUI) return false;
        if (SafeMode.Enabled)
        {
            StatusText = Strings.SourceListReadOnly;
            return false;
        }

        var original = _settings;
        var choiceUnchanged = CaptureSimpleChoice(out _);
        var state = (_routingSettingsRevision, _connectionGeneration, _subscriptionRefreshApplyGeneration, IsConnected);
        var rows = Servers.ToArray();
        try
        {
            var candidate = SnapshotDesktopSettings();
            var before = SettingsLoader.GetSubmittedRevision(original);
            change(candidate);
            BackupConfigFile();
            if (!_settingsStore.TrySave(candidate, AppPaths.ConfigYamlPath, write =>
                {
                    if (_disposed || _isLoadingUI || SafeMode.Enabled || _publishingPublicSelection ||
                        !ReferenceEquals(_settings, original) ||
                        state != (_routingSettingsRevision, _connectionGeneration, _subscriptionRefreshApplyGeneration, IsConnected) ||
                        !choiceUnchanged() || !rows.SequenceEqual(Servers) || stillCurrent?.Invoke() == false ||
                        before != SettingsLoader.GetSubmittedRevision(original)) return false;
                    write();
                    return true;
                }))
            {
                StatusText = SafeMode.Enabled ? Strings.SourceListReadOnly : Strings.SourceListChanged;
                return false;
            }
            _settings = candidate;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Source list write failed ({ErrorType})", ex.GetType().Name);
            StatusText = Strings.SourceListWriteFailed;
            return false;
        }
    }

    private bool TrySaveVerifiedSelection(Func<Action, bool> publish)
    {
        if (_isLoadingUI) return false;
        BackupConfigFile();
        ReadSettingsFromControls(refreshProbeSnapshot: false);
        var saved = _settingsStore.TrySave(_settings, AppPaths.ConfigYamlPath, publish);
        if (saved) RefreshBackgroundProbeConfigSnapshot();
        return saved;
    }

    private string? SaveSettingsFromControls(bool preserveConfigMode = false, int? serviceManagerPid = null)
    {
        if (_isLoadingUI) return null;

        BackupConfigFile();
        ReadSettingsFromControls(preserveConfigMode);
        if (serviceManagerPid is int managerPid && ReferenceEquals(_settingsStore, RealSettingsStore.Instance))
            return SettingsLoader.SaveServiceApply(_settings, AppPaths.ConfigYamlPath, managerPid);
        _settingsStore.Save(_settings, AppPaths.ConfigYamlPath);
        return null;
    }

    private void ReadSettingsFromControls(bool preserveConfigMode = false, bool refreshProbeSnapshot = true,
        bool staging = false)
    {
        if (!preserveConfigMode) ApplyConfigModeToSettings();
        if (!CanPickSimpleSubscriptionServer) _settings.App.SubscriptionPreference = null;
        ApplySubscriptionsToSettings();
        ApplyRoutingToSettings();
        ApplyOptionsToSettings();
        ApplyServersToSettings(staging);
        ApplyCustomConfigsToSettings();
        ApplyAppSelectionToSettings();
        if (refreshProbeSnapshot) RefreshBackgroundProbeConfigSnapshot();
    }

    private void BackupConfigFile()
    {
        try
        {
            var configPath = AppPaths.ConfigYamlPath;
            if (File.Exists(configPath))
                File.Copy(configPath, configPath + ".bak", overwrite: true);
        }
        catch (Exception ex) { _logger.Debug(ex, "[Settings] Backup failed"); }
    }

    private void ApplyConfigModeToSettings()
    {
        // Tabs only browse profiles. A confirmed pick or import owns the connection source.
        if (!string.IsNullOrWhiteSpace(_settings.App.ConfigMode) &&
            (!UsesCustomProfile || HasCustomProfile)) return;

        // The last custom profile was removed, or this is an uninitialized editor.
        _settings.App.ConfigMode = Subscriptions.Any(feed => feed.Enabled) ||
            !string.IsNullOrWhiteSpace(_settings.App.SubscriptionUrl) ? "subscribe" : "generated";
    }

    private void ApplySubscriptionsToSettings()
    {
        _settings.App.Subscriptions = Subscriptions.Select(sv => sv.ToEntry()).ToList();

        var activeSub = SelectedSubscriptionServer;
        var preserveRetired = activeSub == null &&
            VlessServersResolver.HasRetiredSubscriptionSelection(_settings.App, _settings.Vless.ActiveServer);
        if (activeSub == null && SimpleServerPreference == null && !preserveRetired)
            activeSub = SubscriptionServers.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay);
        // A missing scoped row is still the user's choice. Keep its registration identity
        // so a saved link cannot be interpreted as an explicit source switch on Connect.
        if (activeSub != null || (SimpleServerPreference == null && !preserveRetired))
        {
            _settings.App.ActiveSubscriptionSuggested = SimpleServerPreference == null && activeSub?.SourceEntry.Awg != null;
            _settings.App.ActiveSubscriptionServer = activeSub?.Name ?? "";
            _settings.App.ActiveSubscriptionId = activeSub?.SubscriptionId;
            _settings.App.ActiveSubscriptionRow = activeSub?.SubscriptionId != null ? SubscriptionEntry.RowKey(activeSub.SourceEntry) : null;
        }

        _settings.App.SubscriptionUrl = string.Empty;
        _settings.App.SubscriptionServers = new();
    }

    private void ApplyRoutingToSettings()
    {
        _settings.App.RoutingMode = IsSplitTunnel ? "split" : "full";

        var appsModeCanon = (RoutingAppsMode ?? "include").Trim().ToLowerInvariant();
        if (appsModeCanon != "include" && appsModeCanon != "exclude") appsModeCanon = "include";
        _settings.App.RoutingAppsMode = appsModeCanon;

        try
        {
            var parsed = VPNRouter.Core.Services.CustomRulesParser
                .ParseFromText(CustomRulesText);
            if (parsed.Errors.Count == 0)
                _settings.App.CustomRules = parsed.Rules;
            CustomRulesErrorText = parsed.Errors.Count == 0
                ? string.Empty
                : string.Join("\n", parsed.Errors.Select(e =>
                    $"line {e.LineNumber}: {e.Reason}"));
            var conflicts = VPNRouter.Core.Services.CustomRulesParser
                .DetectConflicts(parsed.Rules);
            CustomRulesConflictText = conflicts.Count == 0
                ? string.Empty
                : string.Join("\n", conflicts);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[VM] CustomRules parse failed");
        }
    }

    private void ApplyOptionsToSettings()
    {
        _settings.App.BypassRussianTraffic = BypassRussianTraffic;
        _settings.App.CustomRulesPriority = CustomRulesAboveToggles ? "custom_first" : "toggles_first";

        _settings.App.StrictMode = StrictMode;
        _settings.App.SuperStrictMode = SuperStrictMode;
        var minimumTunMtu = _settings.Tun.Ipv6Enabled
            ? TunSettings.MinimumIpv6Mtu
            : TunSettings.MinimumMtu;
        _settings.Tun.Mtu = Math.Clamp(TunMtu, minimumTunMtu, TunSettings.MaximumMtu);

        _settings.App.ForceIpv4Only = ForceIpv4Only;
        _settings.App.FlushDnsOnStart = FlushDnsOnStart;
        _settings.App.StrictDns = StrictDns;
        _settings.App.BlockAds = BlockAds;
        _settings.Vless.AutoSelectBestServer = AutoSelectBestServer;
        _settings.App.ConnectionIntent = IntentFromIndex(ConnectionIntentIndex);
        _settings.App.DnsLeakLockdown = IsDnsLeakLockdownEnabled;
        _settings.App.AutostartVpn = AutostartVpn;
        _settings.App.AutostartZapret = AutostartZapret;
        _settings.App.AutostartTgProxy = AutostartTgProxy;
        _settings.App.AutostartUi = AutostartUi;
        _settings.App.ZapretEnabled = ZapretEnabled;
        _settings.App.ZapretStrategy = ZapretStrategyIndex >= 0 && ZapretStrategyIndex < ZapretStrategies.Count
            ? ZapretStrategies[ZapretStrategyIndex] : "multisplit";
        _settings.App.ZapretCustomArgs = ZapretCustomArgs;
        Zapret2Vm.ApplyToSettings(_settings.App);
        _settings.App.TgProxyEnabled = TgProxyEnabled;
        _settings.App.TgProxyPort = TgProxyPort;
        _settings.App.TgProxySecret = TgProxySecret;

        _settings.Update.Channel = ReceivePrereleases ? "experimental" : "stable";

        _settings.App.Theme = NormalizeThemePref(ThemePreference);
        _settings.App.Language = IsRussian ? "ru" : "en";
        _settings.App.UiMode = IsSimpleMode ? "simple" : "advanced";
    }

    private void ApplyServersToSettings(bool staging = false)
    {
        var config = _settings.Vless;
        var scalarKeys = SubscriptionCacheProjection.GetScalarKeys(config);
        var scalarWasEditable = scalarKeys is { } keys && config.GetEffectiveServers().Any(keys.Matches);
        var preserveRetired = SelectedServer == null && VlessServersResolver.HasRetiredManualSelection(config);
        var preserveLegacySubscriptionName = IsSubscribeConfig(_settings.App.ConfigMode) &&
            SelectedSubscriptionServer == null && string.IsNullOrEmpty(_settings.App.ActiveSubscriptionServer) &&
            VlessServersResolver.HasRetiredSubscriptionSelection(_settings.App, config.ActiveServer);
        var activeVless = preserveRetired ? null : SelectedServer ?? Servers.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay);
        var activeIndex = activeVless == null ? -1 : Servers.IndexOf(activeVless);
        var keepExact = activeVless != null && (config.IsExactActiveServer(activeVless.SourceEntry) ||
            HasAmbiguousManualName(activeVless));
        var saved = Servers.Select(row => staging ? row.SnapshotEntry() : row.ToEntry()).ToList();
        if (scalarWasEditable && scalarKeys is { } editable && !saved.Any(editable.Matches))
            config.ClearLegacyScalarServer();
        config.Servers = [.. config.Servers.Where(row => row.IsRetiredDnsTunnel()), .. saved];
        if (preserveRetired || preserveLegacySubscriptionName) return;
        config.ActiveServer = activeVless?.Name ?? "";
        config.ActiveServerRow = keepExact && activeIndex >= 0 ? SubscriptionEntry.RowKey(saved[activeIndex]) : null;
    }

    private static void SetLegacyManualServer(VlessConfig config, VlessServerEntry entry)
    {
        config.Server = entry.Server;
        config.Port = entry.Port;
        config.Uuid = entry.Uuid;
        config.Flow = entry.Flow;
        config.Security = entry.Security;
        config.Reality = entry.Reality;
        config.Tls = entry.Tls ?? new();
        config.Transport = entry.Transport ?? new();
    }

    private void ApplyCustomConfigsToSettings()
    {
        _settings.App.CustomConfigs = CustomConfigs.Select(c => c.ToEntry()).ToList();
        var active = CustomConfigs.FirstOrDefault(c => c.IsActive);
        _settings.App.ActiveCustomConfig = active?.Name ?? "";
    }

    private bool HasDefaultAppGroups => AppGroups.Any(g => !g.IsCustomGroup && !g.IsCustomCategory);

    private string CheckedProfileNames() =>
        string.Join(",", AppGroups.Where(g => g.IsChecked && g.Name != "Custom Apps").Select(g => g.Name));

    private string EditorActiveProfile() => _appsLoaded && _profileCatalogComplete && HasDefaultAppGroups
        ? CheckedProfileNames()
        : _settings.ActiveProfile;

    private void ApplyAppSelectionToSettings()
    {
        if (_appsLoaded)
        {
            _settings.ActiveProfile = EditorActiveProfile();

            var customGroup = AppGroups.FirstOrDefault(g => g.Name == "Custom Apps");
            _settings.CustomApps = customGroup?.Apps
                .Where(a => a.IsCustom)
                .Select(a => a.ProcessName)
                .ToList() ?? new();

            _settings.CategoryScannerCopies = null;
            if (_addedDuringRecovery is { Count: > 0 })
            {
                // The disconnect guard also reads active groups and CustomApps
                // after migration. Keep a single choice from an inactive group
                // visible to the scanner without enabling its siblings.
                var active = (_settings.ActiveProfile ?? "").Split(',',
                    StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var known = _settings.CustomApps.ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var group in AppGroups.Where(g => !g.IsCustomGroup))
                {
                    if (group.IsChecked && active.Contains(group.Name, StringComparer.OrdinalIgnoreCase)) continue;
                    foreach (var app in group.Apps)
                    {
                        if (!_addedDuringRecovery.Contains(app.ProcessName) || !known.Add(app.ProcessName)) continue;
                        _settings.CustomApps.Add(app.ProcessName);
                        if (group.IsCustomCategory)
                            (_settings.CategoryScannerCopies ??= []).Add(app.ProcessName);
                    }
                }
            }

            if (HasDefaultAppGroups)
            {
                // A missing group can still own custom additions. Replace
                // only the groups visible in the editor until it recovers.
                var customGroupApps = _profileCatalogComplete
                    ? new Dictionary<string, List<string>>()
                    : new Dictionary<string, List<string>>(_settings.CustomGroupApps);
                foreach (var group in AppGroups)
                {
                    if (group.Name == "Custom Apps" || group.IsCustomCategory) continue;
                    var extras = group.Apps.Where(a => a.IsCustom).Select(a => a.ProcessName).ToList();
                    if (extras.Count > 0)
                        customGroupApps[group.Name] = extras;
                    else
                        customGroupApps.Remove(group.Name);
                }
                _settings.CustomGroupApps = customGroupApps;
            }

            _settings.CustomCategories = AppGroups
                .Where(g => g.IsCustomCategory)
                .Select(g => new CustomCategory
                {
                    Name = g.Name,
                    Enabled = g.IsChecked,
                    Apps = g.Apps.Select(a => a.ProcessName).ToList()
                })
                .ToList();

            var sweepIsIncludeMode = !string.Equals(
                _settings.App.RoutingAppsMode, "exclude",
                StringComparison.OrdinalIgnoreCase);
            if (sweepIsIncludeMode && _profileCatalogComplete && HasDefaultAppGroups)
            {
                var excluded = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var group in AppGroups)
                {
                    if (group.Name == "Custom Apps" || group.IsCustomCategory) continue;
                    if (!group.IsChecked) continue;
                    foreach (var app in group.Apps)
                    {
                        if (app.IsChecked) continue;
                        if (string.IsNullOrWhiteSpace(app.ProcessName)) continue;
                        if (seen.Add(app.ProcessName))
                            excluded.Add(app.ProcessName);
                    }
                }
                _settings.ExcludedApps = excluded;
            }
        }
    }

    partial void OnReceivePrereleasesChanged(bool value)
    {
        if (_isLoadingUI || _disposed) return;
        var saved = false;
        try
        {
            lock (SettingsLoader.FileWriteLock)
            {
                // A verified profile can already be on disk while its UI continuation is pending.
                var current = _committedFreeConfig ?? _settings;
                var previous = SettingsLoader.GetSubmittedRevision(current);
                var candidate = SettingsLoader.Copy(current);
                candidate.Update.Channel = value ? "experimental" : "stable";
                saved = !SafeMode.Enabled && _settingsStore.TrySave(candidate, AppPaths.ConfigYamlPath, write =>
                {
                    if (_disposed || _isLoadingUI || SafeMode.Enabled || value != ReceivePrereleases ||
                        !ReferenceEquals(current, _committedFreeConfig ?? _settings) ||
                        previous != SettingsLoader.GetSubmittedRevision(current)) return false;
                    write();
                    return true;
                });
                if (saved) current.Update.Channel = _settings.Update.Channel = candidate.Update.Channel;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Failed to save the update channel ({ErrorType})", ex.GetType().Name);
        }
        if (saved)
        {
            ShowOptionError(null);
            UpdateVm?.InvalidateChannel();
        }
        else if (!_disposed && value == ReceivePrereleases)
        {
            RestoreControl(() => ReceivePrereleases = _settings.Update.IsExperimental);
            ShowOptionError(SafeMode.Enabled ? () => Strings.NetworkSaveSkipped : () => Strings.NetworkSaveFailed);
        }
    }
}
