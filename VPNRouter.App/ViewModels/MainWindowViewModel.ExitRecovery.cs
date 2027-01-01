using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private RetainedExitCheck? _exitCheck;
    private DateTimeOffset _exitCheckedAt;
    internal event Action? ExitPickerRequested;

    private bool OwnsExitCheck(RetainedExitCheck check) => !_disposed && !_displayExternalTunnel &&
        ReferenceEquals(check.Tunnel, _engine.AcceptedTunnel) && check.IsCurrent;

    public bool ShowExitRecovery => IsConnected && !SmpStopUnconfirmed && !IsConnecting && !IsApplying && !_isReconnecting &&
        _exitCheck is { } check && OwnsExitCheck(check);

    public string ExitRecoveryText => string.Format(Strings.ExitCheckUnverified, _exitCheckedAt.ToLocalTime());
    public string FooterStatus => ShowExitRecovery ? Strings.ExitUnverifiedShort : StatusText;
    public string FooterSummary => FooterStatus switch
    {
        var s when s == Strings.SourceListWriteFailed => Strings.SourceListWriteShort,
        var s when s == Strings.SourceListReadOnly => Strings.SourceListReadOnlyShort,
        var s when s == Strings.SourceListChanged => Strings.SourceListChangedShort,
        var s => s,
    };
    public string FooterConnectionText => ShowExitRecovery ? Strings.StopVPN : ConnectButtonText;
    public string ExitRetryLabel => RetryExitCheckCommand.IsRunning ? Strings.Checking : Strings.ExitCheckRetry;
    public string ExitPickerLabel => Strings.ExitChooseServer;

    public bool ShowExitPicker
    {
        get
        {
            if (!ShowExitRecovery || SafeMode.Enabled || HasPendingAppChanges || !CanPickSimpleSubscriptionServer ||
                _exitCheck?.Tunnel is not { } tunnel) return false;
            if (!tunnel.StartedInSubscriptionMode && tunnel.ConfigMode != "subscribe") return false;
            var current = DisplayedServer(tunnel) is { FeedId: not null } registered ? registered.RowKey : null;
            var choices = SubscriptionServers.Where(row => row.SubscriptionId != null && row.CanSelectInSimpleMode)
                .Select(row => SubscriptionEntry.RowKey(row.SourceEntry));
            return current != null ? choices.Any(key => key != current) : choices.Distinct().Take(2).Count() == 2;
        }
    }

    private void OnAutomaticExitRestored(AcceptedTunnelInfo tunnel) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && ReferenceEquals(tunnel, _exitCheck?.Tunnel)) ClearExitRecovery();
        });

    private void OnAutomaticExitChanged(AcceptedTunnelInfo tunnel, SubscriptionServerPreference previous) =>
        Dispatcher.UIThread.Post(() => PublishAutomaticExit(tunnel, previous));

    private void OnAutomaticExitRejected(TunnelApplyOutcome outcome)
    {
        if (outcome != TunnelApplyOutcome.TunnelUnavailable || _disposed || _engine.HasActiveTunnel) return;
        var generation = Volatile.Read(ref _connectionGeneration);
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !IsConnected || generation != _connectionGeneration || _displayExternalTunnel ||
                IsConnecting || IsSimpleConnectActive || IsApplying || _isReconnecting ||
                SmpStopUnconfirmed || _engine.AcceptedTunnel != null) return;

            // A poll started before the failed rollback may still report the old process.
            Interlocked.Increment(ref _runtimePollVersion);
            IsConnected = false;
            VpnRuntimeStatus = ComponentRuntimeStatus.Failed;
            ConnectButtonText = Strings.StartVPN;
            StatusText = SmpErrorText = Strings.AutomaticRecoveryFailed;
            StopSubRefreshTimer();
        });
    }

    internal void PublishAutomaticExit(AcceptedTunnelInfo tunnel, SubscriptionServerPreference previous)
    {
        if (_disposed || !IsConnected || !ReferenceEquals(tunnel, _engine.AcceptedTunnel)) return;
        RestoreConnectedStatus();
        if (SimpleServerPreference != previous || !previous.IsAutomatic() ||
            tunnel.AutomaticRoute is not { } accepted) return;
        var winners = SubscriptionServers.Where(row => row.SubscriptionId == accepted.FeedId &&
            row.Name == tunnel.Server.Name && SubscriptionEntry.RowKey(row.SourceEntry) == accepted.RowKey).Take(2).ToArray();
        if (!CanUseAutomaticExit(accepted) || winners is not [var winner] || AutoPickCache(winner) is not { } cache ||
            !IsAutoPickCacheAvailable(RejectionJournal, cache))
        {
            // A refresh overtook this notification. Keep comparing against the user's
            // unchanged Auto choice, without saving a row the feed no longer authorizes.
            tunnel.UnpublishedAutomaticPreference = previous with { };
            return;
        }
        tunnel.UnpublishedAutomaticPreference = null;
        try
        {
            ApplySmartConnectSelection(winner.SourceEntry, winner, previous with
            {
                FeedId = winner.SubscriptionId, RowKey = tunnel.Server.RowKey
            });
            RaiseSimpleHomeProps();
        }
        catch (Exception ex)
        {
            _logger.Warning("[Auto] Could not save confirmed replacement ({Type})", ex.GetType().Name);
            SmpErrorText = Strings.ApplyFailed;
        }
    }

    private void OnExitCheckUnverified(RetainedExitCheck check)
    {
        var checkedAt = DateTimeOffset.Now;
        Dispatcher.UIThread.Post(() => ReceiveExitCheck(check, checkedAt));
    }

    internal void ReceiveExitCheck(RetainedExitCheck check, DateTimeOffset? checkedAt = null)
    {
        if (!OwnsExitCheck(check)) return;
        _exitCheck = check;
        _exitCheckedAt = checkedAt ?? DateTimeOffset.Now;
        NotifyExitRecovery();
    }

    private void ClearExitRecovery()
    {
        if (_exitCheck == null) return;
        _exitCheck = null;
        RetryExitCheckCommand.Cancel();
        NotifyExitRecovery();
    }

    private void DropStaleExitCheck()
    {
        if (_exitCheck is { } check && !OwnsExitCheck(check)) ClearExitRecovery();
    }

    private void NotifyExitRecovery(bool updateTitle = true)
    {
        OnPropertyChanged(nameof(ShowExitRecovery));
        OnPropertyChanged(nameof(ShowExitPicker));
        OnPropertyChanged(nameof(ExitRecoveryText));
        OnPropertyChanged(nameof(ExitRetryLabel));
        OnPropertyChanged(nameof(ExitPickerLabel));
        OnPropertyChanged(nameof(SmpHeroIsWarn));
        OnPropertyChanged(nameof(SmpHeroIsOn));
        OnPropertyChanged(nameof(SmpHomeTitle));
        OnPropertyChanged(nameof(SimpleStatusIsOn));
        OnPropertyChanged(nameof(SimpleStatusIsWarn));
        OnPropertyChanged(nameof(SimpleStatusIsOff));
        OnPropertyChanged(nameof(VpnBadgeTooltip));
        OnPropertyChanged(nameof(FooterStatus));
        OnPropertyChanged(nameof(FooterSummary));
        OnPropertyChanged(nameof(FooterConnectionText));
        // The title itself triggers a refresh of the home projections.
        if (updateTitle) OnPropertyChanged(nameof(SimpleStatusTitle));
    }

    [RelayCommand]
    private async Task RetryExitCheckAsync(CancellationToken ct)
    {
        if (!ShowExitRecovery || _exitCheck is not { } check) return;
        var result = await check.RetryAsync(ct);
        if (!ReferenceEquals(check, _exitCheck) || !ShowExitRecovery || result == null) return;
        if (result.Value) ClearExitRecovery();
        else ReceiveExitCheck(check);
    }

    [RelayCommand]
    private void ChooseExitServer()
    {
        if (!ShowExitPicker) return;
        if (IsSimpleMode)
        {
            SmpFormExpanded = true;
            ExitPickerRequested?.Invoke();
        }
        else SelectedTabIndex = 1;
    }
}
