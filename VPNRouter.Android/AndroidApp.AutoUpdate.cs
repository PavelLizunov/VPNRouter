using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System;
using System.Threading.Tasks;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using Step = VPNRouter.Android.AndroidUpdateSession.Offer.Step;
using Next = VPNRouter.Android.AndroidUpdateSession.Offer.Next;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private IUpdateSource? _updateSource;

    private string? _updateSourceChannel;
    private readonly AndroidUpdateSession _updates = new();
    private bool _updateDownloadInFlight;

    private IUpdateSource GetOrBuildUpdateSource()
    {
        var channel = AndroidStorage.GetUpdateChannel();
        if (_updateSource is not null &&
            string.Equals(_updateSourceChannel, channel, StringComparison.Ordinal))
        {
            return _updateSource;
        }

        var settings = new UpdateSettings
        {
            GitHubRepo = "PavelLizunov/VPNRouter",
            Channel = channel,
        };
        _updateSource = PlatformServices.CreateUpdateSource(
            settings,
            AppVersion.Version,
            PolicyHttpClient.Shared,
            androidInstaller: new AndroidInstallerAdapter());
        _updateSourceChannel = channel;
        return _updateSource;
    }

    private void BuildUpdateBanner(double radiusMd)
    {
        _updateBannerTitle = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(13),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        _updateBannerTitle.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        _updateBannerSubtitle = new TextBlock
        {
            Text = string.Empty,
            FontSize = UiScale.Fs(11),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        };
        _updateBannerSubtitle.BindToken(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        _updateBannerAction = new Avalonia.Controls.Button
        {
            MinHeight = 48,
            Content = Localization.UpdateButtonDownload,
            FontSize = UiScale.Fs(12),
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(radiusMd),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        _updateBannerAction.BindToken(Avalonia.Controls.Button.BackgroundProperty, "AccentSolidBrush");
        _updateBannerAction.BindToken(Avalonia.Controls.Button.ForegroundProperty, "AccentOnSolidBrush");
        _updateBannerAction.Click += OnUpdateBannerActionClicked;

        _updateBannerDismiss = new Avalonia.Controls.Button
        {
            MinHeight = 48,
            Content = Localization.UpdateButtonDismiss,
            FontSize = UiScale.Fs(12),
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(radiusMd),
            Background = Avalonia.Media.Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        _updateBannerDismiss.BindToken(Avalonia.Controls.Button.ForegroundProperty, "TextSecondaryBrush");
        _updateBannerDismiss.Click += OnUpdateBannerDismissClicked;

        var buttonRow = new AndroidActionPair(_updateBannerDismiss, _updateBannerAction)
        {
            Margin = new Thickness(0, 8, 0, 0),
        };

        var bannerStack = new StackPanel
        {
            Spacing = 0,
            Children = { _updateBannerTitle, _updateBannerSubtitle, buttonRow },
        };

        _updateBanner = new Border
        {
            Padding = new Thickness(14, 12),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radiusMd),
            Child = bannerStack,
            IsVisible = false,
        };
        _updateBanner.BindToken(Border.BackgroundProperty, "AccentBgSubtleBrush");
        _updateBanner.BindToken(Border.BorderBrushProperty, "BorderAccentBrush");
    }

    private async Task RunUpdateCheckAsync(bool manual)
    {
        // VPNRouter's own UID is excluded from Android TUN; avoid unrequested underlay HTTP in Super-strict mode.
        if (!manual && AndroidStorage.GetSuperStrictMode())
            return;
        SyncUpdateChannel();
        if (manual)
            ShowMenuFeedback(Localization.UpdateCheckChecking);
        var check = _updates.BeginCheck(manual);
        RefreshSettingsUpdateResult();
        if (check == null) return;

        UpdateSourceInfo? info = null;
        var failed = false;
        try
        {
            info = await GetOrBuildUpdateSource().CheckAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failed = true;
            global::Android.Util.Log.Warn("VpnRouter", $"Update check failed ({ex.GetType().Name})");
        }
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            SyncUpdateChannel();
            if (!_updates.TryCompleteCheck(check, failed, info?.Version)) return;
            RefreshSettingsUpdateResult();
            if (failed)
            {
                if (check.Manual) ShowMenuFeedback(Localization.CheckFailed);
            }
            else if (info is null)
            {
                DismissUpdateOffer();
                if (check.Manual) ShowMenuFeedback(Localization.UpdateCheckUpToDate);
            }
            else
            {
                PromptUpdateAvailable(info);
                if (check.Manual)
                {
                    if (_advShellOverlay is { IsVisible: true } || _imeVisible)
                        ShowMenuFeedback(string.Format(Strings.AndroidUpdateAvailableHere, info.Version));
                    else
                        _mainScroller?.ScrollToHome();
                }
            }
        }).GetTask().ConfigureAwait(false);
    }

    private void SyncUpdateChannel()
    {
        if (!_updates.SetChannel(AndroidStorage.GetUpdateChannel())) return;
        DismissUpdateOffer();
        RefreshSettingsUpdateResult();
    }

    private void RefreshSettingsUpdateResult()
    {
        if (_settingsCheckUpdates != null)
            _settingsCheckUpdates.IsEnabled = !_updates.Checking;
        if (_settingsUpdateResult == null) return;
        var latest = _updates.LastCheck;
        _settingsUpdateResult.IsVisible = _updates.Checking || latest != null;
        _settingsUpdateResult.Foreground = GetBrush(!_updates.Checking && latest?.Failed == true
            ? "WarningFgBrush" : "TextSecondaryBrush");
        if (_updates.Checking || latest == null)
        {
            _settingsUpdateResult.Text = _updates.Checking ? Localization.UpdateCheckChecking : "";
            return;
        }
        var message = latest.Failed ? Localization.CheckFailed :
            latest.Version is { Length: > 0 } version ? string.Format(Strings.AndroidUpdateAvailableHere, version)
            : Localization.UpdateCheckUpToDate;
        var time = latest.At.ToLocalTime().ToString(Localization.Ru ? "dd.MM.yyyy HH:mm" : "yyyy-MM-dd HH:mm",
            System.Globalization.CultureInfo.InvariantCulture);
        _settingsUpdateResult.Text = $"{time} · {message}";
    }

    private bool IsCurrentUpdateOffer(AndroidUpdateSession.Offer offer)
    {
        SyncUpdateChannel();
        return _updates.IsCurrent(offer);
    }

    private readonly AndroidTapGuard _updateActions = new();

    private void PromptUpdateAvailable(UpdateSourceInfo info)
    {
        _updates.SetOffer(info);
        PaintUpdateOffer();
    }

    private void PaintUpdateOffer()
    {
        if (_updates.PendingOffer is not { } offer || _updateBanner == null || _updateBannerTitle == null ||
            _updateBannerSubtitle == null || _updateBannerAction == null || _updateBannerDismiss == null) return;
        var info = offer.Info;
        _updateBannerTitle.Text = info.AssetSize > 0
            ? string.Format(Localization.UpdateBannerTitle, info.Version, info.AssetSize / 1024.0 / 1024.0)
            : string.Format(Strings.AndroidUpdateTitleOnly, info.Version);
        _updateBannerSubtitle.Text = offer.State switch
        {
            Step.Downloading => offer.Percent is { } percent
                ? string.Format(Localization.UpdateDownloading, percent) : Strings.AndroidUpdateStarted,
            Step.DownloadFailed => Strings.AndroidUpdateFetchError,
            Step.SignerMismatch => Localization.UpdateSignerMismatch,
            Step.InvalidPackage => Localization.UpdateInvalidPackage,
            Step.NeedsPermission => Localization.UpdateInstallPermissionNeeded,
            Step.SettingsOpened => Strings.AndroidUpdateCheckAccess,
            Step.SettingsUnavailable => Strings.AndroidSettingsUnavailable,
            Step.Ready => Localization.UpdateDownloadDone,
            Step.LaunchingInstaller => Strings.AndroidUpdateLaunch,
            Step.LaunchFailed => Localization.UpdateInstallLaunchFailed,
            Step.SentToInstaller => Strings.AndroidUpdateInstallHandoff,
            _ => Strings.AndroidUpdateFetchHint,
        };
        bool problem = offer.State is Step.DownloadFailed or Step.SignerMismatch or Step.InvalidPackage or
            Step.SettingsUnavailable or Step.LaunchFailed;
        _updateBannerSubtitle.BindToken(TextBlock.ForegroundProperty, problem ? "DangerFgBrush" : "TextSecondaryBrush");
        string action = offer.Action switch
        {
            Next.OpenSettings => Strings.AndroidUpdateSettings,
            Next.Install when offer.State != Step.Ready => Strings.AndroidUpdateRetryInstall,
            Next.Install or Next.None when offer.State != Step.Downloading => Localization.UpdateButtonInstall,
            _ => problem ? Localization.UpdateButtonRetry : Localization.UpdateButtonDownload,
        };
        _updateBannerAction.Content = new TextBlock { Text = action, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(_updateBannerAction, action);
        _updateBannerAction.IsEnabled = !_updateDownloadInFlight && offer.Action != Next.None;
        _updateBannerDismiss.Content = Localization.UpdateButtonDismiss;
        _updateBannerDismiss.IsEnabled = offer.State != Step.LaunchingInstaller;
        _updateBanner.IsVisible = !_imeVisible;
    }

    private void RecheckUpdateAccess()
    {
        SyncUpdateChannel();
        if (_updates.PendingOffer is not { ApkPath: { } path } offer) return;
        offer.UpdateAccess(System.IO.File.Exists(path), AndroidUpdater.CanRequestInstall());
        PaintUpdateOffer();
    }

    private void OnUpdateBannerActionClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        SyncUpdateChannel();
        if (_updateDownloadInFlight || _updates.PendingOffer is not { } offer || !AcceptTap(_updateActions)) return;
        var requested = offer.Action;
        // An Install tap never becomes a download or a permissions request under the user.
        if (offer.ApkPath != null) RecheckUpdateAccess();
        if (!_updates.IsCurrent(offer) || requested != offer.Action) return;
        switch (requested)
        {
            case Next.OpenSettings:
                offer.RequestedAccess(AndroidUpdater.RequestInstallPermission());
                PaintUpdateOffer();
                break;
            case Next.Install:
                if (offer.ApkPath is { } path && offer.StartInstall()) _ = LaunchInstallAsync(offer, path);
                break;
            case Next.Download:
                _ = DownloadOfferAsync(offer);
                break;
        }
    }

    private async Task DownloadOfferAsync(AndroidUpdateSession.Offer offer)
    {
        if (_updateDownloadInFlight || !IsCurrentUpdateOffer(offer)) return;
        _updateDownloadInFlight = true;
        offer.Downloading(null);
        PaintUpdateOffer();
        string? apkPath = null;
        AndroidUpdatePackageStatus? status = null;
        try
        {
            var progress = new Progress<DownloadProgress>(p =>
            {
                if (offer.State != Step.Downloading || !IsCurrentUpdateOffer(offer) ||
                    _updateBannerSubtitle == null || offer.Percent == p.Percent) return;
                offer.Downloading(p.Percent);
                _updateBannerSubtitle.Text = offer.Percent is { } percent
                    ? string.Format(Localization.UpdateDownloading, percent) : Strings.AndroidUpdateStarted;
            });
            var source = GetOrBuildUpdateSource();
            apkPath = await source.DownloadAsync(offer.Info, progress);
            status = await Task.Run(() => AndroidUpdater.CheckPackageCompatibility(apkPath, offer.Info.Version));
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Update download failed ({ex.GetType().Name})");
        }
        finally { _updateDownloadInFlight = false; }

        if (!IsCurrentUpdateOffer(offer))
        {
            AndroidUpdatePackage.DeleteDownloadFile(apkPath);
            PaintUpdateOffer();
            return;
        }
        if (status != AndroidUpdatePackageStatus.Eligible || apkPath == null || !_updates.TryStage(offer, apkPath))
        {
            AndroidUpdatePackage.DeleteDownloadFile(apkPath);
            offer.Failed(status);
            PaintUpdateOffer();
            return;
        }
        RecheckUpdateAccess();
    }

    private async Task LaunchInstallAsync(AndroidUpdateSession.Offer offer, string path)
    {
        PaintUpdateOffer();
        try
        {
            var status = await Task.Run(() => AndroidUpdater.CheckPackageCompatibility(path, offer.Info.Version));
            if (!IsCurrentUpdateOffer(offer) || offer.ApkPath != path) return;
            if (status != AndroidUpdatePackageStatus.Eligible)
            {
                AndroidUpdatePackage.DeleteDownloadFile(path);
                offer.Failed(status);
            }
            else if (!AndroidUpdater.CanRequestInstall() || MainActivity.IsActivityPaused ||
                _updateBanner?.IsEffectivelyVisible != true)
            {
                offer.FinishDispatch(false);
                RecheckUpdateAccess();
            }
            else
            {
                var dispatched = await GetOrBuildUpdateSource().ApplyAsync(offer.Info, path);
                if (IsCurrentUpdateOffer(offer)) offer.FinishDispatch(dispatched);
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Installer unavailable ({ex.GetType().Name})");
            if (IsCurrentUpdateOffer(offer)) offer.FinishDispatch(false);
        }
        if (IsCurrentUpdateOffer(offer)) PaintUpdateOffer();
    }

    private void OnUpdateBannerDismissClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        DismissUpdateOffer();

    private void DismissUpdateOffer()
    {
        if (_updateBanner is not null)
            _updateBanner.IsVisible = false;
        _updates.Dismiss();
    }
}
