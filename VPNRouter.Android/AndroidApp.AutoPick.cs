using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.UI.Controls;
using Button = Avalonia.Controls.Button;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private enum AutoPickStatus { Idle, Failed, BudgetReached, VpnActive }

    private sealed record AutoPickControls(Button Button, ContentControl Radio, TextBlock Title,
        TextBlock Detail, Border Badge, TextBlock Latency);
    private sealed record AutoPickResult(AndroidSubscriptionRefresh.AutoPickSource Source, VlessServerEntry Row, int LatencyMs,
        (long Handle, long Generation) Network);

    private AutoPickControls? _homeAutoPick;
    private AutoPickControls? _subscribeAutoPick;
    private AutoPickStatus _homeAutoPickStatus;
    private AutoPickStatus _subscribeAutoPickStatus;
    private CancellationTokenSource? _autoPickRequest;
    private bool _autoPickFromHome;
    private AutoPickResult? _autoPickResult;

    private AutoPickResult? CurrentAutoPickResult()
    {
        if (_autoPickResult is { } result &&
            (result.Source != AndroidStorage.ReadAutoPickSource() || result.Network != MainActivity.ReadAutoPickNetwork())) _autoPickResult = null;
        return _autoPickResult;
    }

    internal static void InvalidateAutoPickNetwork()
    {
        if (Avalonia.Application.Current is not AndroidApp app) return;
        var currentNetwork = MainActivity.ReadAutoPickNetwork();
        if (app._autoPickResult is { } result && result.Network != currentNetwork) app._autoPickResult = null;
        if (app._homeAutoPick is { } home) app.RefreshAutoPickRow(home, home: true, visible: home.Button.IsVisible);
        if (app._subscribeAutoPick is { } subscribe)
            app.RefreshAutoPickRow(subscribe, home: false, visible: subscribe.Button.IsVisible);
    }

    private AutoPickControls BuildAutoPickRow(bool home)
    {
        var radio = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        var icon = new Grid
        {
            Width = UiScale.Ic(24),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new IconView(UiIcons.Zap, UiScale.Ic(18)).BindToken(IconView.ForegroundProperty, "AccentFgBrush") },
        };
        var title = PickerText(Strings.SmpAutoPick, 10, "TextPrimaryBrush", strong: true);
        var detail = HomeText(Strings.SmpAutoPickHint, 9, "TextMutedBrush");
        AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Polite);
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, detail } };
        var latency = PickerText(string.Empty, 8, "PillFastFgBrush", strong: true);
        latency.FontFamily = new FontFamily("monospace");
        var badge = new Border
        {
            Child = latency, Padding = new Thickness(7, 2), VerticalAlignment = VerticalAlignment.Center,
        }.BindToken(Border.BackgroundProperty, "SuccessBgBrush").BindToken(Border.CornerRadiusProperty, "RadiusPill");
        Grid.SetColumn(icon, 1);
        Grid.SetColumn(label, 2);
        Grid.SetColumn(badge, 3);
        var button = HomeButton(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            ColumnSpacing = 6,
            Children = { radio, icon, label, badge },
        }, home ? "AccentBgSubtleBrush" : null);
        button.Classes.Add("home-row");
        button.Classes.Add("home-auto-pick");
        button.MinHeight = home ? 48 : HomePickerTouchTarget;
        button.Padding = new Thickness(8, 5);
        button.IsVisible = false;
        button.BindToken(Button.CornerRadiusProperty, "RadiusMd");
        button.BindToken(Button.BorderBrushProperty, "AccentBorderBrush");
        button.Click += async (_, _) => await PickVerifiedServerAsync(home);
        return new(button, radio, title, detail, badge, latency);
    }

    private void RefreshAutoPickRow(AutoPickControls? controls, bool home, bool visible)
    {
        if (controls == null) return;
        controls.Button.IsVisible = visible;
        if (!visible) return;
        var result = CurrentAutoPickResult();
        var checking = _autoPickRequest is { IsCancellationRequested: false } && _autoPickFromHome == home;
        var status = home ? _homeAutoPickStatus : _subscribeAutoPickStatus;
        controls.Button.IsEnabled = _autoPickRequest == null;
        controls.Button.Classes.Set("home-picker-selected", result != null);
        controls.Button.BorderThickness = new Thickness(result == null ? 0 : 1);
        controls.Radio.Content = BuildHomePickerRadio(result != null);
        controls.Title.Text = Strings.SmpAutoPick;
        var detail = checking ? Strings.SmpAutoPickChecking : status switch
        {
            AutoPickStatus.Failed => Strings.SmpAutoPickFailed,
            AutoPickStatus.BudgetReached => Strings.SmpAutoPickBudgetReached,
            AutoPickStatus.VpnActive => Strings.SmpAutoPickVpnOff,
            _ => result is { } verified ? Strings.SmpAutoPickWinner(ServerDisplayName(verified.Row)) : Strings.SmpAutoPickHint,
        };
        controls.Detail.Text = detail;
        controls.Badge.IsVisible = !checking && status == AutoPickStatus.Idle && result != null;
        controls.Latency.Text = result is { } measured ? Strings.SmpAutoPickLatency(measured.LatencyMs) : string.Empty;
        AutomationProperties.SetName(controls.Button, $"{Strings.SmpAutoPick}. {detail}");
    }

    private static bool CanRunAutoPick() => !MainActivity.IntendedConnected &&
        AndroidStorage.ResolveVpnState().State is not (VpnConnectionState.Connecting or VpnConnectionState.Connected or VpnConnectionState.Disconnecting) &&
        !MainActivity.IsVpnTransportActive(global::Android.App.Application.Context);

    private bool IsAutoPickSurfaceVisible(bool home) => home
        ? _homeAutoPick?.Button.IsVisible == true && _advShellOverlay is not { IsVisible: true }
        : _advShellOverlay is { IsVisible: true } && _advShellSelectedTab == AdvancedTab.Subscribe;

    private void SetAutoPickStatus(bool home, AutoPickStatus status)
    {
        if (home) _homeAutoPickStatus = status;
        else _subscribeAutoPickStatus = status;
        RebuildHomeServerGroups();
        RebuildAggregatedServerList();
    }

    private void CancelAutoPick(bool? home = null)
    {
        if (home == null || _autoPickFromHome == home) _autoPickRequest?.Cancel();
    }

    private async Task PickVerifiedServerAsync(bool home)
    {
        if (_autoPickRequest != null || !IsAutoPickSurfaceVisible(home)) return;
        if (!CanRunAutoPick())
        {
            SetAutoPickStatus(home, AutoPickStatus.VpnActive);
            return;
        }

        var source = AndroidStorage.ReadAutoPickSource();
        var candidates = AndroidSubscriptionRefresh.EnabledFeedExits(AndroidStorage.GetSubscriptions())
            .Where(choice => SubscriptionServerPreference.CanAutoSelect(choice.Row)).ToArray();
        if (candidates.Length == 0) return;
        var command = MainActivity.ReadTunnelEvent();
        if (command == null || MainActivity.ReadAutoPickNetwork() is not { } network)
        {
            SetAutoPickStatus(home, AutoPickStatus.Failed);
            return;
        }
        using var request = new CancellationTokenSource();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        _autoPickRequest = request;
        _autoPickFromHome = home;
        SetAutoPickStatus(home, AutoPickStatus.Idle);
        var status = AutoPickStatus.Failed;
        int checkedCandidates = 0;

        bool StillOwnsChoice() => !request.IsCancellationRequested && IsAutoPickSurfaceVisible(home) &&
            command == MainActivity.ReadTunnelEvent() && source == AndroidStorage.ReadAutoPickSource();
        bool CanVerifyOnNetwork() => CanRunAutoPick() && network == MainActivity.ReadAutoPickNetwork();
        bool CanContinue() => StillOwnsChoice() && CanVerifyOnNetwork();

        try
        {
            foreach (var candidate in candidates)
            {
                if (!CanContinue()) return;
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                attempt.CancelAfter(TimeSpan.FromSeconds(6));
                (bool ok, int latencyMs, string? err) result;
                try
                {
                    result = await AndroidFreeConfigDeepVerifier.VerifyForSelectionAsync(candidate.Row, source.DpiMode,
                        CanVerifyOnNetwork, attempt.Token);
                }
                catch (OperationCanceledException) when (!deadline.IsCancellationRequested)
                {
                    checkedCandidates++;
                    continue;
                }
                checkedCandidates++;
                if (result.ok && result.latencyMs > 0 && !deadline.IsCancellationRequested && CanContinue() &&
                    ApplyServerSelection(candidate.Feed, candidate.Row,
                        (result.latencyMs, network, source.DpiMode, source.Revision), CanContinue))
                {
                    status = AutoPickStatus.Idle;
                    return;
                }
                if (deadline.IsCancellationRequested) return;
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        catch (System.Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter", $"Server selection verification failed ({ex.GetType().Name})");
        }
        finally
        {
            _autoPickRequest = null;
            if (status != AutoPickStatus.Idle && (!StillOwnsChoice() || network != MainActivity.ReadAutoPickNetwork()))
                status = AutoPickStatus.Idle;
            if (status == AutoPickStatus.Failed && deadline.IsCancellationRequested && checkedCandidates < candidates.Length)
                status = AutoPickStatus.BudgetReached;
            if (status is AutoPickStatus.Failed or AutoPickStatus.BudgetReached)
                global::Android.Util.Log.Info("VpnRouter", $"Auto-select checked {checkedCandidates}/{candidates.Length} candidates ({status})");
            SetAutoPickStatus(home, status);
        }
    }
}
