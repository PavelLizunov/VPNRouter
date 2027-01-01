using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using UiIcons = VPNRouter.Core.Services.UiIcons;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private bool _lifecycleEventsAttached;
    private readonly AndroidTapGuard _vpnTaps = new();
    private VpnConnectionState _homeHeroState;
    private readonly DateTimeOffset _subscriptionConnectSessionStart = DateTimeOffset.UtcNow;
    private string? _subscriptionConnectCommand;
    private string? _subscriptionConnectProgress;

    private static bool AcceptTap(AndroidTapGuard taps) =>
        taps.TryAccept(global::Android.OS.SystemClock.ElapsedRealtime(), global::Android.Views.ViewConfiguration.DoubleTapTimeout);

    internal async Task<(string? Error, AndroidVerifiedNetwork? VerifiedNetwork)> PrepareSubscriptionConnectAsync(string command)
    {
        var (feed, revision) = AndroidStorage.ReadConnectSubscription();
        if (_autoPickFinished is { } previousScan) await previousScan.Task;
        if (feed == null || !AndroidStorage.IsCurrentUiCommand(command)) return default;

        _subscriptionConnectCommand = command;
        try
        {
            if (AndroidSubscriptionRefresh.ShouldRefreshOnConnect(feed, _subscriptionConnectSessionStart, DateTimeOffset.UtcNow))
            {
                SetSubscriptionConnectProgress(Localization.SmpQrSubscriptionFetching);
                int count = await RefreshStoredSubscriptionAsync(feed, selectingCommand: null, importRevision: revision);
                global::Android.Util.Log.Info("VpnRouter", count > 0
                    ? $"Subscription Connect refreshed {count} server(s)" : "Subscription Connect kept the cached list");
                UpdateConfigSummary();
                RebuildSubsList();
                if (count == 0 && feed.Servers is not { Count: > 0 })
                    return (Strings.AndroidSubscriptionUnavailable, null);
            }

            if (!AndroidStorage.IsCurrentUiCommand(command)) return default;
            var (currentFeed, currentRevision) = AndroidStorage.ReadConnectSubscription();
            if (currentFeed == null || currentFeed.Id != feed.Id || currentFeed.Url != feed.Url || currentRevision != revision)
                return (Localization.TunnelError("config-invalid"), null);
            var sources = AndroidStorage.ReadSimpleHomeSources();
            var (proceed, network) = await sources.VerifyForConnectAsync(
                () => PickVerifiedServerAsync(home: true, connectCommand: command, feed: currentFeed));
            if (proceed) return (null, network);
            return (_homeAutoPickStatus is AutoPickStatus.Interrupted or AutoPickStatus.VpnActive
                ? Strings.SmpAutoPickInterrupted : Strings.SmpAutoPickFailed, null);
        }
        catch (Exception ex) when (ex is UnsupportedSubscriptionChainException or UnsupportedServerOptionException)
        {
            UpdateConfigSummary();
            RebuildSubsList();
            return (ex.Message, null);
        }
        finally
        {
            if (_subscriptionConnectCommand == command)
            {
                _subscriptionConnectCommand = null;
                SetSubscriptionConnectProgress(null);
            }
        }
    }

    private void SetSubscriptionConnectProgress(string? progress)
    {
        _subscriptionConnectProgress = progress;
        RefreshAdvancedAction();
        if (_ctaConnecting == null) return;
        bool canCancel = progress != null;
        _ctaConnecting.Content = canCancel ? $"{progress}  ·  {Strings.SmpCtaCancel}" : Strings.SmpCtaWait;
        _ctaConnecting.IsEnabled = _ctaConnecting.IsHitTestVisible = _ctaConnecting.Focusable = canCancel;
    }

    private void CancelSubscriptionConnect()
    {
        if (_subscriptionConnectCommand is not { } command || !AndroidStorage.IsCurrentUiCommand(command)) return;
        if (!AcceptTap(_vpnTaps)) return;
        CancelAutoPick();
        SetSubscriptionConnectProgress(null);
        MainActivity.Instance?.RequestDisconnect();
    }

    private string? ReserveConnectCommand()
    {
        var command = AndroidStorage.BeginUiCommand();
        if (command == null) ShowMenuFeedback(Localization.TunnelError("command-unavailable"));
        else _lastInputCommand = command;
        return command;
    }

    private async void OnConnectClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var activity = MainActivity.Instance;
        if (activity is null) return;
        if (sender != null && !AcceptTap(_vpnTaps)) return;
        if (MainActivity.IntendedConnected)
        {
            activity.RequestDisconnect();
        }
        else
        {
            if (LoadingSubscription) return;
            var homeEditor = _advShellOverlay?.IsVisible != true && _inputCard?.IsVisible == true;
            if (homeEditor) BindSimpleInput(preserveEdit: true);
            var input = homeEditor ? (_serverInput?.Text ?? string.Empty).Trim() : AndroidStorage.SavedServerInput();
            var edited = homeEditor && AndroidSubscriptionRefresh.HasServerInputEdit(input, AndroidStorage.SavedServerInput());
            if (!edited && AndroidStorage.HasRetiredSelection())
            {
                activity.RequestConnect();
                return;
            }
            if ((edited || !AndroidStorage.HasActiveSubscription()) &&
                AndroidStorage.SubscriptionToRefresh(input) is { } subscriptionUrl)
            {
                if (_serverInputError != null) _serverInputError.IsVisible = false;
                await ConnectSubscriptionAsync(subscriptionUrl);
                return;
            }

            string? command = null;
            if (edited)
            {
                command = ReserveConnectCommand();
                if (command == null || !TrySaveServerInput(command)) return;
            }

            activity.RequestConnect(command, manual: sender != null);
        }
    }

    private void OnIntentChanged(AndroidTunnelEvent owner, bool connected)
    {
        ObserveManualConnectIntent(owner, connected);
        PaintCurrentTunnelState(owner, () =>
        {
            if (MainActivity.IsPreparing(owner)) return;
            if (_settingsApply.Complete(owner, connected) && _settingsApply.Saved)
                ShowMenuFeedback(Strings.AndroidSettingsApplied);
            UpdateSettingsFooterVisibility();
            UpdateConnectionState(connected, owner);
        });
    }

    private static void PaintCurrentTunnelState(AndroidTunnelEvent owner, Action paint, Func<AndroidTunnelEvent?>? read = null)
    {
        void Paint() => owner.PaintIfCurrent(read ?? MainActivity.ReadTunnelEvent, paint);
        if (Dispatcher.UIThread.CheckAccess()) Paint();
        else Dispatcher.UIThread.Post(Paint);
    }

    private void AttachLifecycleEvents()
    {
        if (_lifecycleEventsAttached) return;
        _lifecycleEventsAttached = true;
        MainActivity.ConnectPreparing += owner => PaintCurrentTunnelState(owner, () =>
        {
            if (!MainActivity.IsPreparing(owner)) return;
            CancelAutoPick();
            PaintHomeConnecting();
        });
        MainActivity.IntentChanged += OnIntentChanged;
        MainActivity.ConnectionNoticeReported += OnConnectionNoticeReported;
        MainActivity.StatsReported += OnStatsReported;
    }

    private readonly AndroidTunnelTraffic _traffic = new();
    private string? _lastStatsSubtitle;

    private void OnStatsReported(AndroidTunnelEvent owner, long sampleMs, long down, long up, int connections)
    {
        PaintCurrentTunnelState(owner, () =>
        {
            if (MainActivity.IsActivityPaused || _connectionStartedAt == null || _statusCard == null) return;
            if (_traffic.Measure(owner.Session, sampleMs, down, up) is not { } rate) return;
            var subtitle = $"↓ {HumanRate(rate.Down)}   ↑ {HumanRate(rate.Up)}   · {connections} {Localization.ConnStatsUnit}";
            if (_statusCard.Subtitle != subtitle) _statusCard.Subtitle = subtitle;
            _lastStatsSubtitle = subtitle;
        }, MainActivity.ReadServiceEvent);
    }

    private static readonly string[] RateUnits = { "B", "KB", "MB", "GB" };

    private static string HumanRate(double bytesPerSec)
    {
        double v = bytesPerSec; int i = 0;
        while (v >= 1024 && i < RateUnits.Length - 1) { v /= 1024; i++; }
        return (i >= 2 ? v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                       : v.ToString("0", System.Globalization.CultureInfo.InvariantCulture)) + " " + RateUnits[i] + "/s";
    }

    private void UpdateConnectionState(bool connected)
    {
        if (MainActivity.ReadTunnelEvent() is { } owner)
            PaintCurrentTunnelState(owner, () =>
            {
                if (MainActivity.IsPreparing(owner) || AndroidStorage.ResolveVpnState().State == VpnConnectionState.Connecting)
                    PaintHomeConnecting();
                else
                    UpdateConnectionState(owner.StateEvent == null ? connected : owner.Session != null &&
                        VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasLiveTunnel(), owner);
            });
    }

    private void PaintHomeConnecting()
    {
        _homeHeroState = VpnConnectionState.Connecting;
        ClearConnectionNotice();
        if (_connectionTip != null) _connectionTip.IsVisible = false;
        if (_statusCard != null)
        {
            _statusCard.IsOn = false;
            _statusCard.IsOff = false;
            _statusCard.IsWarn = true;
        }
        if (_ctaConnect != null) _ctaConnect.IsVisible = false;
        if (_ctaConnecting != null) _ctaConnecting.IsVisible = true;
        if (_ctaDisconnect != null) _ctaDisconnect.IsVisible = false;
        SetVpnChipState(ChipState.Connecting);
        UpdateZapretChipFromState();
        RefreshHomeHero();
        ApplyAdvancedFooterConnectionState(false);
    }

    private void RefreshHomeHero()
    {
        if (_statusCard == null) return;
        var (title, subtitle) = AndroidSimpleHomeState.Hero(_homeHeroState, _inputCard?.IsVisible != true,
            _connectionNotice is { ConsentCancelled: false }, _lastFormattedUptimeTitle, _lastStatsSubtitle,
            _homeSources?.DisabledSubscriptionCount ?? 0);
        _statusCard.Title = title;
        _statusCard.Subtitle = subtitle;
        if (_homeVpnBadge != null)
            Avalonia.Automation.AutomationProperties.SetName(_homeVpnBadge, $"VPN · {title}");
    }

    private static bool IsDisconnecting => AndroidStorage.ResolveVpnState().State == VpnConnectionState.Disconnecting;

    private void UpdateConnectionState(bool connected, AndroidTunnelEvent owner)
    {
        RefreshAndroidSuperStrictStatus();
        if (_statusCard is null) return;
        bool sessionChanged = _traffic.SetSession(owner.Session);
        if (sessionChanged)
        {
            _lastStatsSubtitle = null;
            _lastFormattedUptimeTitle = null;
        }

        if (connected)
        {
            _homeHeroState = VpnConnectionState.Connected;
            _statusCard.IsOn = true;
            _statusCard.IsWarn = false;
            _statusCard.IsOff = false;
            if (_ctaConnect is not null) _ctaConnect.IsVisible = false;
            if (_ctaConnecting is not null) _ctaConnecting.IsVisible = false;
            if (_ctaDisconnect is not null) _ctaDisconnect.IsVisible = true;
            SetVpnChipState(ChipState.On);

            if (sessionChanged || _connectionStartedAt == null)
            {
                _connectionStartedAt = DateTime.UtcNow;
                _firstProbePending = true;
                _lastHealthProbeAt = DateTime.MinValue;
                _lastHealthOk = false;
            }
            ClearConnectionNotice();
            StartDiagnosticsTimer();
            ApplyHealthCheckDisplay();

        }
        else
        {
            bool disconnecting = IsDisconnecting;
            _homeHeroState = disconnecting ? VpnConnectionState.Disconnecting : VpnConnectionState.Disconnected;
            _statusCard.IsOn = false;
            _statusCard.IsWarn = disconnecting;
            _statusCard.IsOff = !disconnecting;
            if (_connectionNotice?.AppliesTo(owner, _homeHeroState) == false)
                ClearConnectionNotice();
            if (_ctaConnecting is not null) _ctaConnecting.IsVisible = false;
            if (_ctaDisconnect is not null) _ctaDisconnect.IsVisible = false;
            SetVpnChipState(disconnecting ? ChipState.Connecting : ChipState.Off);

            _connectionStartedAt = null;
            if (_statusHealthCheck is not null) _statusHealthCheck.IsVisible = false;
            StopDiagnosticsTimer();
        }
        UpdateZapretChipFromState();
        UpdateConfigSummary();
        if (connected && owner == MainActivity.ReadServiceEvent() && AndroidStorage.FinishServerSwitch(owner.Command))
        {
            RefreshConfigModeUiFromStorage(preserveInputEdit: true);
            ReloadServerListFromStorage();
            ScheduleAggregatedServerListRebuild();
        }

        ApplyAdvancedFooterConnectionState(connected);
    }

    private void SetVpnChipState(ChipState state, bool force = false)
    {
        if (_vpnChip is null) return;
        if (_vpnChipState == state && !force) return;
        _vpnChipState = state;

        var prevVpnCts = _vpnPulseCts;
        _vpnPulseCts = null;
        try { prevVpnCts?.Cancel(); } catch { }
        prevVpnCts?.Dispose();
        _vpnChip.Opacity = 1.0;

        string bgKey, fgKey, dotKey;
        switch (state)
        {
            case ChipState.On:
                bgKey = "SuccessBgBrush";
                fgKey = "SuccessFgBrush";
                dotKey = "SuccessSolidBrush";
                break;
            case ChipState.Connecting:
                bgKey = "WarningBgBrush";
                fgKey = "WarningFgBrush";
                dotKey = "WarningSolidBrush";
                _vpnPulseCts = StartChipPulse(_homeVpnDot is { } dot ? dot : _vpnChip);
                break;
            default:
                bgKey = "SurfaceSunkenBrush";
                fgKey = "TextMutedBrush";
                dotKey = "TextMutedBrush";
                break;
        }
        if (_homeVpnDot is { } indicator)
        {
            indicator.Opacity = 1;
            indicator.BindToken(Avalonia.Controls.Shapes.Shape.FillProperty, dotKey);
        }
        _homeVpnBadge?.BindToken(Border.BackgroundProperty, bgKey);
        _vpnChip.BindToken(TextBlock.ForegroundProperty, fgKey);
        if (_advVpnChip is not null)
        {
            _advVpnChip.Opacity = 1.0;
            _advVpnChip.BindToken(TextBlock.BackgroundProperty, bgKey);
            _advVpnChip.BindToken(TextBlock.ForegroundProperty, fgKey);
        }
    }

    private void SetZapretChipState(ChipState state, bool force = false)
    {
        if (_zapretChip is null) return;
        if (_zapretChipState == state && !force) return;
        _zapretChipState = state;

        var prevZapretCts = _zapretPulseCts;
        _zapretPulseCts = null;
        try { prevZapretCts?.Cancel(); } catch { }
        prevZapretCts?.Dispose();
        _zapretChip.Opacity = 1.0;

        string bgKey, fgKey;
        switch (state)
        {
            case ChipState.On:
                bgKey = "SuccessBgBrush";
                fgKey = "SuccessFgBrush";
                break;
            case ChipState.Connecting:
                bgKey = "WarningBgBrush";
                fgKey = "WarningFgBrush";
                _zapretPulseCts = StartChipPulse(_zapretChip);
                break;
            default:
                bgKey = "SurfaceSunkenBrush";
                fgKey = "TextMutedBrush";
                break;
        }
        _zapretChip.BindToken(TextBlock.BackgroundProperty, bgKey);
        _zapretChip.BindToken(TextBlock.ForegroundProperty, fgKey);
        if (_advZapretChip is not null)
        {
            _advZapretChip.Opacity = 1.0;
            _advZapretChip.BindToken(TextBlock.BackgroundProperty, bgKey);
            _advZapretChip.BindToken(TextBlock.ForegroundProperty, fgKey);
        }
    }

    private void UpdateZapretChipFromState()
    {
        var mode = AndroidStorage.GetDpiBypassMode();
        if (string.IsNullOrEmpty(mode) || string.Equals(mode, "off",
            System.StringComparison.OrdinalIgnoreCase))
        {
            SetZapretChipState(ChipState.Off);
            return;
        }

        switch (_vpnChipState)
        {
            case ChipState.Connecting:
                SetZapretChipState(ChipState.Connecting);
                break;
            case ChipState.On:
                SetZapretChipState(ChipState.On);
                break;
            default:
                SetZapretChipState(ChipState.Off);
                break;
        }
    }

    private System.Threading.CancellationTokenSource StartChipPulse(Visual target)
    {
        var cts = new System.Threading.CancellationTokenSource();
        if (!UiMotion.Enabled) return cts;
        var anim = new Avalonia.Animation.Animation
        {
            Duration = System.TimeSpan.FromMilliseconds(1200),
            // about 43 s, then the chip stands still even if the state never leaves "connecting"
            IterationCount = new Avalonia.Animation.IterationCount(36),
            PlaybackDirection = Avalonia.Animation.PlaybackDirection.Alternate,
            Easing = new Avalonia.Animation.Easings.QuadraticEaseInOut(),
            Children =
            {
                new Avalonia.Animation.KeyFrame
                {
                    Cue = new Avalonia.Animation.Cue(0d),
                    Setters = { new Avalonia.Styling.Setter(Visual.OpacityProperty, 1.0) },
                },
                new Avalonia.Animation.KeyFrame
                {
                    Cue = new Avalonia.Animation.Cue(1d),
                    Setters = { new Avalonia.Styling.Setter(Visual.OpacityProperty, 0.55) },
                },
            },
        };
        _ = anim.RunAsync(target, cts.Token);
        return cts;
    }

    private void ClearConnectionNotice()
    {
        if (_connectionNotice == null) return;
        _connectionNotice = null;
        RenderConnectionNotice();
    }

    private void OnConnectionNoticeReported(AndroidConnectionNotice notice)
    {
        PaintCurrentTunnelState(notice.Owner, () =>
        {
            if (!notice.AppliesTo(notice.Owner, _homeHeroState) || string.IsNullOrWhiteSpace(notice.Message)) return;
            _connectionNotice = notice;
            RenderConnectionNotice();
        });
    }

    private void StartDiagnosticsTimer()
    {
        if (_diagnosticsTimer is not null && _diagnosticsTimer.IsEnabled) return;
        _diagnosticsTimer ??= new DispatcherTimer(
            TimeSpan.FromSeconds(1),
            DispatcherPriority.Background,
            (_, _) => OnDiagnosticsTick());
        _diagnosticsTimer.Start();
        OnDiagnosticsTick();
    }

    private void StopDiagnosticsTimer()
    {
        if (_diagnosticsTimer is null) return;
        _diagnosticsTimer.Stop();
        if (_statusHealthCheck is not null) _statusHealthCheck.IsVisible = false;
    }

    private void OnDiagnosticsTick()
    {
        if (MainActivity.IsActivityPaused) return;

        try
        {
            if (_connectionStartedAt is DateTime startUtc)
            {
                var elapsed = DateTime.UtcNow - startUtc;
                var uptimeTitle = string.Format(
                    Localization.SimpleStatusTitleOnWithUptime,
                    FormatUptime(elapsed));
                if (!string.Equals(uptimeTitle, _lastFormattedUptimeTitle, System.StringComparison.Ordinal))
                {
                    _lastFormattedUptimeTitle = uptimeTitle;
                    RefreshHomeHero();
                    if (_advFooterStatusText is not null
                        && _advShellOverlay is not null
                        && _advShellOverlay.IsVisible)
                    {
                        _advFooterStatusText.Text = uptimeTitle;
                    }
                }
            }
            else
            {
                _lastFormattedUptimeTitle = null;
            }

            if (_connectionStartedAt is not null)
            {
                var sinceLastProbe = DateTime.UtcNow - _lastHealthProbeAt;
                var connectedFor = DateTime.UtcNow - _connectionStartedAt.Value;
                var dueForProbe = _lastHealthProbeAt == DateTime.MinValue
                    ? connectedFor >= HealthProbeInterval
                    : sinceLastProbe >= HealthProbeInterval;
                if (dueForProbe) RunHealthProbe();
                ApplyHealthCheckDisplay();
            }
        }
        catch
        {
        }
    }

    private void RunHealthProbe()
    {
        _lastHealthProbeAt = DateTime.UtcNow;
        _lastHealthOk = VPNRouter.Core.Platform.Android.AndroidSingBoxRuntime.HasRecentTunnelStatus();
        _firstProbePending = false;
    }

    private int _lastHealthDisplayKind;
    private TextBlock? _lastHealthDisplayTarget;
    private string? _lastHealthOkRawFormat;
    private string? _lastHealthOkStrippedFormat;

    private void ApplyHealthCheckDisplay()
    {
        if (_statusHealthCheck is null) return;
        if (_connectionStartedAt is null)
        {
            _statusHealthCheck.IsVisible = false;
            _lastHealthDisplayKind = 0;
            return;
        }
        _statusHealthCheck.IsVisible = true;
        var targetChanged = !ReferenceEquals(_lastHealthDisplayTarget, _statusHealthCheck);

        if (_firstProbePending && _lastHealthProbeAt == DateTime.MinValue)
        {
            _statusHealthCheck.Text = Localization.DiagHealthCheckPending;
            if (targetChanged || _lastHealthDisplayKind != 1)
            {
                _lastHealthDisplayTarget = _statusHealthCheck;
                _lastHealthDisplayKind = 1;
                _statusHealthCheck.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");
                SetStatusIcon(_statusHealthIcon, null);
            }
            return;
        }

        if (_lastHealthOk)
        {
            var rawFormat = Localization.DiagHealthCheckOk;
            if (!ReferenceEquals(_lastHealthOkRawFormat, rawFormat))
            {
                _lastHealthOkRawFormat = rawFormat;
                _lastHealthOkStrippedFormat = UiIcons.StripSymbols(rawFormat);
            }
            var ago = (int)Math.Max(0, (DateTime.UtcNow - _lastHealthProbeAt).TotalSeconds);
            _statusHealthCheck.Text = string.Format(_lastHealthOkStrippedFormat ?? rawFormat, ago);
            if (targetChanged || _lastHealthDisplayKind != 2)
            {
                _lastHealthDisplayTarget = _statusHealthCheck;
                _lastHealthDisplayKind = 2;
                _statusHealthCheck.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");
                SetStatusIcon(_statusHealthIcon, UiIcons.CircleCheck);
            }
        }
        else
        {
            _statusHealthCheck.Text = Localization.DiagHealthCheckStale;
            if (targetChanged || _lastHealthDisplayKind != 3)
            {
                _lastHealthDisplayTarget = _statusHealthCheck;
                _lastHealthDisplayKind = 3;
                _statusHealthCheck.BindToken(TextBlock.ForegroundProperty, "WarningFgBrush");
                SetStatusIcon(_statusHealthIcon, UiIcons.CircleAlert);
            }
        }
    }

    private void RenderConnectionNotice()
    {
        var notice = _connectionNotice;
        if (_statusCard != null) _statusCard.IsError = notice is { ConsentCancelled: false };
        RefreshHomeHero();
        Render(_homeNoticeHost);
        Render(_advancedNoticeHost);

        void Render(Border? host)
        {
            if (host == null) return;
            if (notice == null)
            {
                host.IsVisible = false;
                host.Child = null;
                return;
            }
            var message = HomeText(notice.Text, 11, notice.ConsentCancelled ? "TextPrimaryBrush" : "DangerFgBrush");
            AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
            var scroll = new ScrollViewer
            {
                Content = message,
                MaxHeight = 96,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            AttachTouchScrolling(scroll);
            var dismiss = HomeButton(IconContent(UiIcons.X, 18)
                .BindToken(VPNRouter.UI.Controls.IconView.ForegroundProperty, "TextSecondaryBrush"));
            dismiss.Width = 48;
            dismiss.HorizontalContentAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetName(dismiss, Strings.AndroidHomeKeepOff);
            dismiss.Click += (_, _) =>
            {
                if (ReferenceEquals(_connectionNotice, notice)) ClearConnectionNotice();
            };
            Grid.SetColumn(dismiss, 1);
            host.Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 4,
                Children = { scroll, dismiss },
            };
            host.IsVisible = true;
        }
    }

    private static string FormatUptime(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        if (elapsed.TotalHours >= 1)
        {
            return string.Format("{0}:{1:D2}:{2:D2}",
                (int)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds);
        }
        return string.Format("{0}:{1:D2}", elapsed.Minutes, elapsed.Seconds);
    }
}
