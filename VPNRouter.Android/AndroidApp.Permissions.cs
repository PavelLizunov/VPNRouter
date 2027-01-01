using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using VPNRouter.Core.Services;
using Avalonia.Threading;
using VPNRouter.Core.Platform.Android;
using Strings = VPNRouter.Core.Localization.Strings;
using UiIcons = VPNRouter.Core.Services.UiIcons;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    internal static void RefreshHomeAutostartOnResume() => Dispatcher.UIThread.Post(() =>
    {
        var app = Avalonia.Application.Current as AndroidApp;
        app?.RefreshHomeAutostartStatus();
#if !VPNROUTER_PLAY
        app?.RecheckUpdateAccess();
#endif
    });

    private void RefreshHomeAutostartStatus()
    {
        RefreshAndroidSuperStrictStatus();
        UpdateBatteryOptimizationStatus();
        UpdateConnectionTip();
        if (_autostartCardSubText == null) return;
        var sdk = (int)global::Android.OS.Build.VERSION.SdkInt;
        _autostartCardSubText.Text = AndroidSimpleHomeState.Autostart(sdk,
            AndroidSingBoxRuntime.GetAlwaysOnStatus, ReadLegacyAlwaysOnSetting) switch
        {
            AndroidAutostartStatus.Configured => Strings.AndroidHomeAutostartConfigured,
            AndroidAutostartStatus.NotConfigured => Strings.AndroidHomeAutostartMissing,
            AndroidAutostartStatus.Unsupported => Strings.AndroidHomeAutostartUnsupported,
            _ => Strings.AndroidHomeAutostartUnknown,
        };
    }

    private static bool? ReadLegacyAlwaysOnSetting()
    {
        // Android 12 and later protect this setting from ordinary applications.
        var activity = MainActivity.Instance;
        if (activity?.ContentResolver is not { } resolver) return null;
        try
        {
            var package = global::Android.Provider.Settings.Secure.GetString(resolver, "always_on_vpn_app");
            return string.Equals(package, activity.PackageName, StringComparison.Ordinal);
        }
        catch (Java.Lang.RuntimeException)
        {
            return null;
        }
    }

    private void OnReliabilityAlwaysOnClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var activity = MainActivity.Instance;
            if (activity is null) return;
            var intent = new global::Android.Content.Intent(
                global::Android.Provider.Settings.ActionVpnSettings);
            intent.AddFlags(global::Android.Content.ActivityFlags.NewTask);
            activity.StartActivity(intent);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Open VPN settings failed ({ex.GetType().Name})");
            ShowMenuFeedback(Strings.AndroidSettingsUnavailable);
        }
    }

    private void OnReliabilityBatteryClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var activity = MainActivity.Instance;
            if (activity is null) return;
            if (IsIgnoringBatteryOptimizations(activity))
            {
                var intent = new global::Android.Content.Intent(
                    global::Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings);
                intent.AddFlags(global::Android.Content.ActivityFlags.NewTask);
                activity.StartActivity(intent);
            }
            else
            {
                RequestBatteryOptimizationExemption(activity);
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Open battery settings failed ({ex.GetType().Name})");
            ShowMenuFeedback(Strings.AndroidSettingsUnavailable);
        }
    }

    private static void RequestBatteryOptimizationExemption(global::Android.App.Activity activity)
    {
        var intent = new global::Android.Content.Intent(
            global::Android.Provider.Settings.ActionRequestIgnoreBatteryOptimizations);
        intent.SetData(global::Android.Net.Uri.Parse($"package:{activity.PackageName}"));
        intent.AddFlags(global::Android.Content.ActivityFlags.NewTask);
        activity.StartActivity(intent);
    }

    private readonly AndroidHomeTips _tips = new();
    private Border? _connectionTip;
    private Control? _manageNotifications;
    private AndroidHomeTip _displayedTip;
    private string? _displayedTipSession;
    private string? _tipLanguage;

    private Control BuildConnectionTip()
    {
        _connectionTip = HomeCard(new StackPanel(), "SurfaceBaseBrush");
        _displayedTip = AndroidHomeTip.None;
        _connectionTip.IsVisible = false;
        return _connectionTip;
    }

    private void UpdateConnectionTip()
    {
        if (_connectionTip == null || MainActivity.Instance is not { } activity) return;
        try
        {
            bool notifications = activity.NeedsNotificationPermission();
            if (_manageNotifications != null) _manageNotifications.IsVisible = notifications;
            var session = _homeHeroState == VpnConnectionState.Connected && AndroidStorage.HasConfirmedTunnel()
                ? MainActivity.ReadTunnelEvent()?.Session : null;
            _tips.Update(session, notifications && !AndroidStorage.GetPostNotifPromptShown(),
                session != null && OperatingSystem.IsAndroidVersionAtLeast(24) &&
                    !AndroidStorage.GetAlwaysOnPromptShown() && !AndroidSingBoxRuntime.IsOsLockdownVerified(),
                session != null && !AndroidStorage.GetBatteryOptPromptShown() && !IsIgnoringBatteryOptimizations(activity));
            var offer = _tips.Current;
            _connectionTip.IsVisible = offer != AndroidHomeTip.None;
            if (offer == AndroidHomeTip.None || (_displayedTip == offer && _displayedTipSession == session &&
                _tipLanguage == Strings.Lang)) return;
            var (heading, body, label) = offer switch
            {
                AndroidHomeTip.Notifications => (Strings.AndroidNotificationTitle, Strings.AndroidNotificationBody,
                    Strings.AndroidNotificationAction),
                AndroidHomeTip.AlwaysOn => (Strings.AndroidHomeLockdownTitle, Strings.AndroidHomeLockdownBody,
                    Strings.AndroidHomeLockdownAction),
                _ => (Strings.ReliabilityBatteryOptTitle, Strings.ReliabilityBatteryOptHint,
                    Strings.ReliabilityBatteryOptButtonGrant),
            };

            var action = HomeButton(HomeText(label, 11, "AccentFgBrush", true), "AccentBgMutedBrush");
            var close = HomeButton(HomeText(Strings.AndroidHomeKeepOff, 11, "TextSecondaryBrush"));
            AutomationProperties.SetName(action, label);
            AutomationProperties.SetName(close, Strings.AndroidHomeKeepOff);
            action.Click += (_, _) => RespondToConnectionTip(session, offer, true);
            close.Click += (_, _) => RespondToConnectionTip(session, offer, false);
            _connectionTip.Child = new StackPanel
            {
                Spacing = 6, Margin = new Thickness(14, 12),
                Children =
                {
                    HomeText(heading, 12, "TextPrimaryBrush", true),
                    HomeText(body, 11, "TextSecondaryBrush"),
                    AndroidActionLayout.Wrap(4, default, action, close),
                },
            };
            _displayedTip = offer;
            _displayedTipSession = session;
            _tipLanguage = Strings.Lang;
        }
        catch (Exception) { _connectionTip.IsVisible = false; }
    }

    private void RespondToConnectionTip(string? session, AndroidHomeTip offer, bool accepted)
    {
        if (_connectionTip?.IsEffectivelyVisible != true || MainActivity.Instance is not { } activity ||
            MainActivity.IsActivityPaused || session == null || session != MainActivity.ReadTunnelEvent()?.Session ||
            !AndroidStorage.HasConfirmedTunnel() || !_tips.Dismiss(session, offer)) return;

        _connectionTip.IsVisible = false;
        try
        {
            switch (offer)
            {
                case AndroidHomeTip.Notifications:
                    if (accepted) activity.RequestStatusNotifications();
                    AndroidStorage.SetPostNotifPromptShown(true);
                    break;
                case AndroidHomeTip.Battery:
                    if (accepted) OnReliabilityBatteryClicked(this, null!);
                    AndroidStorage.SetBatteryOptPromptShown(true);
                    break;
                case AndroidHomeTip.AlwaysOn:
                    if (accepted) OnReliabilityAlwaysOnClicked(this, null!);
                    AndroidStorage.SetAlwaysOnPromptShown(true);
                    break;
            }
        }
        catch (Exception) { ShowMenuFeedback(Strings.AndroidSettingsUnavailable); }
    }

    private Control BuildNotificationSettings()
    {
        var control = HomeButton(HomeText(Strings.AndroidNotificationManage, 11, "AccentFgBrush", true),
            "AccentBgMutedBrush");
        AutomationProperties.SetName(control, Strings.AndroidNotificationManage);
        control.IsVisible = MainActivity.Instance?.NeedsNotificationPermission() == true;
        control.Click += (_, _) =>
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(33) || MainActivity.Instance is not { } activity) return;
            try
            {
                var intent = new global::Android.Content.Intent(global::Android.Provider.Settings.ActionAppNotificationSettings);
                intent.PutExtra(global::Android.Provider.Settings.ExtraAppPackage, activity.PackageName);
                activity.StartActivity(intent);
            }
            catch (Exception) { ShowMenuFeedback(Strings.AndroidSettingsUnavailable); }
        };
        return _manageNotifications = control;
    }

    private void OnReliabilityAutoReconnectChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_settingsLoading || _reliabilityAutoReconnect is null) return;
        AndroidStorage.SetAutoReconnectOnNetworkChange(
            _reliabilityAutoReconnect.IsChecked == true);
    }

    private void OnExternalControlChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_settingsLoading || _externalControlToggle is null) return;
        var requested = _externalControlToggle.IsChecked == true;
        if (_externalControl.TrySave(requested)) return;
        _settingsLoading = true;
        try { _externalControlToggle.IsChecked = _externalControl.Confirmed; }
        finally { _settingsLoading = false; }
        ShowMenuFeedback(VPNRouter.Core.Localization.Strings.AndroidProfileSaveFailed);
    }

    private void UpdateBatteryOptimizationStatus()
    {
        var activity = MainActivity.Instance;
        if (activity is null) return;
        bool isExempt = IsIgnoringBatteryOptimizations(activity);

        if (_reliabilityBatteryStatusLabel is not null)
        {
            _reliabilityBatteryStatusLabel.Text = isExempt
                ? Localization.ReliabilityBatteryOptStatusExempt
                : Localization.ReliabilityBatteryOptStatusOptimized;
            _reliabilityBatteryStatusLabel.Foreground = GetBrush(
                isExempt ? "SuccessFgBrush" : "WarningFgBrush");
            SetStatusIcon(_reliabilityBatteryStatusIcon,
                isExempt ? UiIcons.CircleCheck : UiIcons.CircleAlert);
        }
        if (_reliabilityBatteryButton is not null)
        {
            _reliabilityBatteryButton.Content = isExempt
                ? Localization.ReliabilityBatteryOptButtonOpen
                : Localization.ReliabilityBatteryOptButtonGrant;
        }
    }

    private static bool IsIgnoringBatteryOptimizations(global::Android.App.Activity activity)
    {
        try
        {
            var pm = (global::Android.OS.PowerManager?)activity.GetSystemService(
                global::Android.Content.Context.PowerService);
            if (pm is null) return false;
            return pm.IsIgnoringBatteryOptimizations(activity.PackageName ?? "");
        }
        catch
        {
            return false;
        }
    }
}
