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
        if (_updates.BeginCheck(manual) is not { } check) return;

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
            if (!_updates.TryCompleteCheck(check)) return;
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
                        ShowMenuFeedback(Localization.Ru
                            ? $"Доступна версия {info.Version}. Обновить можно на главном экране."
                            : $"Version {info.Version} is available. Update from the Home screen.");
                    else
                        _mainScroller?.ScrollToHome();
                }
            }
        }).GetTask().ConfigureAwait(false);
    }

    private void SyncUpdateChannel()
    {
        if (_updates.SetChannel(AndroidStorage.GetUpdateChannel())) DismissUpdateOffer();
    }

    private bool IsCurrentUpdateOffer(AndroidUpdateSession.Offer offer)
    {
        SyncUpdateChannel();
        return _updates.IsCurrent(offer);
    }

    private void PromptUpdateAvailable(UpdateSourceInfo info)
    {
        if (!_updates.SetOffer(info)) return;
        if (_updateBannerTitle is not null)
        {
            var sizeMb = info.AssetSize / 1024.0 / 1024.0;
            _updateBannerTitle.Text = string.Format(Localization.UpdateBannerTitle,
                info.Version, sizeMb);
        }
        if (_updateBannerSubtitle is not null)
        {
            _updateBannerSubtitle.Text = Localization.UpdateBannerSubtitle;
            _updateBannerSubtitle.IsVisible = true;
        }
        if (_updateBannerAction is not null)
        {
            _updateBannerAction.Content = Localization.UpdateButtonDownload;
            _updateBannerAction.IsEnabled = !_updateDownloadInFlight;
        }
        if (_updateBanner is not null)
            _updateBanner.IsVisible = !_imeVisible;
    }

    private void OnUpdateBannerActionClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        SyncUpdateChannel();
        if (_updateBannerAction is null || _updates.PendingOffer is not { } offer) return;
        var label = _updateBannerAction.Content as string;

        if (string.Equals(label, Localization.UpdateButtonGrantPermission, StringComparison.Ordinal))
        {
            if (offer.ApkPath is null) return;
            if (AndroidUpdater.CanRequestInstall())
            {
                if (_updateBannerAction is not null)
                    _updateBannerAction.Content = Localization.UpdateButtonInstall;
                if (_updateBannerSubtitle is not null)
                    _updateBannerSubtitle.IsVisible = false;
                HandleInstallClick(offer);
                return;
            }
            AndroidUpdater.RequestInstallPermission();
            if (_updateBannerSubtitle is not null)
            {
                _updateBannerSubtitle.Text = Localization.UpdateInstallPermissionGranted;
                _updateBannerSubtitle.IsVisible = true;
            }
            return;
        }

        if (string.Equals(label, Localization.UpdateButtonInstall, StringComparison.Ordinal))
        {
            HandleInstallClick(offer);
            return;
        }

        _ = DownloadAndInstallAsync(offer);
    }

    private async Task DownloadAndInstallAsync(AndroidUpdateSession.Offer offer)
    {
        if (_updateDownloadInFlight || !IsCurrentUpdateOffer(offer)) return;
        _updateDownloadInFlight = true;
        offer.ApkPath = null;

        var reportProgress = true;
        string? apkPath = null;
        var packageStatus = AndroidUpdatePackageStatus.InvalidPackage;
        Exception? failure = null;
        try
        {
            if (_updateBannerAction is not null) _updateBannerAction.IsEnabled = false;
            if (_updateBannerSubtitle is not null) _updateBannerSubtitle.IsVisible = false;

            var progress = new Progress<DownloadProgress>(p =>
            {
                if (reportProgress && IsCurrentUpdateOffer(offer) && _updateBannerTitle is not null)
                {
                    var pct = p.Percent ?? 0;
                    _updateBannerTitle.Text = string.Format(Localization.UpdateDownloading, pct);
                }
            });

            var source = GetOrBuildUpdateSource();
            apkPath = await source.DownloadAsync(offer.Info, progress).ConfigureAwait(false);
            packageStatus = AndroidUpdater.CheckPackageCompatibility(apkPath, offer.Info.Version);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            reportProgress = false;
            _updateDownloadInFlight = false;
            SyncUpdateChannel();
            if (_updates.PendingOffer is not null && _updateBannerAction is not null)
                _updateBannerAction.IsEnabled = true;
            if (!_updates.IsCurrent(offer))
            {
                AndroidUpdatePackage.DeleteDownloadFile(apkPath);
                return;
            }

            var error = failure is not null
                ? string.Format(Localization.UpdateDownloadFailed, failure.Message)
                : packageStatus switch
                {
                    AndroidUpdatePackageStatus.Eligible => null,
                    AndroidUpdatePackageStatus.SignerMismatch => Localization.UpdateSignerMismatch,
                    _ => Localization.UpdateInvalidPackage,
                };
            if (error is not null)
            {
                AndroidUpdatePackage.DeleteDownloadFile(apkPath);
                if (_updateBannerTitle is not null)
                    _updateBannerTitle.Text = error;
                if (_updateBannerAction is not null)
                    _updateBannerAction.Content = Localization.UpdateButtonRetry;
                return;
            }

            if (apkPath is null || !_updates.TryStage(offer, apkPath))
            {
                AndroidUpdatePackage.DeleteDownloadFile(apkPath);
                return;
            }
            if (_updateBannerTitle is not null)
                _updateBannerTitle.Text = Localization.UpdateDownloadDone;
            if (_updateBannerAction is not null)
                _updateBannerAction.Content = Localization.UpdateButtonInstall;
            HandleInstallClick(offer);
        }).GetTask().ConfigureAwait(false);
    }

    private void HandleInstallClick(AndroidUpdateSession.Offer offer)
    {
        if (!IsCurrentUpdateOffer(offer) || offer.ApkPath is not { } apkPath) return;

        if (!AndroidUpdater.CanRequestInstall())
        {
            if (_updateBannerTitle is not null)
                _updateBannerTitle.Text = Localization.UpdateInstallPermissionNeeded;
            if (_updateBannerSubtitle is not null)
            {
                _updateBannerSubtitle.Text = string.Empty;
                _updateBannerSubtitle.IsVisible = false;
            }
            if (_updateBannerAction is not null)
                _updateBannerAction.Content = Localization.UpdateButtonGrantPermission;
            return;
        }

        _ = LaunchInstallAsync(offer, apkPath);
    }

    private async Task LaunchInstallAsync(AndroidUpdateSession.Offer offer, string apkPath)
    {
        if (!IsCurrentUpdateOffer(offer)) return;
        try
        {
            var source = GetOrBuildUpdateSource();
            var dispatched = await source.ApplyAsync(offer.Info, apkPath).ConfigureAwait(false);
            if (!dispatched)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!IsCurrentUpdateOffer(offer)) return;
                    if (_updateBannerTitle is not null)
                        _updateBannerTitle.Text = Localization.UpdateInstallLaunchFailed;
                    if (_updateBannerAction is not null)
                        _updateBannerAction.Content = Localization.UpdateButtonRetry;
                }).GetTask().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsCurrentUpdateOffer(offer)) return;
                if (_updateBannerTitle is not null)
                    _updateBannerTitle.Text = string.Format(Localization.UpdateDownloadFailed, ex.Message);
                if (_updateBannerAction is not null)
                    _updateBannerAction.Content = Localization.UpdateButtonRetry;
            }).GetTask().ConfigureAwait(false);
        }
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
