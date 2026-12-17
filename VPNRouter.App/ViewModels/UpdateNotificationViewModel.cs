#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using VPNRouter.App.Localization;
using CoreStrings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.ViewModels;

public partial class UpdateNotificationViewModel : ObservableObject
{
    private const int StableHistoryLimit = 3;
    private const int CandidateHistoryLimit = 8;

    private readonly UpdateSettings _settings;
    private readonly ILogger _logger;
    private readonly UpdateChecker _updateChecker;
    private readonly IUpdateSource _updateSource;
    private readonly Action<int> _exitApplication;
    private readonly ConnectionRollbackHistory? _rollbackHistory;
    internal Func<Action<bool>>? ReserveRestart { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateBannerDetails))]
    private bool _isVisible;
    [ObservableProperty] private string _message = string.Empty;
    public string UpdateBannerDetails => IsVisible ? CoreStrings.UpdateBannerDetails(AppVersion.Version) : string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRollbackAssistanceChoiceVisible))]
    private bool _isDownloading;
    [ObservableProperty] private int _downloadProgress;

    public enum UpdateCheckState { Default, Checking, UpToDate, Found, Failed }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckLinkText))]
    private UpdateCheckState _checkState = UpdateCheckState.Default;

    public string CheckLinkText => CheckState switch
    {
        UpdateCheckState.Checking => Strings.Checking,
        UpdateCheckState.UpToDate => CoreStrings.UpToDateWithVersion(AppVersion.Version),
        UpdateCheckState.Found    => _pendingUpdate is { } info ? CoreStrings.UpdateAvailableWithVersion(info.Version) : Strings.UpdateAvailableShort,
        UpdateCheckState.Failed   => Strings.CheckFailed,
        _                         => Strings.CheckForUpdates,
    };

    public void NotifyLangChanged()
    {
        OnPropertyChanged(nameof(CheckLinkText));
        OnPropertyChanged(nameof(UpdateBannerDetails));
        OnPropertyChanged(nameof(VersionHistoryButtonText));
        OnPropertyChanged(nameof(VersionHistoryMessage));
        OnPropertyChanged(nameof(RollbackConfirmationText));
        OnPropertyChanged(nameof(ConfirmRollbackText));
        OnPropertyChanged(nameof(CancelRollbackText));
        RefreshRollbackLocalization();
        foreach (var item in StableVersions)
            item.NotifyLangChanged();
    }

    [ObservableProperty] private bool _isChecking;

    public ObservableCollection<RollbackReleaseItemViewModel> StableVersions { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VersionHistoryButtonText))]
    private bool _isVersionHistoryVisible;

    [ObservableProperty] private bool _isLoadingVersionHistory;

    private enum VersionHistoryState { None, Loading, Ready, Empty, Failed }
    private VersionHistoryState _versionHistoryState;

    public string VersionHistoryMessage => _versionHistoryState switch
    {
        VersionHistoryState.Loading => Strings.LoadingVersions,
        VersionHistoryState.Ready => _settings.IsExperimental ? Strings.RollbackSafetyHintCandidates : Strings.RollbackSafetyHint,
        VersionHistoryState.Empty => Strings.NoOlderVersions,
        VersionHistoryState.Failed => Strings.VersionHistoryFailed,
        _ => string.Empty,
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RollbackConfirmationText))]
    [NotifyPropertyChangedFor(nameof(RollbackAssistanceConfirmationText))]
    private UpdateSourceInfo? _selectedRollback;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRollbackAssistanceChoiceVisible))]
    [NotifyPropertyChangedFor(nameof(IsAssistedRollbackConfirmationVisible))]
    [NotifyPropertyChangedFor(nameof(IsHistoryRollbackConfirmationVisible))]
    private bool _isRollbackConfirmationVisible;

    public string VersionHistoryButtonText => IsVersionHistoryVisible
        ? Strings.HideOlderVersions
        : Strings.OtherVersions;

    public string RollbackConfirmationText => SelectedRollback == null
        ? string.Empty
        : CoreStrings.RollbackConfirmationWithCurrent(SelectedRollback.Version, AppVersion.Version);
    public string ConfirmRollbackText => Strings.ConfirmRollback;
    public string CancelRollbackText => Strings.Cancel;

    private UpdateSourceInfo? _pendingUpdate;

    // Once an error is shown, a late async status post must not overwrite it.
    private volatile bool _errorLocked;

    public UpdateNotificationViewModel(UpdateSettings settings, ILogger logger)
        : this(settings, logger, updateSource: null, exitApplication: null, rollbackHistory: null)
    {
    }

    public UpdateNotificationViewModel(
        UpdateSettings settings,
        ILogger logger,
        IUpdateSource? updateSource,
        Action<int>? exitApplication = null,
        ConnectionRollbackHistory? rollbackHistory = null)
    {
        _settings = settings;
        _logger = logger;
        _rollbackHistory = rollbackHistory;
        _updateChecker = new UpdateChecker(settings, AppVersion.Version);
        _updateSource = updateSource ?? PlatformServices.CreateUpdateSource(
            settings,
            AppVersion.Version,
            PolicyHttpClient.Shared,
            desktopInstaller: _updateChecker);
        _exitApplication = exitApplication ?? Environment.Exit;

        _updateChecker.DownloadProgress += progress =>
            Dispatcher.UIThread.Post(() => { if (!_errorLocked) DownloadProgress = progress; });

        _updateChecker.StatusChanged += status =>
        {
            _logger.Information("[UpdateVm] {Status}", status);
            Dispatcher.UIThread.Post(() => { if (!_errorLocked) Message = status; });
        };
    }

    public async Task CheckOnStartupAsync()
    {
        try
        {
            CompleteRollbackHandoff();
            _updateChecker.CleanupStagingDir();
            if (_rollbackHistory?.ShouldSuppressAutomaticUpdates() == true)
            {
                _logger.Information("[UpdateVm] Automatic update check skipped after a deliberate rollback");
                return;
            }
            var info = await _updateSource.CheckAsync().ConfigureAwait(false);
            if (info != null)
            {
                _logger.Information(
                    "[UpdateVm] Update available on startup: {Version} (asset={AssetName}, size={AssetSize})",
                    info.Version,
                    info.AssetName,
                    info.AssetSize);
                _pendingUpdate = info;
                Dispatcher.UIThread.Post(ShowUpdateNotification);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[UpdateVm] Background update check failed");
        }
    }

    [RelayCommand]
    private async Task CheckManually()
    {
        if (IsDownloading || IsChecking)
            return;

        IsChecking = true;
        CheckState = UpdateCheckState.Checking;
        try
        {
            var info = await _updateSource.CheckAsync().ConfigureAwait(false);
            if (info != null)
            {
                _logger.Information(
                    "[UpdateVm] Manual check found update: {Version} (asset={AssetName}, size={AssetSize})",
                    info.Version,
                    info.AssetName,
                    info.AssetSize);
                _pendingUpdate = info;
                ShowUpdateNotification();
                CheckState = UpdateCheckState.Found;
            }
            else
            {
                CheckState = UpdateCheckState.UpToDate;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[UpdateVm] Manual check failed");
            CheckState = UpdateCheckState.Failed;
        }
        finally
        {
            IsChecking = false;
            OnPropertyChanged(nameof(CheckLinkText));
        }
    }

    private void ShowUpdateNotification()
    {
        if (_pendingUpdate == null) return;
        var sizeMb = _pendingUpdate.AssetSize / 1024.0 / 1024.0;
        Message = string.Format(Strings.UpdateAvailableMessage, _pendingUpdate.Version, sizeMb);
        IsVisible = true;
    }

    [RelayCommand]
    private async Task ToggleVersionHistoryAsync()
    {
        if (IsDownloading || IsLoadingVersionHistory || IsRollbackAssistanceBusy)
            return;

        if (IsVersionHistoryVisible)
        {
            IsVersionHistoryVisible = false;
            IsRollbackConfirmationVisible = false;
            SelectedRollback = null;
            return;
        }

        IsVersionHistoryVisible = true;
        IsLoadingVersionHistory = true;
        SetVersionHistoryState(VersionHistoryState.Loading);
        StableVersions.Clear();
        StableVersions.Add(new RollbackReleaseItemViewModel(
            AppVersion.Version, isInstalled: true, info: null, onSelect: null,
            isPrerelease: AppVersion.Version.Contains('-')));

        try
        {
            var includeCandidates = _settings.IsExperimental;
            var releases = await _updateSource.ListOlderAsync(
                includeCandidates ? CandidateHistoryLimit : StableHistoryLimit, includeCandidates);
            foreach (var release in releases)
            {
                StableVersions.Add(new RollbackReleaseItemViewModel(
                    release.Version,
                    isInstalled: false,
                    release,
                    SelectRollback,
                    release.IsPrerelease));
            }
            SetVersionHistoryState(releases.Count == 0
                ? VersionHistoryState.Empty
                : VersionHistoryState.Ready);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[UpdateVm] Version history load failed");
            SetVersionHistoryState(VersionHistoryState.Failed);
        }
        finally
        {
            IsLoadingVersionHistory = false;
        }
    }

    private void SelectRollback(UpdateSourceInfo info)
    {
        if (IsDownloading || IsLoadingVersionHistory || IsRollbackAssistanceBusy)
            return;
        if (_rollbackAssistanceFlow)
            CancelRollback();
        _assistedListedRelease = null;
        SelectedRollback = info;
        IsRollbackConfirmationVisible = true;
    }

    private void SetVersionHistoryState(VersionHistoryState state)
    {
        if (_versionHistoryState == state)
            return;
        _versionHistoryState = state;
        OnPropertyChanged(nameof(VersionHistoryMessage));
    }

    [RelayCommand]
    private async Task ConfirmRollbackAsync()
    {
        if (!IsRollbackConfirmationVisible || SelectedRollback is not { } target || IsDownloading)
            return;

        RollbackAssistDecision? approved = null;
        if (_rollbackAssistanceFlow)
        {
            approved = _rollbackDecision;
            if (approved?.Kind != RollbackAssistKind.OfferRollback || !IsCurrentRecoveryDecision(approved))
            {
                RollbackAssistanceError = CoreStrings.RollbackAssistanceExpired;
                return;
            }
            if (!IsRollbackHostSupported())
            {
                RollbackAssistanceError = CoreStrings.RollbackAssistanceUnavailable;
                return;
            }
            var incompatibility = ActiveConfigIncompatibility();
            if (!string.IsNullOrWhiteSpace(incompatibility))
            {
                RollbackAssistanceError = CoreStrings.RollbackAssistanceIncompatibleBody(incompatibility);
                return;
            }
            var verdict = RollbackArtifactPolicy.CreateSignedRecoveryArtifact(
                AppVersion.Version,
                _settings.IsExperimental,
                listedRelease: _assistedListedRelease,
                isWindows: true);
            if (!verdict.Eligible || verdict.Artifact is not { } artifact ||
                !Equals(artifact, target))
            {
                RollbackAssistanceError = verdict.Eligible
                    ? CoreStrings.RollbackAssistanceFailed(CoreStrings.RollbackAssistanceNoCompatible)
                    : RollbackArtifactErrorText(verdict);
                return;
            }
        }

        if (approved == null)
            _pendingUpdate = target;
        IsRollbackConfirmationVisible = false;
        IsVersionHistoryVisible = false;
        IsVisible = approved == null;
        IsRollbackAssistanceBusy = approved != null;
        await ApplyUpdateAsync(target, approved);
    }

    [RelayCommand]
    private void CancelRollback()
    {
        SelectedRollback = null;
        IsRollbackConfirmationVisible = false;
        _rollbackAssistanceFlow = false;
        _assistedListedRelease = null;
    }

    [RelayCommand]
    private Task DownloadAndApplyAsync() => !IsDownloading && _pendingUpdate is { } update
        ? ApplyUpdateAsync(update, null)
        : Task.CompletedTask;

    private async Task ApplyUpdateAsync(UpdateSourceInfo target, RollbackAssistDecision? approved)
    {
        _errorLocked = false;
        IsDownloading = true;
        DownloadProgress = 0;
        Message = Strings.UpdateDownloading;

        var handoffStarted = false;
        try
        {
            _logger.Information(
                "[UpdateVm] Starting {Kind} from {CurrentVersion} to {TargetVersion} (asset={AssetName}, size={AssetSize})",
                approved != null ? "assisted rollback" : "update",
                AppVersion.Version,
                target.Version,
                target.AssetName,
                target.AssetSize);
            var extractedDir = await _updateSource.DownloadAsync(target, progress: null).ConfigureAwait(false);
            _logger.Information(
                "[UpdateVm] Update package downloaded and staged for {TargetVersion}",
                target.Version);
            if (approved != null && (SignedRecoveryManifestTrust.Manifest is not { } manifest ||
                manifest.Version != target.Version || !VerifyStagedManifest(extractedDir, manifest)))
                throw new InvalidOperationException(CoreStrings.RollbackAssistanceManifestUnavailable);
            var finish = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (approved != null)
                {
                    if (!IsCurrentRecoveryDecision(approved))
                        throw new InvalidOperationException(CoreStrings.RollbackAssistanceExpired);
                    if (ActiveConfigIncompatibility() is { } reason)
                        throw new InvalidOperationException(CoreStrings.RollbackAssistanceIncompatibleBody(reason));
                }
                Message = Strings.UpdateApplying;
                return ReserveRestart?.Invoke();
            });
            bool applied = false;
            try
            {
                if (approved != null && _rollbackHistory != null)
                {
                    _rollbackHistory.BeginRollbackHandoff(target.Version, approved.ConfigFingerprint);
                    handoffStarted = true;
                }

                applied = await _updateSource.ApplyAsync(target, extractedDir).ConfigureAwait(false);
                if (!applied) throw new InvalidOperationException(Core.Localization.Strings.UpdateInstallNotStarted);
                _logger.Information(
                    "[UpdateVm] Update helper started for {TargetVersion}; exiting current instance",
                    target.Version);
                if (approved == null)
                    _rollbackHistory?.ClearRollbackChoice();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    Message = Strings.UpdateRestarting;
                    _exitApplication(0);
                });
            }
            finally
            {
                if (finish != null) await Dispatcher.UIThread.InvokeAsync(() => finish(applied));
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[UpdateVm] Update failed");
            _errorLocked = true;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (approved != null)
                {
                    if (handoffStarted)
                        _rollbackHistory?.FailRollbackHandoff(target.Version);
                    IsRollbackAssistanceBusy = false;
                    RollbackAssistanceError = CoreStrings.RollbackAssistanceFailed(ex.Message);
                }
                Message = string.Format(Strings.UpdateFailed, ex.Message);
                IsDownloading = false;
                DownloadProgress = 0;
            });
        }
    }

    [RelayCommand]
    private void Dismiss()
    {
        IsVisible = false;
    }
}

public sealed class RollbackReleaseItemViewModel : ObservableObject
{
    public RollbackReleaseItemViewModel(
        string version,
        bool isInstalled,
        UpdateSourceInfo? info,
        Action<UpdateSourceInfo>? onSelect,
        bool isPrerelease = false)
    {
        Version = version;
        IsInstalled = isInstalled;
        IsPrerelease = isPrerelease;
        SelectCommand = new RelayCommand(
            () =>
            {
                if (info != null)
                    onSelect?.Invoke(info);
            },
            () => !isInstalled);
    }

    public string Version { get; }
    public bool IsInstalled { get; }
    public bool IsPrerelease { get; }
    public string DisplayVersion => IsPrerelease ? $"v{Version}  ·  {Strings.PrereleaseLabel}" : $"v{Version}";
    public string StateText => IsInstalled ? Strings.InstalledVersion : Strings.RollbackAction;
    public IRelayCommand SelectCommand { get; }

    internal void NotifyLangChanged()
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(DisplayVersion));
    }
}
