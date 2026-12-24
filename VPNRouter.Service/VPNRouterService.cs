using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Net.NetworkInformation;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Service;

public class VPNRouterService : BackgroundService
{
    private readonly ILogger<VPNRouterService> _logger;
    private readonly ISettingsStore _store;
    private VpnEngine? _engine;
    private readonly ZapretManager _zapret;
    private readonly Action<string, EventLogEntryType> _writeLifecycleEvent;
    private readonly CancellationTokenRegistration _stoppingRegistration;
    private TgProxyManager? _tgProxy;

    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private readonly CancellationTokenSource _reloadLifetime = new();
    private AppSettings? _currentSettings;
    private string? _acceptedRejectionRevision;
    private readonly HashSet<Guid> _usedApplyRequests = [];

    private readonly TaskCompletionSource _startupComplete = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private const string EventSourceName = "VPNRouter";
    private const string EventLogName = "Application";

    public VPNRouterService(ILogger<VPNRouterService> logger, ISettingsStore? store = null,
        IHostApplicationLifetime? lifetime = null)
        : this(logger, store, lifetime?.ApplicationStopping ?? default, new ZapretManager(Serilog.Log.Logger), WriteEventLog)
    {
        EnsureEventSource();
    }

    internal VPNRouterService(ILogger<VPNRouterService> logger, ISettingsStore? store, CancellationToken stopping,
        ZapretManager zapret, Action<string, EventLogEntryType> writeLifecycleEvent)
    {
        _zapret = zapret;
        _writeLifecycleEvent = writeLifecycleEvent;
        _logger = logger;
        _store = store ?? RealSettingsStore.Instance;
        // WindowsServiceLifetime signals ApplicationStopping synchronously in its SCM stop handler.
        // Keep that handler pending while this service still owns a live helper.
        _stoppingRegistration = stopping.Register(WaitForZapretShutdown);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("[Service] ExecuteAsync started");

        try
        {
            AppPaths.VerifyLocalSystemSettings();
            await ZapretLegacyServices.RetireAsync(Serilog.Log.Logger, stoppingToken);

            _acceptedRejectionRevision = SubscriptionRejectionJournal.ForStore(_store)?.CaptureRevision();
            var rejected = ReadPreviouslyRejectedSettings();
            _currentSettings = rejected == null
                ? _store.Load()
                : SettingsLoader.ParseLiveCandidate(rejected) ?? new AppSettings().EnsureSane();
            var settings = _currentSettings;
            _logger.LogInformation("[Service] Config loaded");

            if (!string.IsNullOrWhiteSpace(_store.ConsumeRecoveryNotice()))
            {
                const string recoveryStatus = "[Service] Settings recovery used defaults";
                _logger.LogWarning(recoveryStatus);
                WriteEventLog(recoveryStatus, EventLogEntryType.Warning);
            }

            _store.WatchRevisions((candidate, revision) => _ = ApplyWatchedSettingsAsync(candidate, revision));

            TryMigrateDependencies();

            // Arm persistent Super-strict WFP guard immediately before network comes up.
            if (SuperStrictPolicy.IsEnabled(settings))
            {
                try
                {
                    using var bootGuard = VPNRouter.Core.Platform.PlatformServices.CreateFirewallFactory(Serilog.Log.Logger)();
                    if (bootGuard is VPNRouter.Core.Interfaces.ISuperStrictFirewall ss)
                    {
                        var res = ss.ApplySuperStrict(VpnEngine.BuildSuperStrictGuardSpec(settings, configJson: null, Serilog.Log.Logger));
                        _logger.LogInformation("[Service] Boot Super-strict guard applied={Applied} verified={Verified}", res.Applied, res.Verified);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[Service] Failed to arm boot Super-strict guard");
                }
            }

            await WaitForNetworkAsync(stoppingToken, TimeSpan.FromSeconds(30));

            if (settings.App.AutostartVpn)
            {
                await AutostartVpnAsync(settings, stoppingToken, retryRejected: rejected != null);
            }
            else
            {
                _logger.LogInformation("[Service] AutostartVpn=false, skipping VPN");
                _startupComplete.TrySetResult();
            }

            if (settings.App.AutostartZapret)
            {
                _ = AutostartZapretAsync(settings, stoppingToken);
            }

            if (settings.App.AutostartTgProxy)
            {
                _ = AutostartTgProxyAsync(settings, stoppingToken);
            }

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("[Service] Stop requested");
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "[Service] Fatal error");
            WriteEventLog($"Fatal error: {ex.Message}", EventLogEntryType.Error);
            throw;
        }
        finally
        {
            _startupComplete.TrySetResult();
        }
    }

    private static string? ReadPreviouslyRejectedSettings()
    {
        if (!Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService()) return null;
        var receipt = ServiceSettingsReceipt.Read(ServiceInstaller.ServiceName);
        return ServiceSettingsReceipt.ReadRejectedCandidate(receipt, () =>
            File.Exists(VPNRouter.Core.AppPaths.ConfigYamlPath) ? File.ReadAllText(VPNRouter.Core.AppPaths.ConfigYamlPath) : "");
    }

    private void TryMigrateDependencies()
    {
        try
        {
            var current = ServiceInstaller.GetDependencies();
            if (current != null &&
                current.Any(d => string.Equals(d, "Tcpip", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            _logger.LogInformation("[Service] Migrating: adding Tcpip/Dnscache/Dhcp dependencies");
            var result = ServiceInstaller.UpdateDependencies();
            _logger.LogInformation("[Service] Migration result: {Message}", result.Message);
            if (result.Success)
            {
                WriteEventLog(
                    "Added boot dependencies (Tcpip/Dnscache/Dhcp). Takes effect on next reboot.",
                    EventLogEntryType.Information);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Service] Dependency migration failed (non-fatal)");
        }
    }

    private async Task WaitForNetworkAsync(CancellationToken ct, TimeSpan timeout)
    {
        if (NetworkInterface.GetIsNetworkAvailable())
        {
            _logger.LogInformation("[Service] Network available");
            return;
        }

        _logger.LogInformation("[Service] Waiting for network (max {Sec}s)...", timeout.TotalSeconds);
        var deadline = DateTime.UtcNow + timeout;

        while (!NetworkInterface.GetIsNetworkAvailable() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(1000, ct);
        }

        if (NetworkInterface.GetIsNetworkAvailable())
            _logger.LogInformation("[Service] Network became available");
        else
            _logger.LogWarning("[Service] Network still unavailable after timeout, proceeding anyway");
    }

    private async Task AutostartVpnAsync(AppSettings settings, CancellationToken ct, bool retryRejected)
    {
        var journal = SubscriptionRejectionJournal.ForStore(_store);
        try
        {
            var allowPreTunnelRefresh = !SuperStrictPolicy.IsEnabled(settings);
            await SubscriptionResolver.ResolveAsync(settings, refreshFromNetwork: allowPreTunnelRefresh, Serilog.Log.Logger, ct,
                journal);
        }
        catch (Exception ex) when (ex is UnsupportedServerOptionException or UnsupportedSubscriptionChainException)
        {
            _logger.LogWarning("[Service] VPN autostart skipped: {Reason}", ex.Message);
            WriteEventLog(ex.Message, EventLogEntryType.Warning);
            _startupComplete.TrySetResult();
            return;
        }

        if (TunOwnershipLock.IsOwnedByAnyone())
        {
            _logger.LogInformation(
                "[Service] TUN already owned by another VPNRouter process. Entering watcher mode.");
            _startupComplete.TrySetResult();
            return;
        }

        _engine = VPNRouter.Core.Platform.PlatformServices
            .CreateVpnEngine(Serilog.Log.Logger);
        _engine.LaunchJournal = journal;
        _engine.RequireCompleteRuleSetsOnStart = retryRejected;
        _engine.ConfirmServiceReplacement = ServiceTunnelReadiness.WaitAsync;

        _engine.StatusChanged += msg =>
            _logger.LogInformation("[Service] {Status}", msg);
        _engine.RestartAttempted += (attempt, max) =>
            WriteEventLog($"sing-box restart attempt {attempt}/{max}", EventLogEntryType.Warning);
        _engine.Warning += msg =>
            _logger.LogWarning("[Service] {Warn}", msg);

        var vpnStarted = false;
        try
        {
            vpnStarted = await ResilientStarter.StartWithBackoffAsync(
                componentName: "VPN",
                startFn: innerCt => _engine.StartAsync(settings, innerCt, skipVpnConflictCheck: false, restoreAcceptedImport: true),
                logger: Serilog.Log.Logger,
                ct: ct);

            if (!vpnStarted)
            {
                _logger.LogError(
                    "[Service] VPN autostart failed after retries. Not retrying further — " +
                    "Zapret/TgProxy will still attempt to start.");
                WriteEventLog(
                    "VPN autostart failed after retries",
                    EventLogEntryType.Error);
            }
        }
        catch (TunOwnershipException)
        {
            _logger.LogInformation(
                "[Service] TUN adapter acquired by another process mid-start — " +
                "entering watcher mode.");
        }
        catch (TunnelLaunchRejectedException)
        {
            _logger.LogWarning("[Service] Subscription launch admission changed; VPN autostart stopped.");
        }

        _startupComplete.TrySetResult();

        if (vpnStarted)
        {
            WriteEventLog(
                $"VPN started — profile: {_engine.ActiveProfileName}, PID: {_engine.SingBoxPid}",
                EventLogEntryType.Information);
        }
    }

    internal async Task AutostartZapretAsync(AppSettings settings, CancellationToken ct, int[]? backoffSeconds = null)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _reloadLifetime.Token);
        ct = lifetime.Token;
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!ZapretUpdater.IsInstalled())
            {
                _logger.LogWarning("[Service] Zapret not installed, skipping autostart");
                return;
            }

            var strategyName = settings.App.ZapretStrategy ?? "multisplit";
            ZapretStrategy? installedStrategy = null;
            string args;

            if (strategyName == "custom")
            {
                args = settings.App.ZapretCustomArgs;
            }
            else if (strategyName == "multisplit" || strategyName == "fake+multisplit")
            {
                args = ZapretManager.BuildLegacyArgs(strategyName);
            }
            else
            {
                var strategies = ZapretUpdater.ParseStrategies();
                installedStrategy = strategies.FirstOrDefault(s => s.Name == strategyName);
                args = installedStrategy?.Arguments ?? ZapretManager.BuildLegacyArgs("multisplit");
            }

            var started = await ResilientStarter.StartWithBackoffAsync(
                componentName: "Zapret",
                startFn: async token =>
                {
                    if (installedStrategy?.BatPath is string path) _zapret.StartFromBat(path, args);
                    else _zapret.Start(args);
                    if (_zapret.IsRunning)
                        await Task.Delay(ZapretManager.ImmediateExitWindow, token);
                    if (!_zapret.IsRunning)
                        throw new InvalidOperationException("Zapret startup could not confirm a running helper.");
                },
                backoffSeconds: backoffSeconds,
                logger: Serilog.Log.Logger,
                ct: ct);

            ct.ThrowIfCancellationRequested();
            if (started && _zapret.Pid is int pid)
            {
                _logger.LogInformation("[Service] Zapret started [{Strategy}] (PID {Pid})",
                    strategyName, pid);
                _writeLifecycleEvent($"Zapret started: {strategyName}", EventLogEntryType.Information);
            }
            else
            {
                _logger.LogError("[Service] Zapret autostart could not confirm a running helper");
                _writeLifecycleEvent(
                    $"Zapret autostart could not confirm a running helper ({strategyName})",
                    EventLogEntryType.Error);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Service] Zapret autostart failed");
        }
    }

    private async Task AutostartTgProxyAsync(AppSettings settings, CancellationToken ct)
    {
        _logger.LogInformation("[Service] AutostartTgProxyAsync: entered");
        try
        {
            if (!TgProxyUpdater.IsInstalled(Serilog.Log.Logger))
            {
                var runtimeFilesPresent = TgProxyUpdater.HasRuntimeFiles();
                _logger.LogWarning(
                    runtimeFilesPresent
                        ? "[Service] TgProxy runtime files are present but Python or dependencies are missing or outdated, skipping autostart"
                        : "[Service] TgProxy not installed, skipping autostart");
                WriteEventLog(
                    runtimeFilesPresent
                        ? "TgProxy autostart skipped: Python or dependencies are missing or outdated. " +
                          "Open the Telegram tab in the desktop app and click Update."
                        : "TgProxy autostart skipped: tg-ws-proxy is not installed. " +
                          "Open the Telegram tab in the desktop app and click Install.",
                    EventLogEntryType.Warning);
                return;
            }

            var port = settings.App.TgProxyPort > 0 ? settings.App.TgProxyPort : 1443;
            var secret = settings.App.TgProxySecret;

            if (string.IsNullOrWhiteSpace(secret))
            {
                _logger.LogWarning("[Service] TgProxy secret not configured, skipping");
                WriteEventLog(
                    "TgProxy autostart skipped: tg_proxy_secret is empty in config.yaml. " +
                    "Toggle the autostart checkbox once in v2.31.10-r5+ to auto-generate, " +
                    "or click Start in the Telegram tab to generate via the older path.",
                    EventLogEntryType.Warning);
                return;
            }

            _logger.LogInformation(
                "[Service] AutostartTgProxyAsync: secret configured (len {SecretLen}), port {Port} chosen, handing to ResilientStarter",
                secret.Length, port);

            _tgProxy = new TgProxyManager(Serilog.Log.Logger);

            var started = await ResilientStarter.StartWithBackoffAsync(
                componentName: "TgProxy",
                startFn: () => _tgProxy.Start(port, secret),
                logger: Serilog.Log.Logger,
                ct: ct);

            if (started)
            {
                _logger.LogInformation("[Service] TgProxy started on port {Port} (PID {Pid})",
                    port, _tgProxy.Pid);
                WriteEventLog($"TgProxy started on port {port}", EventLogEntryType.Information);
            }
            else
            {
                _logger.LogError("[Service] TgProxy autostart failed after retries");
                WriteEventLog(
                    $"TgProxy autostart failed after retries (port {port})",
                    EventLogEntryType.Error);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Service] TgProxy autostart failed");
        }
    }

    private async Task ApplyWatchedSettingsAsync(AppSettings? newSettings, string revision)
    {
        var ct = _reloadLifetime.Token;
        try
        {
            await _startupComplete.Task.WaitAsync(ct);
            await _reloadGate.WaitAsync(ct);
            try
            {
                var engine = _engine;
                if (engine?.HasActiveTunnel != true) return;
                // A previous timer may have delivered an older snapshot after this file changed.
                AppPaths.VerifyLocalSystemSettings();
                var latest = File.ReadAllText(AppPaths.ConfigYamlPath);
                if (SettingsLoader.GetRevision(latest) != revision) return;

                var journal = SubscriptionRejectionJournal.ForStore(_store);
                var rejectionRevision = journal?.CaptureRevision();
                if (!ServiceSettingsReceipt.TryAdmitWatchedApply(latest, _usedApplyRequests,
                        Environment.ProcessId, _acceptedRejectionRevision, rejectionRevision))
                {
                    _logger.LogInformation("[Service] Ignoring deferred settings or a stale Apply request");
                    return;
                }

                bool MayReplaceTunnel()
                {
                    if (ct.IsCancellationRequested) return false;
                    AppPaths.VerifyLocalSystemSettings();
                    return SettingsLoader.GetRevision(File.ReadAllText(AppPaths.ConfigYamlPath)) == revision &&
                        journal?.CaptureRevision() == rejectionRevision;
                }

                var applied = false;
                try
                {
                    var retired = newSettings != null && journal?.RetireRevokedCaches(newSettings) == true;
                    applied = newSettings != null && !retired && MayReplaceTunnel() &&
                        await engine.ApplyGuardedSettingsAsync(newSettings, MayReplaceTunnel, ct);
                }
                finally
                {
                    if (!ct.IsCancellationRequested && engine == _engine)
                    {
                        if (applied) _currentSettings = newSettings;
                        if (Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService())
                            ServiceSettingsReceipt.Publish(ServiceInstaller.ServiceName, revision, applied);
                        if (applied) _acceptedRejectionRevision = rejectionRevision;
                    }
                }
                _logger.LogInformation("[Service] Live settings apply {Result}", applied ? "succeeded" : "rejected");
            }
            finally { _reloadGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning("[Service] Live settings apply refused: {Reason}", ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("[Service] Live settings apply failed ({ErrorType})", ex.GetType().Name);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("[Service] Stopping...");
        _writeLifecycleEvent("VPN Router service stopping", EventLogEntryType.Information);

        _reloadLifetime.Cancel();
        var zapretStopped = _zapret.StopForServiceAsync();
        try { _store.StopWatching(); } catch { }

        try
        {
            await Task.WhenAny(_startupComplete.Task, Task.Delay(15000, cancellationToken));
        }
        catch (OperationCanceledException) { }

        try { _engine?.DisposeOwnedSession(); }
        catch (Exception ex) { _logger.LogWarning(ex, "[Service] Owned VPN session shutdown failed (non-fatal)"); }
        await zapretStopped;
        try { _tgProxy?.Stop(); }
        catch (Exception ex) { _logger.LogWarning(ex, "[Service] _tgProxy.Stop failed (non-fatal)"); }
        try { _tgProxy?.Dispose(); }
        catch (Exception ex) { _logger.LogWarning(ex, "[Service] _tgProxy.Dispose failed (non-fatal)"); }

        await base.StopAsync(cancellationToken);
        _logger.LogInformation("[Service] Stopped");
        _writeLifecycleEvent("VPN Router service stopped", EventLogEntryType.Information);
    }

    private void WaitForZapretShutdown() => _zapret.StopForServiceAsync().GetAwaiter().GetResult();

    public override void Dispose()
    {
        try { _reloadLifetime.Cancel(); } catch { }
        WaitForZapretShutdown();
        _stoppingRegistration.Dispose();
        base.Dispose();
    }

    private static void EnsureEventSource()
    {
        try
        {
            if (!EventLog.SourceExists(EventSourceName))
                EventLog.CreateEventSource(EventSourceName, EventLogName);
        }
        catch { }
    }

    private static void WriteEventLog(string message, EventLogEntryType type)
    {
        try { EventLog.WriteEntry(EventSourceName, message, type); }
        catch { }
    }
}
