#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Threading;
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

    internal Func<UpdateSettings> CurrentSettings { get; set; }
    internal Func<string, Task> CheckInstallationAsync { get; set; }
    private CancellationTokenSource _channelRequests = new();
    private (CancellationToken Token, bool IncludePrereleases) CurrentChannel =>
        (_channelRequests.Token, CurrentSettings().IsExperimental);
    private readonly ILogger _logger;
    private readonly UpdateChecker _updateChecker;
    private Task _startupCleanup = Task.CompletedTask;
    private readonly IUpdateSource? _sourceOverride;
    private IUpdateSource UpdateSource => _sourceOverride ?? PlatformServices.CreateUpdateSource(
        CurrentSettings(), AppVersion.Version, PolicyHttpClient.Shared, desktopInstaller: _updateChecker);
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
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private int _downloadProgress;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private bool _isProgressIndeterminate = true;
    public string ProgressText => IsProgressIndeterminate ? string.Empty : $"{DownloadProgress}%";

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
        RefreshBannerMessage();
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
    public bool VersionHistoryFailed => _versionHistoryState == VersionHistoryState.Failed;

    public string VersionHistoryMessage => _versionHistoryState switch
    {
        VersionHistoryState.Loading => Strings.LoadingVersions,
        VersionHistoryState.Ready => CurrentChannel.IncludePrereleases ? Strings.RollbackSafetyHintCandidates : Strings.RollbackSafetyHint,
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

    private enum BannerStage { None, Offer, Download, Apply, Restart }
    private BannerStage _bannerStage;
    private object? _download;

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
        CurrentSettings = () => settings;
        _logger = logger;
        _rollbackHistory = rollbackHistory;
        _updateChecker = new UpdateChecker(settings, AppVersion.Version);
        _sourceOverride = updateSource;
        CheckInstallationAsync = updateSource is null or GitHubReleaseSource
            ? UpdateChecker.CheckSelfUpdateSupportAsync
            : static _ => Task.CompletedTask;
        _exitApplication = exitApplication ?? Environment.Exit;

        // Installer status strings include technical details. Keep the banner localized.
        _updateChecker.StatusChanged += status => _logger.Information("[UpdateVm] {Status}", status);
    }

    internal void InvalidateChannel()
    {
        // A switch away and back must also invalidate results still in flight.
        using var previous = _channelRequests;
        _channelRequests = new();
        _download = null;
        _bannerStage = BannerStage.None;
        IsProgressIndeterminate = true;
        _pendingUpdate = null;
        IsVisible = false;
        Message = string.Empty;
        DownloadProgress = 0;
        CheckState = UpdateCheckState.Default;
        CancelRollback();
        RollbackAssistanceError = string.Empty;
        StableVersions.Clear();
        IsVersionHistoryVisible = false;
        SetVersionHistoryState(VersionHistoryState.None);
        try { previous.Cancel(); }
        catch (AggregateException ex) { _logger.Debug(ex, "[UpdateVm] Old channel cancellation failed"); }
    }

    private bool IsCurrentChannel((CancellationToken Token, bool IncludePrereleases) channel)
    {
        if (channel.Token != _channelRequests.Token) return false;
        if (channel.IncludePrereleases == CurrentSettings().IsExperimental) return true;
        // Reloading settings can replace the channel without a toggle event.
        InvalidateChannel();
        return false;
    }

    private static bool AllowedOnChannel(UpdateSourceInfo info, bool includePrereleases) =>
        UpdateChecker.TryParseSemVer(info.Version, out var version) &&
        (includePrereleases || (!info.IsPrerelease && version.Rc == null));

    public async Task CheckOnStartupAsync()
    {
        try
        {
            CompleteRollbackHandoff();
            // Sweeping an expired update can delete hundreds of MB. Overlap it
            // with the release query, but finish before staging another update.
            _startupCleanup = Task.Run(_updateChecker.CleanupStagingDir);
            if (_rollbackHistory?.ShouldSuppressAutomaticUpdates() == true)
            {
                _logger.Information("[UpdateVm] Automatic update check skipped after a deliberate rollback");
                await _startupCleanup.ConfigureAwait(false);
                return;
            }
            var channel = CurrentChannel;
            var info = await UpdateSource.CheckAsync(channel.Token).ConfigureAwait(false);
            await _startupCleanup.ConfigureAwait(false);
            if (info != null)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!IsCurrentChannel(channel) || IsDownloading || !AllowedOnChannel(info, channel.IncludePrereleases))
                        return;
                    _logger.Information(
                        "[UpdateVm] Update available on startup: {Version} (asset={AssetName}, size={AssetSize})",
                        info.Version, info.AssetName, info.AssetSize);
                    _pendingUpdate = info;
                    ShowUpdateNotification();
                });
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
        var channel = CurrentChannel;
        try
        {
            var info = await UpdateSource.CheckAsync(channel.Token);
            if (!IsCurrentChannel(channel)) return;
            if (IsDownloading)
            {
                CheckState = UpdateCheckState.Default;
                return;
            }
            if (info != null && AllowedOnChannel(info, channel.IncludePrereleases))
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
                _pendingUpdate = null;
                IsVisible = false;
                CheckState = UpdateCheckState.UpToDate;
            }
        }
        catch (Exception ex)
        {
            if (!IsCurrentChannel(channel)) return;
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
        _bannerStage = BannerStage.Offer;
        RefreshBannerMessage();
        IsVisible = true;
    }

    private void RefreshBannerMessage()
    {
        if (_pendingUpdate is not { } target) return;
        Message = _bannerStage switch
        {
            BannerStage.Offer when target.AssetSize > 0 =>
                string.Format(Strings.UpdateAvailableMessage, target.Version, target.AssetSize / 1024.0 / 1024.0),
            BannerStage.Offer => CoreStrings.UpdateAvailableWithVersion(target.Version),
            BannerStage.Download => CoreStrings.UpdateDownloadingTarget(target.Version),
            BannerStage.Apply => Strings.UpdateApplying,
            BannerStage.Restart => Strings.UpdateRestarting,
            _ => Message,
        };
    }

    private sealed class DownloadReporter(Action<int?> update) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress sample)
        {
            int? percentage = sample.TotalBytes is > 0 && sample.BytesReceived >= 0
                ? (int)Math.Min(100m, 100m * sample.BytesReceived / sample.TotalBytes.Value) : null;
            Dispatcher.UIThread.Post(() => update(percentage));
        }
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
        await LoadVersionHistoryAsync();
    }

    [RelayCommand]
    private Task RetryVersionHistoryAsync() =>
        IsVersionHistoryVisible && VersionHistoryFailed && !IsLoadingVersionHistory &&
        !IsDownloading && !IsRollbackAssistanceBusy ? LoadVersionHistoryAsync() : Task.CompletedTask;

    private async Task LoadVersionHistoryAsync()
    {
        IsLoadingVersionHistory = true;
        SetVersionHistoryState(VersionHistoryState.Loading);
        StableVersions.Clear();
        StableVersions.Add(new RollbackReleaseItemViewModel(
            AppVersion.Version, isInstalled: true, info: null, onSelect: null,
            isPrerelease: AppVersion.Version.Contains('-')));

        var channel = CurrentChannel;
        try
        {
            var includeCandidates = channel.IncludePrereleases;
            var releases = await UpdateSource.ListOlderAsync(
                includeCandidates ? CandidateHistoryLimit : StableHistoryLimit, includeCandidates, channel.Token);
            if (!IsCurrentChannel(channel)) return;
            foreach (var release in releases)
            {
                if (!AllowedOnChannel(release, includeCandidates)) continue;
                StableVersions.Add(new RollbackReleaseItemViewModel(
                    release.Version,
                    isInstalled: false,
                    release,
                    info => { if (IsCurrentChannel(channel)) SelectRollback(info); },
                    release.IsPrerelease));
            }
            SetVersionHistoryState(StableVersions.Count == 1
                ? VersionHistoryState.Empty
                : VersionHistoryState.Ready);
        }
        catch (Exception ex)
        {
            if (!IsCurrentChannel(channel)) return;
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
        OnPropertyChanged(nameof(VersionHistoryFailed));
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
            var incompatibility = ActiveConfigIncompatibility(target.Version);
            if (!string.IsNullOrWhiteSpace(incompatibility))
            {
                RollbackAssistanceError = CoreStrings.RollbackAssistanceIncompatibleBody(incompatibility);
                return;
            }
            var verdict = RollbackArtifactPolicy.CreateSignedRecoveryArtifact(
                AppVersion.Version,
                CurrentChannel.IncludePrereleases,
                listedRelease: _assistedListedRelease,
                isWindows: RollbackHost.Windows, architecture: RollbackHost.Cpu);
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
        var channel = CurrentChannel;
        void VerifyTarget()
        {
            if (!IsCurrentChannel(channel) || !AllowedOnChannel(target, channel.IncludePrereleases))
                throw new InvalidOperationException(CoreStrings.UpdateChannelChanged);
            if (ActiveConfigIncompatibility(target.Version) is { Length: > 0 } reason)
                throw new InvalidOperationException(CoreStrings.RollbackAssistanceIncompatibleBody(reason));
        }

        var download = _download = new object();
        _bannerStage = BannerStage.Download;
        IsProgressIndeterminate = true;
        IsDownloading = true;
        DownloadProgress = 0;
        Message = CoreStrings.UpdateDownloadingTarget(target.Version);

        var handoffStarted = false;
        string? extractedDir = null;
        try
        {
            await _startupCleanup;
            await CheckInstallationAsync(target.Version);
            VerifyTarget();
            var source = UpdateSource;
            _logger.Information(
                "[UpdateVm] Starting {Kind} from {CurrentVersion} to {TargetVersion} (asset={AssetName}, size={AssetSize})",
                approved != null ? "assisted rollback" : "update",
                AppVersion.Version,
                target.Version,
                target.AssetName,
                target.AssetSize);
            var reporter = new DownloadReporter(percentage =>
            {
                if (!ReferenceEquals(download, _download) || !IsCurrentChannel(channel)) return;
                IsProgressIndeterminate = !percentage.HasValue;
                DownloadProgress = percentage ?? 0;
            });
            extractedDir = await source.DownloadAsync(target, reporter, channel.Token).ConfigureAwait(false);
            channel.Token.ThrowIfCancellationRequested();
            _logger.Information(
                "[UpdateVm] Update package downloaded and staged for {TargetVersion}",
                target.Version);
            if (approved != null && (SignedRecoveryManifestTrust.Manifest is not { } manifest ||
                manifest.Version != target.Version || !VerifyStagedManifest(extractedDir, manifest)))
                throw new InvalidOperationException(CoreStrings.RollbackAssistanceManifestUnavailable);
            // Ownership and user choices can change while downloading. Check both before stopping the tunnel.
            await CheckInstallationAsync(target.Version).ConfigureAwait(false);
            var finish = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (approved != null && !IsCurrentRecoveryDecision(approved))
                    throw new InvalidOperationException(CoreStrings.RollbackAssistanceExpired);
                VerifyTarget();
                _download = null;
                _bannerStage = BannerStage.Apply;
                IsProgressIndeterminate = true;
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

                applied = await source.ApplyAsync(target, extractedDir).ConfigureAwait(false);
                if (!applied) throw new InvalidOperationException(Core.Localization.Strings.UpdateInstallNotStarted);
                _logger.Information(
                    "[UpdateVm] Update helper started for {TargetVersion}; exiting current instance",
                    target.Version);
                if (approved == null)
                    _rollbackHistory?.ClearRollbackChoice();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _bannerStage = BannerStage.Restart;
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
            _updateChecker.DiscardWindowsStage(extractedDir);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _download = null;
                _bannerStage = BannerStage.None;
                IsProgressIndeterminate = true;
                if (approved != null)
                {
                    if (handoffStarted)
                        _rollbackHistory?.FailRollbackHandoff(target.Version);
                    IsRollbackAssistanceBusy = false;
                }
                if (IsCurrentChannel(channel))
                {
                    _logger.Error(ex, "[UpdateVm] Update failed");
                    if (approved != null)
                        RollbackAssistanceError = CoreStrings.RollbackAssistanceFailed(ex.Message);
                    Message = string.Format(Strings.UpdateFailed, ex.Message);
                }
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
