using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.UI.Controls;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{

    private void ReseedNetworkTabState()
    {
        _settingsLoading = true;
        try
        {
            var routing = AndroidStorage.GetRoutingMode();
            if (_settingsSplitRadio is not null) _settingsSplitRadio.IsChecked = routing == "split";
            if (_settingsFullRadio is not null) _settingsFullRadio.IsChecked = routing == "full";
            if (_settingsBypassRu is not null) _settingsBypassRu.IsChecked = AndroidStorage.GetBypassRussianTraffic();
            if (_settingsSuperStrict is not null) _settingsSuperStrict.IsChecked = AndroidStorage.GetSuperStrictMode();
            if (_settingsSuperStrictGuideCard is not null) _settingsSuperStrictGuideCard.IsVisible = AndroidStorage.GetSuperStrictMode();
            if (_settingsRegularRouting != null) _settingsRegularRouting.IsVisible = !AndroidStorage.GetSuperStrictMode();
            if (_settingsSplitHint != null && _settingsSplitRadio != null)
            {
                _settingsSplitHint.Text = ActiveSplitDescription();
                AutomationProperties.SetHelpText(_settingsSplitRadio, _settingsSplitHint.Text);
            }
            RefreshAndroidSuperStrictStatus();
            if (_settingsBlockAds is not null) _settingsBlockAds.IsChecked = AndroidStorage.GetBlockAds();
            if (_settingsDnsStrategy is not null)
            {
                _settingsDnsStrategy.SelectedIndex = AndroidStorage.GetDnsStrategy() switch
                {
                    "prefer_ipv4" => 1,
                    "prefer_ipv6" => 2,
                    _ => 0,
                };
            }
#if !VPNROUTER_PLAY
            if (_settingsReceivePrereleases is not null)
                _settingsReceivePrereleases.IsChecked = AndroidStorage.GetUpdateChannel() == "experimental";
            if (_settingsCurrentVersion is not null) _settingsCurrentVersion.Text = VPNRouter.Core.AppVersion.Version;
            SyncUpdateChannel();
            RefreshSettingsUpdateResult();
#endif
            if (_settingsDpiBypassMode is not null)
            {
                _settingsDpiBypassMode.SelectedIndex = AndroidStorage.GetDpiBypassMode() switch
                {
                    "standard" => 1,
                    "aggressive" => 2,
                    _ => 0,
                };
            }
            if (_reliabilityAutoReconnect is not null)
                _reliabilityAutoReconnect.IsChecked = AndroidStorage.GetAutoReconnectOnNetworkChange();
            if (_externalControlToggle is not null)
                _externalControlToggle.IsChecked = _externalControl.Refresh();
            UpdateBatteryOptimizationStatus();

            var persisted = AndroidStorage.GetSettingsActiveSubSection();
            if (persisted != _settingsSelectedSubSection)
                SelectSettingsSubSection(persisted);
            UpdateSettingsFooterVisibility();
        }
        finally
        {
            _settingsLoading = false;
        }
    }

    private void OnSettingsRoutingChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_settingsLoading || AndroidStorage.GetSuperStrictMode()) return;
        var splitOn = _settingsSplitRadio?.IsChecked == true;
        var fullOn = _settingsFullRadio?.IsChecked == true;
        if (!splitOn && !fullOn) return;
        var newMode = splitOn ? "split" : "full";
        if (AndroidStorage.GetRoutingMode() == newMode) return;
        OnSettingSaved(AndroidStorage.SetRoutingMode(newMode));
    }

    private void OnSettingsBypassRuChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_settingsLoading || _settingsBypassRu is null || AndroidStorage.GetSuperStrictMode()) return;
        OnSettingSaved(AndroidStorage.SetBypassRussianTraffic(_settingsBypassRu.IsChecked == true));
    }

    private void OnSettingsSuperStrictChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_settingsLoading || _settingsSuperStrict is null) return;
        var enabled = _settingsSuperStrict.IsChecked == true;
        if (!AndroidStorage.SetSuperStrictMode(enabled))
        {
            ReseedNetworkTabState();
            ShowMenuFeedback(Strings.AndroidProfileSaveFailed);
            return;
        }
        var activity = MainActivity.Instance;
        if (activity != null && (MainActivity.IntendedConnected ||
            VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel()))
        {
            if (enabled && !VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.IsOsLockdownVerified())
                activity.RequestDisconnect();
            else
                activity.RequestConnect();
        }
        if (_settingsSuperStrictGuideCard is not null)
            _settingsSuperStrictGuideCard.IsVisible = enabled;
        if (_settingsRegularRouting != null) _settingsRegularRouting.IsVisible = !enabled;
        RefreshAndroidSuperStrictStatus();
        UpdatePerAppSummary();
    }

    private void RefreshAndroidSuperStrictStatus()
    {
        if (_settingsSuperStrictStatus is null) return;
        if (!AndroidStorage.GetSuperStrictMode())
        {
            _settingsSuperStrictStatus.Text = string.Empty;
            return;
        }
        var lockdownBits = VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.GetLockdownStatus();
        if (lockdownBits < 0)
        {
            _settingsSuperStrictStatus.Text = Localization.SuperStrictStatusUnverified;
            return;
        }
        var tunnelUp = VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasSuperStrictTunnel();
        var verified = lockdownBits == 3 &&
            (tunnelUp || !VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel());
        var status = SuperStrictPolicy.EvaluateStatus(enabled: true, guardVerified: verified, tunnelServing: tunnelUp);
        _settingsSuperStrictStatus.Text = status switch
        {
            SuperStrictStatus.Protected => Localization.SuperStrictStatusProtected,
            SuperStrictStatus.NetworkBlocked => Localization.SuperStrictStatusBlocked,
            _ => Localization.SuperStrictStatusUnverified,
        };
    }

    private void OnSettingsBlockAdsChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_settingsLoading || _settingsBlockAds is null) return;
        OnSettingSaved(AndroidStorage.SetBlockAds(_settingsBlockAds.IsChecked == true));
    }

    private void OnSettingsDnsStrategyChanged(object? sender, Avalonia.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || _settingsDnsStrategy is null) return;
        var value = _settingsDnsStrategy.SelectedIndex switch
        {
            1 => "prefer_ipv4",
            2 => "prefer_ipv6",
            _ => "ipv4_only",
        };
        OnSettingSaved(AndroidStorage.SetDnsStrategy(value));
    }

#if !VPNROUTER_PLAY
    private void OnSettingsChannelChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_settingsLoading || _settingsReceivePrereleases is null) return;
        if (!AndroidStorage.SetUpdateChannel(_settingsReceivePrereleases.IsChecked == true ? "experimental" : "stable"))
        {
            ReseedNetworkTabState();
            ShowMenuFeedback(Strings.AndroidProfileSaveFailed);
            return;
        }
        _ = RunUpdateCheckAsync(manual: true);
    }

    private void OnSettingsCheckUpdatesClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _ = RunUpdateCheckAsync(manual: true);
    }
#endif

    private void OnSettingSaved(bool saved)
    {
        if (!saved)
        {
            ReseedNetworkTabState();
            ShowMenuFeedback(VPNRouter.Core.Localization.Strings.AndroidProfileSaveFailed);
            return;
        }
        _settingsApply.MarkDirty();
        UpdateSettingsFooterVisibility();
    }

    private void OnSettingsApplyClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!_settingsApply.CanApply) return;
        if (!AndroidStorage.HasConfirmedTunnel())
        {
            _settingsApply.SavedForNextStart();
            UpdateSettingsFooterVisibility();
            return;
        }

        // A local input can end without ever reaching the service (e.g. cancelled QR).
        // An active download, scanner, consent dialog or preparation still owns it.
        if (MainActivity.Instance is not { } activity || MainActivity.ReadTunnelEvent() is not { } owner ||
            LoadingSubscription || MainActivity.PendingQrScanCallback != null || MainActivity.IsPreparing(owner) ||
            AndroidStorage.BeginSettingsReconnect(owner, _lastInputCommand) is not { } command)
        {
            ShowMenuFeedback(Localization.TunnelError("command-unavailable"));
            return;
        }
        _lastInputCommand = command;
        _settingsApply.Begin(command, owner.Session);
        UpdateSettingsFooterVisibility();
        activity.RequestConnect(command);
    }

    private void UpdateSettingsFooterVisibility()
    {
        var live = AndroidStorage.HasConfirmedTunnel();
        var canApply = live && _settingsApply.CanApply;
        if (_settingsAutoSavedBadge is not null)
        {
            var appears = !_settingsAutoSavedBadge.IsVisible && _settingsApply.Saved;
            _settingsAutoSavedBadge.IsVisible = !canApply;
            if (_settingsSavedText != null)
                _settingsSavedText.Text = _settingsApply.Saved ? Localization.SettingsAutosaved :
                    _settingsApply.CanApply ? Strings.AndroidSettingsNextStart : Strings.AndroidSettingsApplying;
            if (_settingsAutoSavedCheck != null)
            {
                _settingsAutoSavedCheck.IsVisible = _settingsApply.Saved || _settingsApply.CanApply;
                if (appears) _settingsAutoSavedCheck.PlayReveal();
            }
        }
        if (_settingsApplyButton is not null)
            _settingsApplyButton.IsVisible = canApply;
    }

}
