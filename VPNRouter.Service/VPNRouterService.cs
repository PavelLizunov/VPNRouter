using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Net.NetworkInformation;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Service;

public class VPNRouterService : BackgroundService
{
    private readonly ILogger<VPNRouterService> _logger;
    private readonly ISettingsStore _store;
    private VpnEngine? _engine;
    private readonly ZapretManager _zapret;
    private readonly Action<string, EventLogEntryType> _writeStopEvent;
    private readonly CancellationTokenRegistration _stoppingRegistration;
    private TgProxyManager? _tgProxy;

    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private readonly CancellationTokenSource _reloadLifetime = new();
    private AppSettings? _currentSettings;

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
        ZapretManager zapret, Action<string, EventLogEntryType> writeStopEvent)
    {
        _zapret = zapret;
        _writeStopEvent = writeStopEvent;
        _logger = logger;
        _store = store ?? RealSettingsStore.Instance;
        // WindowsServiceLifetime signals ApplicationStopping synchronously in its SCM stop handler.
        // Keep that handler pending while this service still owns a live helper.
        _stoppingRegistration = stopping.Register(WaitForZapretShutdown);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("[Service] ExecuteAsync started");
        await ZapretLegacyServices.RetireAsync(Serilog.Log.Logger, stoppingToken);

        try
        {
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
        using var hostRegistration = MainServiceRegistration.CurrentHost();
        var receipt = hostRegistration == null ? null : ServiceSettingsReceipt.Read(hostRegistration.Name);
        return ServiceSettingsReceipt.ReadRejectedCandidate(receipt, () =>
            File.Exists(VPNRouter.Core.AppPaths.ConfigYamlPath) ? File.ReadAllText(VPNRouter.Core.AppPaths.ConfigYamlPath) : "");
    }

    private void TryMigrateDependencies()
    {
        try
        {
            using var service = MainServiceRegistration.CurrentHost();
            if (service == null) return;
            var current = ServiceInstaller.GetDependencies(service.Name);
            if (current != null &&
                current.Any(d => string.Equals(d, "Tcpip", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            _logger.LogInformation("[Service] Migrating: adding Tcpip/Dnscache/Dhcp dependencies");
            var result = ServiceInstaller.UpdateDependencies(service.Name);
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
        _engine = VPNRouter.Core.Platform.PlatformServices
            .CreateVpnEngine(Serilog.Log.Logger);
        _engine.RequireCompleteRuleSetsOnStart = retryRejected;
        _engine.ConfirmServiceReplacement = ServiceTunnelReadiness.WaitAsync;

        _engine.StatusChanged += msg =>
            _logger.LogInformation("[Service] {Status}", msg);
        _engine.RestartAttempted += (attempt, max) =>
            WriteEventLog($"sing-box restart attempt {attempt}/{max}", EventLogEntryType.Warning);
        _engine.Warning += msg =>
            _logger.LogWarning("[Service] {Warn}", msg);

        await SubscriptionResolver.ResolveAsync(
            settings,
            refreshFromNetwork: !SuperStrictPolicy.IsEnabled(settings),
            Serilog.Log.Logger,
            ct);

        if (TunOwnershipLock.IsOwnedByAnyone())
        {
            _logger.LogInformation(
                "[Service] TUN already owned by another VPNRouter process — " +
                "entering watcher mode, will not contend for sing-box.");
            _startupComplete.TrySetResult();
            return;
        }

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

        _startupComplete.TrySetResult();

        if (vpnStarted)
        {
            WriteEventLog(
                $"VPN started — profile: {_engine.ActiveProfileName}, PID: {_engine.SingBoxPid}",
                EventLogEntryType.Information);
        }
    }

    private async Task AutostartZapretAsync(AppSettings settings, CancellationToken ct)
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
                startFn: () =>
                {
                    if (installedStrategy?.BatPath is string path) _zapret.StartFromBat(path, args);
                    else _zapret.Start(args);
                },
                logger: Serilog.Log.Logger,
                ct: ct);

            if (started)
            {
                _logger.LogInformation("[Service] Zapret started [{Strategy}] (PID {Pid})",
                    strategyName, _zapret.Pid);
                WriteEventLog($"Zapret started: {strategyName}", EventLogEntryType.Information);
            }
            else
            {
                _logger.LogError("[Service] Zapret autostart failed after retries");
                WriteEventLog(
                    $"Zapret autostart failed after retries ({strategyName})",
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
                _logger.LogWarning("[Service] TgProxy not installed, skipping autostart");
                WriteEventLog(
                    "TgProxy autostart skipped: tg-ws-proxy is not installed. " +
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
                var latest = File.ReadAllText(VPNRouter.Core.AppPaths.ConfigYamlPath);
                if (SettingsLoader.GetRevision(latest) != revision) return;

                var applied = false;
                try
                {
                    applied = newSettings != null && await engine.ApplyAsync(newSettings, ct);
                }
                finally
                {
                    if (!ct.IsCancellationRequested && engine == _engine)
                    {
                        if (applied) _currentSettings = newSettings;
                        if (Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService())
                        {
                            using var service = MainServiceRegistration.CurrentHost();
                            if (service != null) ServiceSettingsReceipt.Publish(service.Handle, revision, applied);
                        }
                    }
                }
                _logger.LogInformation("[Service] Live settings apply {Result}", applied ? "succeeded" : "rejected");
            }
            finally { _reloadGate.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger.LogWarning("[Service] Live settings apply failed ({ErrorType})", ex.GetType().Name);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("[Service] Stopping...");
        _writeStopEvent("VPN Router service stopping", EventLogEntryType.Information);

        _reloadLifetime.Cancel();
        var zapretStopped = _zapret.StopForServiceAsync();
        try { _store.StopWatching(); } catch { }

        try
        {
            await Task.WhenAny(_startupComplete.Task, Task.Delay(15000, cancellationToken));
        }
        catch (OperationCanceledException) { }

        try { _engine?.Stop(); }
        catch (Exception ex) { _logger.LogWarning(ex, "[Service] _engine.Stop failed (non-fatal)"); }
        try { _engine?.Dispose(); }
        catch (Exception ex) { _logger.LogWarning(ex, "[Service] _engine.Dispose failed (non-fatal)"); }
        await zapretStopped;
        try { _tgProxy?.Stop(); }
        catch (Exception ex) { _logger.LogWarning(ex, "[Service] _tgProxy.Stop failed (non-fatal)"); }
        try { _tgProxy?.Dispose(); }
        catch (Exception ex) { _logger.LogWarning(ex, "[Service] _tgProxy.Dispose failed (non-fatal)"); }

        await base.StopAsync(cancellationToken);
        _logger.LogInformation("[Service] Stopped");
        _writeStopEvent("VPN Router service stopped", EventLogEntryType.Information);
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
