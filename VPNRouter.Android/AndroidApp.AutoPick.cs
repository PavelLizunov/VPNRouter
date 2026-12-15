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
    private enum AutoPickStatus { Idle, Failed, Interrupted, VpnActive }

    private sealed record AutoPickControls(Button Button, ContentControl Radio, TextBlock Title,
        TextBlock Detail, Border Badge, TextBlock Latency);
    private sealed record AutoPickResult(AndroidSubscriptionRefresh.AutoPickSource Source, int LatencyMs,
        AndroidVerifiedNetwork Network);

    private AutoPickControls? _homeAutoPick;
    private AutoPickControls? _subscribeAutoPick;
    private AutoPickStatus _homeAutoPickStatus;
    private AutoPickStatus _subscribeAutoPickStatus;
    private CancellationTokenSource? _autoPickRequest;
    private TaskCompletionSource? _autoPickFinished;
    private bool _autoPickForConnect;
    private bool _autoPickFromHome;
    private (int Checked, int Total) _autoPickProgress;
    private AutoPickResult? _autoPickResult;

    private AutoPickResult? CurrentAutoPickResult()
    {
        if (_autoPickResult is { } result &&
            (result.Source != AndroidStorage.ReadAutoPickSource() || result.Network != MainActivity.ReadAutoPickNetwork())) _autoPickResult = null;
        return _autoPickResult;
    }

    internal static void InvalidateAutoPickNetwork(bool force = false)
    {
        if (Avalonia.Application.Current is not AndroidApp app) return;
        var currentNetwork = MainActivity.ReadAutoPickNetwork();
        if (force || (app._autoPickResult is { } result && result.Network != currentNetwork)) app._autoPickResult = null;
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
        var saved = _homeSources?.AutoPickedServer;
        var selected = _homeSources?.AutoPickSelected == true;
        var running = _autoPickRequest != null && _autoPickFromHome == home;
        var checking = running && _autoPickRequest is { IsCancellationRequested: false };
        var status = home ? _homeAutoPickStatus : _subscribeAutoPickStatus;
        controls.Button.IsEnabled = _autoPickRequest == null || (checking && !_autoPickForConnect);
        controls.Button.Classes.Set("home-picker-selected", selected);
        controls.Button.BorderThickness = new Thickness(selected ? 1 : 0);
        controls.Radio.Content = BuildHomePickerRadio(selected);
        controls.Title.Text = Strings.SmpAutoPick;
        var detail = checking ? Strings.SmpAutoPickProgress(_autoPickProgress.Checked, _autoPickProgress.Total, !_autoPickForConnect)
            : running ? Strings.SmpAutoPickStopping : status switch
        {
            AutoPickStatus.Failed => Strings.SmpAutoPickFailed,
            AutoPickStatus.Interrupted => Strings.SmpAutoPickInterrupted,
            AutoPickStatus.VpnActive => Strings.SmpAutoPickVpnOff,
            _ when saved != null => Strings.SmpAutoPickWinner(ServerDisplayName(saved)),
            _ => selected ? Strings.SmpAutoPickOnConnect : Strings.SmpAutoPickHint,
        };
        controls.Detail.Text = detail;
        controls.Badge.IsVisible = selected && !running && status == AutoPickStatus.Idle && result != null;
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
        RebuildHomeServerList();
        RebuildAggregatedServerList();
    }

    private void CancelAutoPick(bool? home = null)
    {
        if (home == null || (!_autoPickForConnect && _autoPickFromHome == home)) _autoPickRequest?.Cancel();
    }

    private async Task<AndroidVerifiedNetwork?> PickVerifiedServerAsync(bool home, string? connectCommand = null, SubscriptionEntry? feed = null)
    {
        bool forConnect = connectCommand != null;
        if (!forConnect && (_subscriptionConnectCommand != null || !IsAutoPickSurfaceVisible(home))) return null;
        if (_autoPickRequest != null)
        {
            CancelAutoPick(home);
            RefreshAutoPickProgress(home);
            return null;
        }
        if (!CanRunAutoPick())
        {
            SetAutoPickStatus(home, AutoPickStatus.VpnActive);
            return null;
        }

        var source = AndroidStorage.ReadAutoPickSource();
        List<SubscriptionEntry> feeds = feed == null ? AndroidStorage.GetSubscriptions() : [feed];
        var candidates = AndroidSubscriptionRefresh.EnabledFeedExits(feeds)
            .Where(choice => SubscriptionServerPreference.CanAutoSelect(choice.Row))
            .OrderByDescending(choice => forConnect && choice.Feed.Id == source.FeedId &&
                AndroidSubscriptionRefresh.RowIdentity(choice.Row) == source.RowKey).ToArray();
        if (candidates.Length == 0) return null;
        if (MainActivity.ReadTunnelEvent() is not { } command || (forConnect && !command.OwnsCommand(connectCommand)) ||
            MainActivity.ReadAutoPickNetwork() is not { } network)
        {
            SetAutoPickStatus(home, AutoPickStatus.Interrupted);
            return null;
        }
        using var request = new CancellationTokenSource();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _autoPickFinished = finished;
        _autoPickRequest = request;
        _autoPickFromHome = home;
        _autoPickForConnect = forConnect;
        _autoPickProgress = (0, candidates.Length);
        var status = AutoPickStatus.Failed;

        bool StillOwnsChoice() => !request.IsCancellationRequested && (forConnect || IsAutoPickSurfaceVisible(home)) &&
            command == MainActivity.ReadTunnelEvent() && source == AndroidStorage.ReadAutoPickSource();
        bool CanVerifyOnNetwork() => CanRunAutoPick() && network == MainActivity.ReadAutoPickNetwork();
        bool CanContinue() => StillOwnsChoice() && CanVerifyOnNetwork();

        try
        {
            SetAutoPickStatus(home, AutoPickStatus.Idle);
            RefreshAutoPickProgress(home);
            foreach (var candidate in candidates)
            {
                if (!CanContinue()) return null;
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
                attempt.CancelAfter(TimeSpan.FromSeconds(6));
                (bool ok, int latencyMs, string? err) result = default;
                try
                {
                    result = await AndroidFreeConfigDeepVerifier.VerifyForSelectionAsync(candidate.Row, source.DpiMode,
                        CanVerifyOnNetwork, attempt.Token);
                }
                catch (OperationCanceledException) when (!request.IsCancellationRequested) { }
                // A candidate failure reaches this point after its verification session closes.
                catch (AndroidVerificationSession.CandidateStartupException) { }
                _autoPickProgress.Checked++;
                if (result.ok && result.latencyMs > 0 && !attempt.IsCancellationRequested && CanContinue() &&
                    ApplyServerSelection(candidate.Feed, candidate.Row,
                        (result.latencyMs, network, source.DpiMode, source.Revision), CanContinue, connectCommand))
                {
                    status = AutoPickStatus.Idle;
                    global::Android.Util.Log.Info("VpnRouter", $"Auto-select verified a server after {_autoPickProgress.Checked}/{candidates.Length} checks");
                    return network;
                }
                RefreshAutoPickProgress(home);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (System.Exception ex)
        {
            status = AutoPickStatus.Interrupted;
            global::Android.Util.Log.Warn("VpnRouter", $"Server selection verification failed ({ex.GetType().Name})");
        }
        finally
        {
            _autoPickRequest = null;
            _autoPickForConnect = false;
            _autoPickFinished = null;
            finished.SetResult();
            if (status != AutoPickStatus.Idle && !CanContinue())
                status = forConnect && !request.IsCancellationRequested && command == MainActivity.ReadTunnelEvent()
                    ? AutoPickStatus.Interrupted : AutoPickStatus.Idle;
            if (status is AutoPickStatus.Failed or AutoPickStatus.Interrupted)
                global::Android.Util.Log.Info("VpnRouter", $"Auto-select checked {_autoPickProgress.Checked}/{candidates.Length} candidates ({status})");
            SetAutoPickStatus(home, status);
        }
        return null;
    }

    private void RefreshAutoPickProgress(bool home)
    {
        if (_autoPickForConnect) SetSubscriptionConnectProgress(
            Strings.SmpAutoPickProgress(_autoPickProgress.Checked, _autoPickProgress.Total, showCancelHint: false));
        var controls = home ? _homeAutoPick : _subscribeAutoPick;
        if (controls?.Button.IsVisible == true)
            RefreshAutoPickRow(controls, home, visible: true);
    }
}
