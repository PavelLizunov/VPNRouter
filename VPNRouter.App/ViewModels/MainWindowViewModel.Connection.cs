using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private SubscriptionRejectionJournal? _overrideRejectionJournal;
    private long _connectionStartSequence;
    internal SubscriptionRejectionJournal? OverrideRejectionJournal
    {
        get => _overrideRejectionJournal;
        set
        {
            _overrideRejectionJournal = value;
            _engine.LaunchJournal = RejectionJournal;
            RefreshBackgroundProbeConfigSnapshot();
        }
    }

    private SubscriptionRejectionJournal? RejectionJournal =>
        OverrideRejectionJournal ?? SubscriptionRejectionJournal.ForStore(_settingsStore);

    internal AppSettings CaptureConnectionSettings() => VpnEngine.CopySessionSettings(_settings);

    private bool RejectRetiredDesktopSelection(AppSettings snapshot)
    {
        if (!VlessServersResolver.HasRetiredSelection(snapshot)) return false;
        StatusText = SmpErrorText = Core.Localization.Strings.RetiredDnsTunnelSelection;
        return true;
    }

    private bool CanSubmitDesktopSettings(AppSettings snapshot)
    {
        try { return RejectionJournal?.HasRevokedCache(snapshot) != true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void OnAutoFailoverMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        Dispatcher.UIThread.Post(() =>
        {
            var text = "⚠ " + message;
            StatusText = text;
            _lastConnectionAlert = text;
            RaiseSimpleAlertProps();
            _logger.Warning("[VM] Displayed automatic failover notification");
        });
    }

    private void OnTrueSplitEngagedChanged(bool engaged) =>
        Dispatcher.UIThread.Post(() => IsTrueSplitActive = engaged);

    private void OnTrueSplitStateChanged(TrueSplitState state, string reason) =>
        Dispatcher.UIThread.Post(() =>
        {
            TrueSplitStatusText = state switch
            {
                TrueSplitState.Active => Strings.TrueSplitActive,
                TrueSplitState.DriverMissing => Strings.TrueSplitMissing,
                TrueSplitState.Starting => Strings.TrueSplitStarting,
                TrueSplitState.Fallback => FormatTrueSplitFallback(reason),
                _ => Strings.TrueSplitNotApplicable,
            };
            IsTrueSplitActive = state is TrueSplitState.Active;
            IsTrueSplitProblem = state is TrueSplitState.DriverMissing or TrueSplitState.Fallback;
            _logger.Information("[VM] TrueSplit state={State}", state);
        });

    private void MarkTrueSplitServiceManagedIfNeeded()
    {
        if (!IsSplitTunnel || !IsRoutingAppsModeExclude) return;
        IsTrueSplitActive = false;
        IsTrueSplitProblem = true;
        TrueSplitStatusText = Strings.TrueSplitServiceManaged;
    }

    private static string FormatTrueSplitFallback(string reason)
    {
        if (reason.Contains("needs a resolvable app path", StringComparison.OrdinalIgnoreCase))
            return Strings.TrueSplitNoRunningApps;
        if (reason.Contains("err=5", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("MULLVADSPLITTUNNEL", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("0x80320009", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(reason) ? Strings.TrueSplitDeviceBusy : reason;
        if (!string.IsNullOrWhiteSpace(reason))
            return $"{Strings.TrueSplitFallback} {reason}";
        return Strings.TrueSplitFallback;
    }

    private void OnEngineStatus(string status)
    {
        var startSequence = Interlocked.Read(ref _connectionStartSequence);
        Dispatcher.UIThread.Post(() =>
        {
            // Ignore status callbacks queued by a previous attempt after a newer start has begun.
            if (startSequence != Interlocked.Read(ref _connectionStartSequence)) return;

            if (status.StartsWith("Connected") || status.StartsWith("VPN Router is running"))
            {
                if (!IsConnected) return;

                ConnectButtonText = Strings.StopVPN;
                StartSubRefreshTimer();
                OnConnectedForProblems(true);
                RestoreConnectedStatus();
            }
            else if (status == "Stopped")
            {
                if (IsConnecting) return;

                SmpStopUnconfirmed = false;
                IsConnected = false;
                IsConnecting = false;
                ConnectButtonText = Strings.StartVPN;
                StatusText = Strings.NotConnected;
                StopSubRefreshTimer();
                RefreshActiveIndicator();
                HasPendingAppChanges = false;
            }
            else if (!SmpStopUnconfirmed)
            {
                if (IsConnected && status.StartsWith("Applied (", StringComparison.Ordinal))
                {
                    OnConnectedForProblems(true);
                    RestoreConnectedStatus();
                    return;
                }
                StatusText = status;
            }
        });
    }

    private void OnEngineConnected(int pid)
    {
        if (_disposed) return;
        var readinessGuard = _engine.CaptureReadinessGuard(pid);

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            if (!readinessGuard()) return;
            if (_manualRollbackAttempt == null)
            {
                SetSourceConnectionObservation(null);
                if (RollbackArtifactPolicy.IsSupportedHost())
                {
                    _rollbackHistory.ClearFailuresAfterConnection();
                    UpdateVm?.ClearConnectionRollbackSuggestion();
                }
            }
            if (IsConnecting || IsSimpleConnectActive || _isReconnecting) return;

            _displayExternalTunnel = false;
            IsConnected = true;
            ConnectButtonText = Strings.StopVPN;
            StartSubRefreshTimer();
            RestoreConnectedStatus();
        });
    }

    [RelayCommand]
    private async Task RestartTrueSplitAsync()
    {
        if (!IsConnected || !_engine.IsRunning) return;
        SaveSettings();
        _settings = _settingsStore.Load(AppPaths.ConfigYamlPath);
        RefreshBackgroundProbeConfigSnapshot();
        var capturedSettings = CaptureConnectionSettings();
#if PLATFORM_WINDOWS
        await Task.Run(() =>
        {
            try
            {
                if (!VPNRouter.App.Services.WindowsServiceHelper.IsRunning()) return;
                var result = VPNRouter.App.Services.WindowsServiceHelper.Stop();
                if (result.Success)
                    _logger.Information("[VM] TrueSplit retry stopped VPNRouter Service before re-engage");
                else
                    _logger.Warning("[VM] TrueSplit retry could not stop VPNRouter Service");
            }
            catch (Exception)
            {
                _logger.Debug("[VM] TrueSplit retry service-stop probe failed");
            }
        });
#endif
        await Task.Run(() => _engine.RestartTrueSplitAsync(capturedSettings, CancellationToken.None));
    }

    // The window lost track of a tunnel that is running (a routing change restarts sing-box). Show the truth instead of
    // letting the next press of "Connect" stop it.
    private void AdoptRunningEngine()
    {
        _logger.Information("[VM] Engine is running while the window showed Not connected - showing Connected");
        _displayExternalTunnel = false;
        IsConnected = true;
        ConnectButtonText = Strings.StopVPN;
        StartSubRefreshTimer();
        RestoreConnectedStatus();
    }

    [RelayCommand]
    private async Task ToggleConnectionAsync()
    {
        if (!IsConnected && (SimpleServerPreference != null ||
            (AutoSelectBestServer && CanPickSimpleSubscriptionServer)))
        {
            await PrepareSubscriptionConnectionAsync(useSimpleInput: false);
            return;
        }
        var toggle = ConnectionSyncPolicy.DecideToggle(
            IsConnected,
            inTransition: IsConnecting || IsApplying || _isReconnecting,
            inProcessEngineRunning: _engine.HasActiveTunnel);
        if (toggle != ToggleAction.Start)
        {
            await ToggleConnectionCoreAsync(null, manual: true);
            return;
        }
        var reportAttempt = BeginConnectionReportAttempt();
        try { await ToggleConnectionCoreAsync(null, manual: true, reportAttempt: reportAttempt); }
        finally { DropConnectionReportAttempt(reportAttempt); }
    }

    private void ShowUnconfirmedStop()
    {
        SmpStopUnconfirmed = true;
        IsConnected = _engine.HasActiveTunnel;
        ConnectButtonText = IsConnected ? Strings.StopVPN : Strings.StartVPN;
        StatusText = Strings.TunnelStopUnconfirmed;
    }

    private async Task<Internals.TwoPhaseStartOutcome?> ToggleConnectionCoreAsync(
        AppSettings? submitted,
        CancellationToken cancellationToken = default,
        bool manual = false,
        bool deferPhaseBFailure = false,
        Internals.VerifiedLaunchAdmission? verifiedLaunch = null,
        bool callerOwnsRetrySelection = false,
        ManualReportAttempt? reportAttempt = null)
    {
        if (cancellationToken.IsCancellationRequested) return Internals.TwoPhaseStartOutcome.Cancelled;

        var toggle = ConnectionSyncPolicy.DecideToggle(
            IsConnected,
            inTransition: IsConnecting || IsApplying || _isReconnecting,
            inProcessEngineRunning: _engine.HasActiveTunnel);
        if (toggle == ToggleAction.AdoptRunningEngine)
        {
            AdoptRunningEngine();
            return null;
        }

        if (toggle == ToggleAction.Ignore)
        {
            _logger.Debug(
                "[VM] ToggleConnectionAsync ignored - transition already in progress (IsConnecting={IsConnecting}, IsApplying={IsApplying}, IsReconnecting={IsReconnecting})",
                IsConnecting,
                IsApplying,
                _isReconnecting);
            return null;
        }

        if (toggle == ToggleAction.Stop)
        {
            if (submitted != null) return null;
            CancelCategoryVerification();
            SmpErrorText = string.Empty;
            IsConnecting = true;
            StatusText = Strings.Stopping;
            try
            {
                await Task.Run(() =>
                {
                    _engine.Stop();

                    try { OrphanCleanup.KillOrphans(logger: null, respectTunLock: false); }
                    catch (Exception ex) { _logger.Debug(ex, "[VM] OrphanCleanup on stop"); }

#if PLATFORM_WINDOWS
                    try { TryStopVpnRouterService(); }
                    catch (Exception ex) { _logger.Debug(ex, "[VM] sc stop on disconnect"); }
#endif
                });
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "[VM] Error during Stop");
                IsConnecting = false;
                ShowUnconfirmedStop();
                return null;
            }
            SmpStopUnconfirmed = false;
            IsConnected = false;
            IsConnecting = false;
            ConnectButtonText = Strings.StartVPN;
            StatusText = Strings.NotConnected;
            _lastSuccessfulConnectAt = DateTime.MinValue;
            return null;
        }

        // Tests replace the two-phase start for user-initiated connects. Production leaves this
        // null; Simple submissions and the manual Advanced command share the same seam, while
        // assistant-driven state changes keep the real engine path.
        var startOverride = (manual || submitted != null) ? SimpleTunnelStart : null;
#if PLATFORM_WINDOWS
        if (startOverride == null && !VlessServersResolver.HasRetiredSelection(submitted ?? _settings) &&
            VPNRouter.App.Services.WindowsServiceHelper.IsRunning() && TunOwnershipLock.IsOwnedByAnyone())
        {
            DetectServiceManagedVpn();
            if (IsConnected)
            {
                _logger.Information("[VM] Connect adopted Windows Service-owned VPN instead of starting a parallel engine");
                return null;
            }
        }
#endif

        {
            Interlocked.Increment(ref _connectionStartSequence);
            SmpErrorText = string.Empty;
            SmpStopUnconfirmed = false;
            IsConnecting = true;
            StatusText = Strings.Starting;
            ConnectButtonText = Strings.Starting;

            if (manual && submitted == null)
            {
                var generation = _connectionGeneration;
                var blocked = await RefreshGeneratedDnsttSelectionAsync(generation, cancellationToken);
                if (!IsCurrentConnectionPreparation(generation)) return null;
                if (blocked != null)
                {
                    SmpErrorText = blocked;
                    StatusText = blocked;
                    IsConnecting = false;
                    ConnectButtonText = Strings.StartVPN;
                    return null;
                }
            }

            if (submitted == null)
            {
                SaveSettings();
                _settings = _settingsStore.Load(AppPaths.ConfigYamlPath);
                RefreshBackgroundProbeConfigSnapshot();
            }

            if (RejectRetiredDesktopSelection(submitted ?? _settings))
            {
                IsConnecting = false;
                ConnectButtonText = Strings.StartVPN;
                return null;
            }

            if (submitted == null)
            {
                var aggregatedServers = _settings.App.Subscriptions
                    .Where(s => s.Enabled)
                    .SelectMany(s => s.Servers)
                    .ToList();
                if (IsSubscribeConfig(_settings.App.ConfigMode) && aggregatedServers.Count > 0)
                {
                    _settings.Vless.Servers = aggregatedServers;
                    _settings.Vless.ActiveServer = _settings.App.ActiveSubscriptionServer;
                    _logger.Information(
                        "[VM] Connecting with {Count} aggregated subscription servers", aggregatedServers.Count);
                }
            }

            var rollbackAttemptId = manual
                ? BeginManualRollbackAttempt(submitted ?? _settings)
                : null;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var capturedSettings = submitted ?? CaptureConnectionSettings();
                var skipConflictCheck = _skipVpnConflictThisSession;
                if (startOverride == null)
                {
                    if (OperatingSystem.IsMacOS())
                    {
                        var setupError = await Task.Run(EnsureMacPrivilege);
                        if (setupError != null)
                            throw new InvalidOperationException(setupError);
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    await PrepareColdStartAsync();
                }

                cancellationToken.ThrowIfCancellationRequested();

                if (RejectionJournal?.RetireRevokedCaches(capturedSettings) == true || !CanSubmitDesktopSettings(capturedSettings))
                {
                    RefreshBackgroundProbeConfigSnapshot();
                    throw new UnsupportedServerOptionException("previously rejected subscription cache");
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(
                    Internals.TwoPhaseStartCoordinator.DefaultPhaseABudget.TotalSeconds +
                    Internals.TwoPhaseStartCoordinator.DefaultPhaseBBudget.TotalSeconds));
                if (reportAttempt != null)
                {
                    reportAttempt.FailedTarget = null;
                    reportAttempt.Network = Interlocked.Read(ref _autoPickNetworkGeneration);
                }
                var launch = new ReportLaunch();
                var (startTask, outcome) = startOverride is { } overrideStart
                    ? await overrideStart(capturedSettings, cts.Token, skipConflictCheck)
                    : await RunTwoPhaseStartAsync(capturedSettings, cts.Token, skipConflictCheck,
                        verifiedLaunch, callerOwnsRetrySelection,
                        launch.Started, launch.Connected);
                // The injected start seam bypasses the engine's event subscriptions.
                if (startOverride != null && reportAttempt != null && _engine.SingBoxPid is { } overridePid)
                {
                    launch.Started(overridePid);
                    if (outcome == Internals.TwoPhaseStartOutcome.Connected) launch.Connected(overridePid);
                }

                if (outcome == Internals.TwoPhaseStartOutcome.Connected)
                {
                    try { await startTask; } catch { }
                }

                if (cancellationToken.IsCancellationRequested)
                    return await CancelConnectionStartAsync(rollbackAttemptId);

                if (outcome == Internals.TwoPhaseStartOutcome.Connected)
                {
                    // Cancel and this commit both run on the UI thread. Close the click's
                    // cancel scope before publishing Connected or raising its notifications.
                    if (_simpleConnectCts?.Token == cancellationToken) _simpleConnectCts = null;
                    _displayExternalTunnel = false;
                    IsConnected = true;
                    IsConnecting = false;
                    _lastSuccessfulConnectAt = DateTime.UtcNow;
                    ConnectButtonText = Strings.StopVPN;
                    StartSubRefreshTimer();
                    RestoreConnectedStatus();
                    ConflictingVpnWarningText = string.Empty;
                    CompleteManualRollbackSuccess(rollbackAttemptId);
                    if (launch.ConnectedPid is { } connectedPid)
                        CompleteConnectedConnectionReport(reportAttempt, _engine.AcceptedTunnel,
                            capturedSettings, connectedPid);
                }
                else if (outcome == Internals.TwoPhaseStartOutcome.StartTaskCompleted)
                {
                    await startTask;
                    if (rollbackAttemptId != null && _manualRollbackAttempt?.Id == rollbackAttemptId)
                        _manualRollbackAttempt = null;
                    IsConnecting = false;
                    _logger.Warning("[VM] StartAsync returned without firing SingBoxStarted — leaving state to OnEngineStatus");
                }
                else if (outcome == Internals.TwoPhaseStartOutcome.PhaseATimeout)
                {
                    _logger.Error("[VM] Phase A (sing-box launch) timed out after {N}s — sing-box never reported started. Possible cause: slow firewall rule creation, missing NetAdapter PowerShell module (Windows 10 LTSC / Server SKUs), or pre-start TUN cleanup hang. Stopping engine.",
                        (int)Internals.TwoPhaseStartCoordinator.DefaultPhaseABudget.TotalSeconds);
                    CompleteManualRollbackFailure(rollbackAttemptId,
                        new ConnectionAttemptAssessment(ConnectionFailureCategory.Technical, "phase-a-timeout"));
                    await AbortStartAsync(Strings.StartTimeoutPhaseA);
                    return outcome;
                }
                else if (outcome == Internals.TwoPhaseStartOutcome.PhaseBTimeout)
                {
                    _logger.Error("[VM] Phase B (TUN warm-up) timed out after {N}s — sing-box started but Connected event never fired. Possible cause: wintun driver issue, network interface gone, or warmup probe blocked. Stopping engine.",
                        (int)Internals.TwoPhaseStartCoordinator.DefaultPhaseBBudget.TotalSeconds);
                    CaptureFailedConnectionReport(reportAttempt, _engine.AcceptedTunnel,
                        capturedSettings, launch.StartedPid);
                    var stopped = await AbortStartAsync(Strings.StartTimeoutPhaseB, setError: !deferPhaseBFailure);
                    if (!deferPhaseBFailure || !stopped)
                    {
                        FinishFailedConnectionReport(reportAttempt, cancellationToken);
                        CompleteManualRollbackFailure(rollbackAttemptId,
                            new ConnectionAttemptAssessment(ConnectionFailureCategory.Technical, "phase-b-timeout"));
                    }
                    return stopped ? outcome : null;
                }
                else
                {
                    _logger.Error("[VM] Two-phase start cancelled by outer CTS");
                    CompleteManualRollbackFailure(rollbackAttemptId,
                        new ConnectionAttemptAssessment(ConnectionFailureCategory.UserCancelled, "outer-timeout"));
                    await AbortStartAsync(Strings.StartTimeoutPhaseA);
                }
                return outcome;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return await CancelConnectionStartAsync(rollbackAttemptId);
            }
            catch (TunOwnershipException)
            {
                CompleteManualRollbackFailure(rollbackAttemptId,
                    new ConnectionAttemptAssessment(ConnectionFailureCategory.LocalEnvironment, "tun-owned"));
                _logger.Warning("[VM] TUN adapter owned by another VPNRouter instance");
                try { await Task.Run(() => _engine.Stop()); } catch { }
                IsConnected = false;
                IsConnecting = false;
                StatusText = IsRussian
                    ? "VPN адаптер занят. Попробуйте ещё раз."
                    : "TUN adapter busy. Try again.";
                ConnectButtonText = Strings.StartVPN;
                return null;
            }
            catch (VPNRouter.Core.Services.ConflictingVpnException cvex)
            {
                CompleteManualRollbackFailure(rollbackAttemptId,
                    new ConnectionAttemptAssessment(ConnectionFailureCategory.LocalEnvironment, "vpn-conflict"));
                _logger.Warning(
                    "[VM] Conflicting VPN detected: {Count} processes ({First})",
                    cvex.Conflicts.Count,
                    cvex.Conflicts.Count > 0 ? cvex.Conflicts[0].ProcessName : "<empty>");
                try { await Task.Run(() => _engine.Stop()); } catch { }
                IsConnecting = false;
                IsConnected = false;
                ReportVpnConflict(cvex.Conflicts);
                StatusText = Strings.ConflictOtherVpnDetectedTitle;
                ConnectButtonText = Strings.StartVPN;
                return null;
            }
            catch (OperationCanceledException)
            {
                _logger.Error("[VM] OperationCanceledException out of two-phase start path — treating as Phase A timeout. Stopping engine.");
                CompleteManualRollbackFailure(rollbackAttemptId,
                    new ConnectionAttemptAssessment(ConnectionFailureCategory.UserCancelled, "cancelled"));
                await AbortStartAsync(Strings.StartTimeoutPhaseA);
                return null;
            }
            catch (SelectedOutboundRejectedException) when (callerOwnsRetrySelection)
            {
                var stopped = await AbortStartAsync(Strings.FailedStartVpn, setError: false);
                if (!stopped)
                    CompleteManualRollbackFailure(rollbackAttemptId,
                        new ConnectionAttemptAssessment(ConnectionFailureCategory.Technical, "pre-start-check-failed"));
                return stopped ? Internals.TwoPhaseStartOutcome.SelectedOutboundRejected : null;
            }
            catch (InvalidOperationException) when (verifiedLaunch?.Rejected == true)
            {
                _logger.Warning("[VM] Verified server went stale before the tunnel launched");
                CompleteManualRollbackFailure(rollbackAttemptId,
                    new ConnectionAttemptAssessment(ConnectionFailureCategory.NetworkUnavailable, "network-changed"));
                await AbortStartAsync(Core.Localization.Strings.SmpAutoPickInterrupted);
                return Internals.TwoPhaseStartOutcome.Cancelled;
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to start VPN ({ExceptionType})", ex.GetType().Name);
                IsConnecting = false;
                if (IsConnected && _engine.IsRunning)
                {
                    ConnectButtonText = Strings.StopVPN;
                    CompleteManualRollbackSuccess(rollbackAttemptId);
                    _logger.Warning("[VM] start path threw but engine is running and already typed ready — keeping connected status instead of a stale 'Failed to start VPN'");
                }
                else
                {
                    CompleteManualRollbackFailure(rollbackAttemptId,
                        ConnectionAttemptClassifier.Classify(ex));
                    try { await Task.Run(() => _engine.Stop()); } catch { }
                    if (_engine.HasActiveTunnel)
                    {
                        ShowUnconfirmedStop();
                        return null;
                    }
                    IsConnected = false;
                    StatusText = Core.Localization.Strings.AssistantRepairStartupFailed;
                    ConnectButtonText = Strings.StartVPN;
                }
                return null;
            }
        }
    }


#if PLATFORM_WINDOWS
    private static bool TryStopVpnRouterService()
    {
        return Services.WindowsServiceHelper.IsRunning() && Services.WindowsServiceHelper.Stop().Success;
    }
#endif

    private Task PrepareColdStartAsync()
    {
#if PLATFORM_WINDOWS
        return Task.Run(() =>
        {
            // A cold start may clean up processes only while the TUN is unclaimed.
            if (TunOwnershipLock.ProbeOwnership() != TunOwnershipStatus.Free) return;
            try { OrphanCleanup.KillOrphans(); } catch { }
            try { if (TryStopVpnRouterService()) Thread.Sleep(2000); }
            catch { }
        });
#else
        return Task.CompletedTask;
#endif
    }

    private async Task<(Task StartTask, Internals.TwoPhaseStartOutcome Outcome)> RunTwoPhaseStartAsync(
        AppSettings capturedSettings, CancellationToken ct, bool skipConflictCheck,
        Internals.VerifiedLaunchAdmission? verifiedLaunch = null, bool callerOwnsRetrySelection = false,
        Action<int>? onStarted = null, Action<int>? onConnected = null)
        => await RunGuardedTwoPhaseStartAsync(capturedSettings, ct, skipConflictCheck,
            () => CanSubmitDesktopSettings(capturedSettings) && (verifiedLaunch?.IsCurrent() ?? true),
            callerOwnsRetrySelection, onStarted, onConnected);

    private async Task<(Task StartTask, Internals.TwoPhaseStartOutcome Outcome)> RunGuardedTwoPhaseStartAsync(
        AppSettings capturedSettings, CancellationToken ct, bool skipConflictCheck, Func<bool> mayLaunchTunnel,
        bool callerOwnsRetrySelection = false, Action<int>? onStarted = null, Action<int>? onConnected = null)
    {
        var startTask = Task.Run(
            () => _engine.StartAsync(capturedSettings, ct, skipConflictCheck, restoreAcceptedImport: false,
                mayLaunchTunnel: mayLaunchTunnel, callerOwnsStartupRetry: callerOwnsRetrySelection),
            ct);

        var outcome = await Internals.TwoPhaseStartCoordinator.RunAsync(
            startTask: startTask,
            subscribeStarted: handler =>
            {
                void Wrapper(int pid) { onStarted?.Invoke(pid); handler(pid); }
                _engine.SingBoxStarted += Wrapper;
                return () => _engine.SingBoxStarted -= Wrapper;
            },
            subscribeConnected: handler =>
            {
                void Wrapper(int pid) { onConnected?.Invoke(pid); handler(pid); }
                _engine.Connected += Wrapper;
                return () => _engine.Connected -= Wrapper;
            },
            cancellationToken: ct);
        return (startTask, outcome);
    }

    private async Task<Internals.TwoPhaseStartOutcome> CancelConnectionStartAsync(string? rollbackAttemptId)
    {
        _logger.Information("[VM] Two-phase start cancelled by user");
        CompleteManualRollbackFailure(rollbackAttemptId,
            new ConnectionAttemptAssessment(ConnectionFailureCategory.UserCancelled, "user-cancelled"));
        if (await AbortStartAsync(Strings.NotConnected, setError: false))
            StatusText = Strings.NotConnected;
        else
            ShowUnconfirmedStop();
        return Internals.TwoPhaseStartOutcome.Cancelled;
    }

    private async Task<bool> AbortStartAsync(string statusText, bool setError = true)
    {
        if (setError) SmpErrorText = statusText;
        StatusText = setError ? statusText : Strings.Stopping;
        var stopped = false;
        try
        {
            await Task.Run(() => _engine.Stop());
            stopped = !_engine.HasActiveTunnel;
        }
        catch { }
        if (stopped) Interlocked.Increment(ref _connectionStartSequence);
        IsConnecting = false;
        IsConnected = false;
        if (setError || !stopped)
        {
            SmpErrorText = statusText;
            StatusText = statusText;
        }
        ConnectButtonText = Strings.StartVPN;
        return stopped;
    }

    private System.Collections.Generic.IReadOnlyList<VPNRouter.Core.Services.ConflictingVpnDetector.ConflictingProcessInfo>
        _lastConflicts = System.Array.Empty<VPNRouter.Core.Services.ConflictingVpnDetector.ConflictingProcessInfo>();
    private DateTime _conflictsObservedAt;
    internal object ConflictSnapshot { get; private set; } = new();
    public bool CanReviewConflicts => _lastConflicts.Count != 0;
    internal string ConflictTargets => CanReviewConflicts
        ? string.Join("\n", _lastConflicts.Select(row => $"{row.ProcessName} (PID {row.Pid})"))
        : Strings.ConflictOtherTunnel;

    internal void ReportVpnConflict(IReadOnlyList<ConflictingVpnDetector.ConflictingProcessInfo> conflicts)
    {
        _lastConflicts = conflicts.ToArray();
        _conflictsObservedAt = DateTime.UtcNow;
        ConflictSnapshot = new();
        ConflictingVpnWarningText = DescribeConflict();
        OnPropertyChanged(nameof(CanReviewConflicts));
        OnPropertyChanged(nameof(L_ConflictKillButton));
    }

    private string DescribeConflict() => _lastConflicts.Count == 0 ? Strings.ConflictOtherTunnel
        : Core.Localization.Strings.ConflictOtherProcesses(_lastConflicts[0].ProcessName, _lastConflicts[0].Pid, _lastConflicts.Count);

    [RelayCommand]
    private void RefreshConflictingVpn()
    {
        var conflicts = VPNRouter.Core.Services.ConflictingVpnDetector
            .DetectConflictingVpnProcesses(_logger);
        if (conflicts.Count == 0 && ConflictingVpnDetector.DetectForeignFullTunnelTun(
                _settings.Tun.InterfaceName, _logger).Count == 0)
        {
            _lastConflicts = [];
            ConflictSnapshot = new();
            ConflictingVpnWarningText = string.Empty;
            if (!IsConnected && !IsConnecting) StatusText = Strings.ConflictConfirmedClear;
            return;
        }
        ReportVpnConflict(conflicts);
    }

    private bool _skipVpnConflictThisSession;

    [RelayCommand]
    private async Task IgnoreVpnConflictAndConnectAsync()
    {
        if (!HasConflictingVpnWarning || IsConnected || IsConnecting || IsApplying) return;
        _skipVpnConflictThisSession = true;
        ConflictingVpnWarningText = string.Empty;
        _logger.Information("[VM] User opted to ignore VPN conflict — retrying Connect with bypass");
        if (!IsConnected && !IsConnecting)
        {
            await ToggleConnectionAsync();
        }
    }

    [RelayCommand]
    private async Task KillConflictingVpnAsync()
    {
        if (_lastConflicts.Count == 0 || !HasConflictingVpnWarning || IsConnected || IsConnecting || IsApplying) return;
        var snapshot = ConflictSnapshot;
        var observed = _conflictsObservedAt;

        var killed = 0;
        var failed = 0;
        foreach (var info in _lastConflicts)
        {
            if (snapshot != ConflictSnapshot || _disposed || !HasConflictingVpnWarning || IsConnected || IsConnecting) return;
            try
            {
                using var proc = System.Diagnostics.Process.GetProcessById(info.Pid);
                // A PID may have been reused while the user was reading the prompt.
                if (!MatchesObservedConflict(info, proc.ProcessName, proc.StartTime.ToUniversalTime(), observed))
                {
                    RefreshConflictingVpn();
                    StatusText = Strings.ConflictNoLongerValid;
                    return;
                }
                proc.Kill();
                await proc.WaitForExitAsync(System.Threading.CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
                killed++;
                _logger.Information("[VM] Killed conflicting VPN: {Name} (PID {Pid})",
                    info.ProcessName, info.Pid);
            }
            catch (System.ArgumentException)
            {
                killed++;
            }
            catch (Exception ex)
            {
                failed++;
                _logger.Warning(ex,
                    "[VM] Failed to kill conflicting VPN {Name} (PID {Pid}) — likely needs admin rights / protected process",
                    info.ProcessName, info.Pid);
            }
        }

        if (_disposed || snapshot != ConflictSnapshot || !HasConflictingVpnWarning) return;
        RefreshConflictingVpn();

        try { ForceRefreshRuntimeStatus(); } catch { }

        if (!HasConflictingVpnWarning)
        {
            _logger.Information("[VM] Conflict cleared ({Killed} killed, {Failed} failed)",
                killed, failed);
        }
        else if (failed > 0)
        {
            ConflictingVpnWarningText =
                Strings.ConflictKillPartialFailure(killed, failed) + " " + DescribeConflict();
        }
    }

    internal static bool MatchesObservedConflict(ConflictingVpnDetector.ConflictingProcessInfo original,
        string currentName, DateTime started, DateTime observed) =>
        started <= observed && original.ProcessName.Equals(currentName, StringComparison.OrdinalIgnoreCase);

    private void RefreshActiveIndicator()
    {
        var active = IsConnected ? SmpConfigServer : null;
        foreach (var row in Servers) row.IsActive = ReferenceEquals(row, active);
        foreach (var row in SubscriptionServers) row.IsActive = ReferenceEquals(row, active);
        ActiveServerChanged?.Invoke(active);
    }

    private void DetectServiceManagedVpn()
    {
        try
        {
            var singboxRunning = VPNRouter.Core.Services.RuntimeStatusDetector.IsVpnRunning();
            if (!singboxRunning) return;

            var tunOwned = TunOwnershipLock.IsOwnedByAnyone();
            if (!tunOwned)
            {
                return;
            }

            MarkConnectedViaService();
            _logger.Information("[VM] Detected a running VPN outside the desktop engine (sing-box alive + TUN owned)");
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[VM] DetectServiceManagedVpn failed");
        }
    }

    private bool IsServiceManagedVpn => IsConnected && !(_engine?.HasActiveTunnel ?? false);

    private void RestoreConnectedStatus()
    {
        if (!IsConnected) return;
        SyncStatsTunnel();
        RefreshActiveIndicator();
        OnPropertyChanged(nameof(SimpleStatusDescription));
        OnPropertyChanged(nameof(SmpActiveServerLine));
        OnPropertyChanged(nameof(SimpleActiveOutboundLine));
        OnPropertyChanged(nameof(SimpleActiveOutboundIsSuspect));
        OnPropertyChanged(nameof(SimpleActiveOutboundNormalVisible));
        OnPropertyChanged(nameof(SimpleActiveOutboundSuspectVisible));

        if (SmpStopUnconfirmed) return;

        if (DisplayedTunnel is not { } tunnel)
        {
            StatusText = Strings.SmpStatusConnectedNoDetails;
            return;
        }
        var configLabel = tunnel.ConfigMode switch { "subscribe" => "subscribe", "generated" => "manual", _ => "custom" };
        var (serverName, serverIp) = AcceptedServerLabel(tunnel);
        StatusText = Strings.Connected($"{configLabel}/{tunnel.RoutingMode}", serverName, serverIp);
    }

    private bool _isReconnecting;

    // HasActiveTunnel includes a process whose stop is unconfirmed. It means
    // the next action is Stop, not that the requested route is working.
    private void ReportSwitchFailure(string? inactiveMessage = null)
    {
        IsConnected = _engine.HasActiveTunnel;
        ConnectButtonText = IsConnected ? Strings.StopVPN : Strings.StartVPN;
        if (SmpStopUnconfirmed)
        {
            StatusText = Strings.TunnelStopUnconfirmed;
            return;
        }
        StatusText = IsConnected ? Strings.SwitchKeptPrevious : inactiveMessage ?? Strings.SwitchFailedOff;
        if (IsConnected && _exitCheck == null)
        {
            _lastConnectionAlert = StatusText;
            RaiseSimpleAlertProps();
        }
    }

    private enum ReconnectIntent
    {
        Follow,
        ManualVless,
        Subscription,
        CustomConfig
    }

    private void WarnServiceManagedReconnect(string newServerName, bool selectionSaved = false)
    {
        MarkRoutingSettingsChanged();
        try { if (!selectionSaved) SaveSettings(); }
        catch (Exception ex)
        {
            _logger.Warning("[VM] Service-managed selection save failed ({ErrorType})", ex.GetType().Name);
            StatusText = Strings.ApplyFailed;
            return;
        }
        StatusText = IsRussian
            ? $"Выбран {newServerName}. Нажмите «Применить», чтобы подтвердить переключение в службе."
            : $"Selected {newServerName}. Click Apply to confirm the switch with the service.";
    }

    private async Task ReconnectAsync(string configName, ReconnectIntent intent = ReconnectIntent.Follow, bool selectionSaved = false,
        Func<AppSettings, bool>? verifySelection = null)
    {
        if (_isReconnecting) return;
        if (IsServiceManagedVpn)
        {
            WarnServiceManagedReconnect(configName, selectionSaved);
            return;
        }
        _isReconnecting = true;
        IsConnecting = true;
        StatusText = IsRussian
            ? $"Переключение на {configName}..."
            : $"Switching to {configName}...";

        _logger.Information(
            "[VM] Reconnecting (intent={Intent}, vlessMode={VlessMode}, subscribeMode={SubscribeMode})",
            intent, IsVlessMode, IsSubscribeMode);

        bool startingCold = false;
        try
        {
            if (intent == ReconnectIntent.ManualVless)
            {
                IsSubscribeMode = false;
                IsVlessMode = true;
            }
            else if (intent == ReconnectIntent.Subscription)
            {
                IsSubscribeMode = true;
                IsVlessMode = false;
            }
            else if (intent == ReconnectIntent.CustomConfig)
            {
                IsSubscribeMode = false;
                IsVlessMode = false;
            }

            if (!selectionSaved) SaveSettings();
            _settings = _settingsStore.Load(AppPaths.ConfigYamlPath);
            if (RejectRetiredDesktopSelection(_settings))
            {
                RefreshBackgroundProbeConfigSnapshot();
                return;
            }

            _logger.Information(
                "[VM] Reloaded reconnect settings with {Count} configured servers",
                _settings.Vless.Servers?.Count ?? 0);

            var aggregated = _settings.App.Subscriptions
                .Where(s => s.Enabled)
                .SelectMany(s => s.Servers)
                .ToList();

            if (intent == ReconnectIntent.ManualVless)
            {
                _settings.App.ConfigMode = "generated";
                _settings.Vless.Servers = Servers.Select(s => s.ToEntry()).ToList();
                _settings.Vless.ActiveServer = SelectedServer?.Name ?? configName;
                _logger.Information(
                    "[VM] Reconnecting with {Count} manual servers", _settings.Vless.Servers.Count);
            }
            else if ((intent == ReconnectIntent.Subscription ||
                      (intent == ReconnectIntent.Follow && IsSubscribeConfig(_settings.App.ConfigMode)))
                     && aggregated.Count > 0)
            {
                _settings.Vless.Servers = aggregated;
                _settings.Vless.ActiveServer = _settings.App.ActiveSubscriptionServer;
                _logger.Information(
                    "[VM] Reconnecting with {Count} aggregated subscription servers", aggregated.Count);
            }

            RefreshBackgroundProbeConfigSnapshot();
            var capturedSettings = CaptureConnectionSettings();
            var routeRejected = 0;
            bool MayUseSettings()
            {
                if (Volatile.Read(ref routeRejected) != 0) return false;
                if (CanSubmitDesktopSettings(capturedSettings) && verifySelection?.Invoke(capturedSettings) != false)
                    return true;
                Interlocked.Exchange(ref routeRejected, 1);
                return false;
            }
            if (!MayUseSettings())
            {
                ReportSwitchFailure();
                return;
            }
            var skipConflictCheck = _skipVpnConflictThisSession;
            if (_engine.HasActiveTunnel)
            {
                _logger.Information("[VM] ReconnectAsync applying new config via ApplyAsync(forceRestart=true)");
                var applied = await Task.Run(() => _engine.ApplyGuardedSettingsAsync(
                    capturedSettings,
                    MayUseSettings,
                    CancellationToken.None,
                    forceRestart: true));
                if (applied)
                {
                    RestoreConnectedStatus();
                    return;
                }

                if (_engine.HasActiveTunnel)
                {
                    // Generation can reject new routing rules while the previous tunnel is healthy.
                    ReportSwitchFailure();
                    return;
                }
                _logger.Warning("[VM] ReconnectAsync ApplyAsync returned false and sing-box stopped; retrying startup");
            }

            if (!MayUseSettings())
            {
                ReportSwitchFailure();
                return;
            }
            if (!await Task.Run(_engine.TryPrepareColdReconnect))
            {
                ReportSwitchFailure();
                return;
            }
            startingCold = true;
            const int maxRetries = 3;
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(
                        Internals.TwoPhaseStartCoordinator.DefaultPhaseABudget.TotalSeconds +
                        Internals.TwoPhaseStartCoordinator.DefaultPhaseBBudget.TotalSeconds));
                    var (startTask, outcome) = await RunGuardedTwoPhaseStartAsync(capturedSettings, cts.Token, skipConflictCheck,
                        MayUseSettings);

                    if (outcome == Internals.TwoPhaseStartOutcome.PhaseATimeout)
                    {
                        _logger.Error("[VM] Reconnect: Phase A (sing-box launch) timed out after {N}s",
                            (int)Internals.TwoPhaseStartCoordinator.DefaultPhaseABudget.TotalSeconds);
                        try { await Task.Run(() => _engine.Stop()); } catch { }
                        if (_engine.HasActiveTunnel) ShowUnconfirmedStop();
                        else ReportSwitchFailure(Strings.StartTimeoutPhaseA);
                        return;
                    }
                    if (outcome == Internals.TwoPhaseStartOutcome.PhaseBTimeout)
                    {
                        _logger.Error("[VM] Reconnect: Phase B (TUN warm-up) timed out after {N}s",
                            (int)Internals.TwoPhaseStartCoordinator.DefaultPhaseBBudget.TotalSeconds);
                        try { await Task.Run(() => _engine.Stop()); } catch { }
                        if (_engine.HasActiveTunnel) ShowUnconfirmedStop();
                        else ReportSwitchFailure(Strings.StartTimeoutPhaseB);
                        return;
                    }
                    await startTask;
                    break;
                }
                catch (TunOwnershipException) when (attempt < maxRetries)
                {
                    _logger.Warning("[VM] Reconnect: TUN lock stolen by service, retry {A}/{M}", attempt, maxRetries);
                    await Task.Delay(ServiceReleaseRetryDelayMs);
                }
            }

            try { RefreshActiveIndicator(); }
            catch (Exception) { _logger.Debug("[VM] Reconnect: RefreshActiveIndicator failed"); }
        }
        catch (OperationCanceledException)
        {
            if (!startingCold && _engine.HasActiveTunnel)
            {
                ReportSwitchFailure();
                return;
            }
            _logger.Error("[VM] Reconnect timed out");
            try { await Task.Run(() => _engine.Stop()); } catch { }
            if (_engine.HasActiveTunnel) ShowUnconfirmedStop();
            else ReportSwitchFailure(IsRussian
                ? "Таймаут переключения. Попробуйте снова."
                : "Switch timed out. Try again.");
        }
        catch (TunOwnershipException)
        {
            ReportSwitchFailure(IsRussian
                ? "VPN адаптер занят другим экземпляром"
                : "TUN adapter owned by another instance");
        }
        catch (Exception ex)
        {
            _logger.Error("[VM] Reconnect failed ({ExceptionType})", ex.GetType().Name);
            ReportSwitchFailure();
        }
        finally
        {
            _isReconnecting = false;
            IsConnecting = false;
        }
    }
}
