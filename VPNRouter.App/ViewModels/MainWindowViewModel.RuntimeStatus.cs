using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using VPNRouter.App.Localization;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private DispatcherTimer? _runtimeStatusTimer;

    private DateTime _lastSkiaPurgeAt = DateTime.MinValue;

    private int _runtimeIdleStreak;

    private int _runtimeSkipRemaining;

    private int _runtimePollInFlight;

    private long _runtimePollVersion;

    private static readonly IBrush FallbackRunningBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
    private static readonly IBrush FallbackFailedBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
    private static readonly IBrush FallbackIdleBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(0x94, 0xA0, 0xB2));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VpnBadgeText))]
    [NotifyPropertyChangedFor(nameof(VpnBadgeBrush))]
    [NotifyPropertyChangedFor(nameof(VpnBadgeTooltip))]
    private ComponentRuntimeStatus _vpnRuntimeStatus = ComponentRuntimeStatus.Idle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZapretBadgeText))]
    [NotifyPropertyChangedFor(nameof(ZapretBadgeBrush))]
    [NotifyPropertyChangedFor(nameof(ZapretBadgeTooltip))]
    private ComponentRuntimeStatus _zapretRuntimeStatus = ComponentRuntimeStatus.Idle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Zapret2BadgeText))]
    [NotifyPropertyChangedFor(nameof(Zapret2BadgeBrush))]
    [NotifyPropertyChangedFor(nameof(Zapret2BadgeTooltip))]
    private ComponentRuntimeStatus _zapret2RuntimeStatus = ComponentRuntimeStatus.Idle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TgProxyBadgeText))]
    [NotifyPropertyChangedFor(nameof(TgProxyBadgeBrush))]
    [NotifyPropertyChangedFor(nameof(TgProxyBadgeTooltip))]
    private ComponentRuntimeStatus _tgProxyRuntimeStatus = ComponentRuntimeStatus.Idle;

    public string VpnBadgeText      => FormatBadgeText("VPN", VpnRuntimeStatus);
    public string ZapretBadgeText   => FormatBadgeText("Zapret", ZapretRuntimeStatus);
    public string Zapret2BadgeText  => FormatBadgeText("Zapret2", Zapret2RuntimeStatus);
    public string TgProxyBadgeText  => FormatBadgeText("TgProxy", TgProxyRuntimeStatus);

    public IBrush VpnBadgeBrush     => BadgeBrush(VpnRuntimeStatus);
    public IBrush ZapretBadgeBrush  => BadgeBrush(ZapretRuntimeStatus);
    public IBrush Zapret2BadgeBrush => BadgeBrush(Zapret2RuntimeStatus);
    public IBrush TgProxyBadgeBrush => BadgeBrush(TgProxyRuntimeStatus);

    public string VpnBadgeTooltip     => SmpStopUnconfirmed
        ? Strings.TunnelStopUnconfirmed
        : FormatTooltip(Strings.BadgeTooltipVpn, VpnRuntimeStatus);
    public string ZapretBadgeTooltip  => _zapretStopPending
        ? Core.Localization.Strings.ZapretStopPending
        : FormatTooltip(Strings.BadgeTooltipZapret, ZapretRuntimeStatus);
    public string Zapret2BadgeTooltip => Zapret2Vm.IsStopPending
        ? Core.Localization.Strings.ZapretStopPending
        : FormatTooltip(Strings.BadgeTooltipZapret2, Zapret2RuntimeStatus);
    public string TgProxyBadgeTooltip => FormatTooltip(Strings.BadgeTooltipTgProxy, TgProxyRuntimeStatus);

    internal void NotifyZapret2BadgeTooltipChanged() => OnPropertyChanged(nameof(Zapret2BadgeTooltip));

    private void StartRuntimeStatusPolling()
    {
        if (_runtimeStatusTimer != null) return;

        UpdateRuntimeStatus();

        _runtimeStatusTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) =>
        {
            ScheduleRuntimeStatusPoll();
            DropStaleExitCheck();
            MaybePollConnStats();
        });
        _runtimeStatusTimer.Start();
    }

    private void ScheduleRuntimeStatusPoll()
    {
        if (_disposed) return;
        if (_runtimeSkipRemaining > 0)
        {
            _runtimeSkipRemaining--;
            return;
        }
        if (Interlocked.CompareExchange(ref _runtimePollInFlight, 1, 0) != 0)
            return;

        bool isHidden;
        try
        {
            var window = GetMainWindow();
            isHidden = window != null && (!window.IsVisible || window.WindowState == WindowState.Minimized);
        }
        catch
        {
            isHidden = false;
        }

        var version = Interlocked.Increment(ref _runtimePollVersion);
        _ = Task.Run(() =>
        {
            try
            {
                var vpnRunning = RuntimeStatusDetector.IsVpnRunning();
                var zapretRunning = RuntimeStatusDetector.IsZapretRunning();
                var zapret2Running = RuntimeStatusDetector.IsZapret2Running();
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        if (!_disposed && version == Volatile.Read(ref _runtimePollVersion))
                            ApplyRuntimeStatusSnapshot(isHidden, vpnRunning, zapretRunning, zapret2Running);
                    }
                    catch { }
                });
            }
            catch { }
            finally
            {
                Volatile.Write(ref _runtimePollInFlight, 0);
            }
        });
    }

    private void UpdateRuntimeStatus()
    {
        try
        {
            if (_runtimeSkipRemaining > 0)
            {
                _runtimeSkipRemaining--;
                return;
            }

            Interlocked.Increment(ref _runtimePollVersion);

            var window = GetMainWindow();
            var isHidden = window != null && (!window.IsVisible || window.WindowState == WindowState.Minimized);

            var vpnRunning = RuntimeStatusDetector.IsVpnRunning();
            var zapretRunning = RuntimeStatusDetector.IsZapretRunning();
            var zapret2Running = RuntimeStatusDetector.IsZapret2Running();

            ApplyRuntimeStatusSnapshot(isHidden, vpnRunning, zapretRunning, zapret2Running);
        }
        catch
        {
        }
    }

    private void ApplyRuntimeStatusSnapshot(bool isHidden, bool vpnRunning, bool zapretRunning, bool zapret2Running)
    {
        var tgProxyRunning = false;
#if PLATFORM_WINDOWS
        var proxy = Volatile.Read(ref _tgProxy);
        tgProxyRunning = proxy?.IsRunning == true;
#endif

        if (isHidden)
        {
            _runtimeSkipRemaining = 14;
        }
        else if (vpnRunning || zapretRunning || zapret2Running || tgProxyRunning)
        {
            _runtimeIdleStreak = 0;
            _runtimeSkipRemaining = 0;
        }
        else
        {
            _runtimeIdleStreak++;
            _runtimeSkipRemaining = _runtimeIdleStreak switch
            {
                < 3   => 0,
                < 6   => 1,
                < 12  => 2,
                _      => 3,
            };
        }

        var nextVpn      = vpnRunning    ? ComponentRuntimeStatus.Running : ComponentRuntimeStatus.Idle;
        var nextTgProxy  = tgProxyRunning? ComponentRuntimeStatus.Running : ComponentRuntimeStatus.Idle;

        if (VpnRuntimeStatus != ComponentRuntimeStatus.Failed || nextVpn == ComponentRuntimeStatus.Running)
            VpnRuntimeStatus = nextVpn;

        SyncZapretWithRuntime(zapretRunning);
        SyncZapret2WithRuntime(zapret2Running);

        if (TgProxyRuntimeStatus != ComponentRuntimeStatus.Failed || nextTgProxy == ComponentRuntimeStatus.Running)
            TgProxyRuntimeStatus = nextTgProxy;

        SyncConnectedWithVpnRuntime(vpnRunning);

        if ((DateTime.UtcNow - _lastSkiaPurgeAt).TotalSeconds >= 60)
        {
            _lastSkiaPurgeAt = DateTime.UtcNow;
            try { SkiaSharp.SKGraphics.PurgeAllCaches(); }
            catch { }
        }
    }

    public void ForceRefreshRuntimeStatus()
    {
        _runtimeIdleStreak = 0;
        _runtimeSkipRemaining = 0;
        UpdateRuntimeStatus();
    }

    internal void SyncZapretWithRuntime(bool zapretRunning)
    {
#if PLATFORM_WINDOWS
        if (!_disposed && IsZapretMagicButtonEnabled
            && !ToggleZapretCommand.IsRunning && !StartZapretWithSelectedStrategyCommand.IsRunning)
        {
            ReconcileOwnedZapretExit();
        }
        zapretRunning |= _zapret?.IsRunning == true;
#endif
        var next = zapretRunning ? ComponentRuntimeStatus.Running : ComponentRuntimeStatus.Idle;
        if (ZapretRuntimeStatus != ComponentRuntimeStatus.Failed || next == ComponentRuntimeStatus.Running)
            ZapretRuntimeStatus = next;
    }

    internal void SyncZapret2WithRuntime(bool zapret2Running)
    {
#if PLATFORM_WINDOWS
        zapret2Running |= Zapret2Vm.SyncWithRuntime(_disposed);
#endif
        var next = zapret2Running ? ComponentRuntimeStatus.Running : ComponentRuntimeStatus.Idle;
        if (Zapret2RuntimeStatus != ComponentRuntimeStatus.Failed || next == ComponentRuntimeStatus.Running)
            Zapret2RuntimeStatus = next;
    }

    internal void SyncConnectedWithVpnRuntime(bool vpnRunning)
    {
        if (SmpStopUnconfirmed && _engine.HasActiveTunnel)
            return;

        var action = ConnectionSyncPolicy.DecideRuntimeSync(
            vpnRunning,
            IsConnected,
            uiShowsExternalTunnel: _displayExternalTunnel,
            inTransition: IsConnecting || IsSimpleConnectActive || IsApplying || _isReconnecting,
            failedStartStatus: StatusText.StartsWith(Strings.FailedStartVpn, StringComparison.Ordinal),
            inProcessEngineRunning: _engine.SingBoxPid != null || _engine.IsRunning,
            secondsSinceConnect: (DateTime.UtcNow - _lastSuccessfulConnectAt).TotalSeconds,
            hasConnectedBefore: _lastSuccessfulConnectAt != DateTime.MinValue);

        switch (action)
        {
            case RuntimeSyncAction.AdoptRunningEngine:
                AdoptRunningEngine();
                return;
            case RuntimeSyncAction.RestoreConnectedStatus:
                RestoreConnectedStatus();
                return;
            case RuntimeSyncAction.MarkConnectedViaService:
                MarkConnectedViaService();
                return;
            case RuntimeSyncAction.MarkDisconnected:
                SmpStopUnconfirmed = false;
                IsConnected = false;
                ConnectButtonText = Strings.StartVPN;
                StatusText = Strings.NotConnected;
                return;
        }
    }

    private void MarkConnectedViaService()
    {
        _displayExternalTunnel = true;
        IsConnected = true;
        ConnectButtonText = Strings.StopVPN;
        RestoreConnectedStatus();
        MarkTrueSplitServiceManagedIfNeeded();
        try { StartSubRefreshTimer(); } catch { }
    }

    private string FormatBadgeText(string name, ComponentRuntimeStatus status)
    {
        var icon = status switch
        {
            ComponentRuntimeStatus.Running => "🟢",
            ComponentRuntimeStatus.Failed  => "🔴",
            _                              => "⚪"
        };
        return $"{icon} {name}";
    }

    private static IBrush BadgeBrush(ComponentRuntimeStatus status)
    {
        var key = status switch
        {
            ComponentRuntimeStatus.Running => "SuccessSolidBrush",
            ComponentRuntimeStatus.Failed  => "DangerSolidBrush",
            _                              => "TextMutedBrush"
        };

        if (Avalonia.Application.Current != null &&
            Avalonia.Application.Current.Resources.TryGetResource(
                key, Avalonia.Application.Current.ActualThemeVariant, out var res) &&
            res is IBrush brush)
        {
            return brush;
        }

        return status switch
        {
            ComponentRuntimeStatus.Running => FallbackRunningBrush,
            ComponentRuntimeStatus.Failed  => FallbackFailedBrush,
            _                              => FallbackIdleBrush
        };
    }

    private string FormatTooltip(string componentName, ComponentRuntimeStatus status)
    {
        var ru = IsRussian;
        var stateText = status switch
        {
            ComponentRuntimeStatus.Running => ru ? "работает" : "running",
            ComponentRuntimeStatus.Failed  => ru ? "ошибка запуска" : "failed to start",
            _                              => ru ? "остановлен"   : "stopped"
        };
        return $"{componentName}: {stateText}";
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void NavigateToVpn()
    {
        if (IsSimpleMode) return;
        SelectedTabIndex = (_settings.App.ConfigMode ?? "generated")
            .Equals("subscribe", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void NavigateToZapret()
    {
        if (IsSimpleMode)
        {
            IsSimpleMode = false;
            _settings.App.UiMode = "advanced";
            SaveSettings();
        }
        SelectedTabIndex = 4;
        SelectedToolIndex = 0;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void NavigateToZapret2()
    {
        if (IsSimpleMode)
        {
            IsSimpleMode = false;
            _settings.App.UiMode = "advanced";
            SaveSettings();
        }
        SelectedTabIndex = 4;
        SelectedToolIndex = 1;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void NavigateToTgProxy()
    {
        if (IsSimpleMode)
        {
            IsSimpleMode = false;
            _settings.App.UiMode = "advanced";
            SaveSettings();
        }
        SelectedTabIndex = 4;
        SelectedToolIndex = 2;
    }
}
