using Avalonia;
using Serilog;
using System;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Services;
#if PLATFORM_WINDOWS
using System.Diagnostics;
using System.Security.Principal;
#endif

namespace VPNRouter.App;

sealed class Program
{
    public static bool StartMinimized { get; private set; }

    public static string? PendingUpdateWarning { get; set; }

    public static bool SafeMode { get; private set; }

    internal static string? PendingRouteAppPath { get; set; }

    internal static string? PendingRouteAppCategory { get; set; }

    internal static string? PendingUnrouteAppPath { get; set; }

    private static string? TryGetArgValue(string[] args, string flag)
    {
        for (int i = 0; i + 1 < args.Length; i++)
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (UnixOwnedProcessSignal.TryHandleHelper(args, out var helperExitCode))
        {
            Environment.ExitCode = helperExitCode;
            return;
        }

#if PLATFORM_WINDOWS
        if (args is ["--remove-zapret-service"])
        {
            if (!OperatingSystem.IsWindows() || ZapretRuntimeDirectory.TestRoot != null) return;
            try
            {
                var paths = ZapretServiceOwnership.Current();
                foreach (var name in SystemCleanup.ZapretServices)
                {
                    var action = paths.Remove(name, WindowsServiceRegistration.Open, dryRun: false);
                    Console.WriteLine($"{name}: {action.Outcome} {action.Detail}");
                    if (action.Outcome == CleanupOutcome.Skipped) Environment.ExitCode = 2;
                }
            }
            catch (Exception) { Environment.ExitCode = 1; }
            return;
        }
        if (args is ["--migrate-zapret"] or ["--migrate-zapret", _])
        {
            var result = ZapretLegacyServices.RepairAsync(Log.Logger, args.Length == 2 ? args[1] : null).GetAwaiter().GetResult();
            if (result.Message != null)
            {
                Console.Error.WriteLine(result.Message);
                AppendLaunchDiagnostic("migrate-zapret", result.Message);
            }
            Environment.ExitCode = result.SafeForReboot ? (result.Message == null ? 0 : 2) : 1;
            if (Environment.ExitCode != 0)
                AppendLaunchDiagnostic("migrate-zapret", $"exited with code {Environment.ExitCode} (safeForReboot={result.SafeForReboot})");
            return;
        }
#endif
        VPNRouter.Core.Services.CrashReporter.Install();

        StartMinimized = args.Contains("--minimized");
        SafeMode = args.Contains("--safe");
        VPNRouter.App.Services.AppAutomationDriver.ParseArgs(args);

        VPNRouter.Core.Services.SafeMode.Enabled = SafeMode;

        if (SafeMode)
            BackupConfigBeforeSafeMode();

        if (args.Contains("--reset"))
            ResetConfigAndExit();

#if PLATFORM_WINDOWS
        if (OperatingSystem.IsWindows() && !IsAdmin())
        {
            RelaunchElevated(args);
            return;
        }
        if (!RunInstallHealthCheck(AppContext.BaseDirectory, () =>
            {
                AppendLaunchDiagnostic("self-repair", "starting verified-release repair from install health check");
                Services.SelfRepair.Run();
            })) return;
#endif

        var directoriesReady = InitializeLogging();
        if (OperatingSystem.IsLinux() && !Services.SingleInstance.TryAcquireOrSignal(Log.Logger))
            return;

        RecordLaunchAttempt();

#if PLATFORM_WINDOWS
        PendingUpdateWarning = ZapretLegacyServices.RetryAsync(Log.Logger).GetAwaiter().GetResult().Message;
        HealServiceBinPath();

        if (!HandleRouteAppArguments(args))
            return;

        if (!VPNRouter.App.Services.SingleInstance.TryAcquireOrSignal(Serilog.Log.Logger))
            return;
#endif

        // No settings writes or migrations until the normal load in the main window.
        if (directoriesReady && !SafeMode)
            RealSettingsStore.Instance.PrepareDesktopRead();

#if PLATFORM_WINDOWS
        // Only independent shell and toolkit setup may overlap this work.
        // App waits before loading the view model or starting any VPN activity.
        _startupCleanup = Task.Run(CleanUpOrphansAndHookProcessExit);
        try
        {
            if (VPNRouter.App.Services.ShortcutSelfHeal.EnsureTrampolineTarget())
            {
                try { Console.Error.WriteLine("[shortcut] Start Menu shortcut migrated to VPNRouter.GUI.exe (trampoline)"); }
                catch { }
            }
        }
        catch { }
#endif

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && AutostartHelper.EnsureCurrentPath(exe))
            {
                try { Console.Error.WriteLine($"[autostart] entry rewritten -> {exe}"); }
                catch { }
            }
        }
        catch { }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch
        {
            // Unhandled startup errors may terminate without running a finally.
            WaitForStartupCleanup();
            throw;
        }
        WaitForStartupCleanup();
    }

    private static Task? _startupCleanup;

    internal static void WaitForStartupCleanup()
    {
        _startupCleanup?.GetAwaiter().GetResult();
        _startupCleanup = null;
    }

    private static void BackupConfigBeforeSafeMode()
    {
        try
        {
            var cfg = VPNRouter.Core.AppPaths.ConfigYamlPath;
            if (System.IO.File.Exists(cfg))
            {
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                var backup = $"{cfg}.backup-before-safemode-{stamp}";
                if (!System.IO.File.Exists(backup))
                    System.IO.File.Copy(cfg, backup);
            }
        }
        catch { }
    }

    private static void ResetConfigAndExit()
    {
        try
        {
            if (!ConnectionReportConsent.ClearForCurrentUser())
                throw new IOException(Core.Localization.Strings.ReportsResetError);
            if (!BackgroundProbeConsent.ClearForCurrentUser())
                throw new IOException(Core.Localization.Strings.HelpProjectResetError);
            var backup = VPNRouter.Core.Services.SettingsLoader.ResetToDefaults();
            var msg = backup == null
                ? "VPNRouter config reset: no prior config existed, defaults written."
                : $"VPNRouter config reset complete.\r\nPrevious config backed up to: {backup}";
            Console.WriteLine(msg);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"VPNRouter --reset failed: {ex.Message}");
            Environment.Exit(1);
        }
        Environment.Exit(0);
    }

    private static bool InitializeLogging()
    {
        try
        {
            VPNRouter.Core.AppPaths.EnsureDirectories();
            Serilog.Log.Logger = new Serilog.LoggerConfiguration()
                .WriteTo.File(
                    System.IO.Path.Combine(VPNRouter.Core.AppPaths.LogsDir, "vpnrouter.log"),
                    rollingInterval: Serilog.RollingInterval.Day,
                    fileSizeLimitBytes: 50L * 1024 * 1024,
                    rollOnFileSizeLimit: true,
                    retainedFileCountLimit: 7)
                .WriteTo.Console()
                .CreateLogger();
            return true;
        }
        catch (Exception ex)
        {
            try { Console.Error.WriteLine($"[serilog] init failed: {ex.Message}"); } catch { }
            return false;
        }
    }

    private static void RecordLaunchAttempt()
    {
        try
        {
            var recoveryAction = VPNRouter.Core.Services.LaunchFailureCounter.RecommendAction();
            if (recoveryAction != "none")
            {
                DispatchLaunchRecovery(recoveryAction);
            }
            VPNRouter.Core.Services.LaunchFailureCounter.IncrementOnStartup();
        }
        catch (Exception ex)
        {
            AppendLaunchDiagnostic("launch-counter", $"Launch failure tracking error: {ex.Message}");
        }
    }

    internal static void AppendLaunchDiagnostic(string category, string message)
    {
        var safeMessage = VPNRouter.Core.Services.Diagnostics.DiagnosticsRedactor.RedactLogText(message ?? string.Empty);
        try { Console.Error.WriteLine($"[{category}] {safeMessage}"); } catch { }
        try { Log.Warning("[{Category}] {Message}", category, safeMessage); } catch { }
        try
        {
            var logDir = VPNRouter.Core.AppPaths.LogsDir;
            System.IO.Directory.CreateDirectory(logDir);
            var logPath = System.IO.Path.Combine(logDir, "vpnrouter-launch-error.log");
            System.IO.File.AppendAllText(logPath, $"[{DateTime.UtcNow:O}] [{category}] {safeMessage}{Environment.NewLine}");
        }
        catch { }
    }

#if PLATFORM_WINDOWS
    private static void RelaunchElevated(string[] args)
    {
        Exception? elevationError = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath!,
                Arguments = string.Join(" ", args.Select(a => $"\"{a}\"")),
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            elevationError = ex;
        }

        if (elevationError != null)
        {
            var msg =
                "VPNRouter failed to elevate to administrator.\r\n" +
                $"Reason: {elevationError.GetType().Name}: {elevationError.Message}\r\n" +
                "Try: right-click VPNRouter.App.exe → Run as administrator.";
            try
            {
                var crashPath = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "VPNRouter", "logs", "vpnrouter-launch-error.log");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(crashPath)!);
                System.IO.File.AppendAllText(crashPath, $"[{DateTime.Now:O}] {msg}\r\n");
            }
            catch { }
            try { Console.Error.WriteLine(msg); } catch { }
        }
    }

    private static void HealServiceBinPath()
    {
        try
        {
            var healResult = VPNRouter.App.Services.WindowsServiceHelper.EnsureCurrentBinPath();
            if (!healResult.Success
                || healResult.Message.StartsWith("binPath updated", StringComparison.OrdinalIgnoreCase))
            {
                try { Console.Error.WriteLine($"[service-heal] {healResult.Message}"); }
                catch { }
            }
        }
        catch { }
    }

    internal static bool RunInstallHealthCheck(string applicationDir, Action startRepair)
    {
        try
        {
            var appDir = System.IO.Path.TrimEndingDirectorySeparator(applicationDir);
            var health = Services.InstallHealthCheck.Check(appDir);
            var installDir = UpdateBackup.SnapshotInstallDirectory(appDir);
            var failureMarkerPresent = UpdateBackup.HasApplicationFailureMarker(appDir);

            if (!health.IsHealthy || failureMarkerPresent)
            {
                var trigger = failureMarkerPresent
                    ? $"Update helper .update-failed marker present ({UpdateBackup.ReadApplicationFailureMarker(appDir)})"
                    : health.Diagnostic;
                AppendLaunchDiagnostic("health", $"{trigger} -- attempting local rollback first");

                var rollback = Services.WindowsRollbackRelaunch.BeginAfterExit(appDir, out var handedOff);

                if (handedOff || rollback.Restored)
                {
                    AppendLaunchDiagnostic("health", $"rollback accepted (handedOff={handedOff}, restored={rollback.Restored}): {rollback.Reason}");
                    return false;
                }

                if (rollback.RelaunchRejected)
                {
                    Environment.ExitCode = 1;
                    AppendLaunchDiagnostic("health", $"rollback refused: {rollback.Reason}");
                    return false;
                }

                if (rollback.OperationInProgress)
                {
                    AppendLaunchDiagnostic("health", $"rollback deferred: {rollback.Reason} -- not starting concurrent SelfRepair");
                    return false;
                }

                AppendLaunchDiagnostic("health", $"rollback declined: {rollback.Reason} -- falling back to SelfRepair");
                // A flat install or a missing snapshot can also need protected repair.
                var mustRepair = rollback.SnapshotExhausted || rollback.NeedsCompatibleRepair ||
                    RollbackConfigCompatibility.RequiresHysteriaPinSupport(Core.AppPaths.ConfigYamlPath);
                var plan = VPNRouter.App.Services.SelfRepair.Plan();
                if (plan.ShouldRun)
                {
                    try
                    {
                        AppendLaunchDiagnostic("health", $"invoking SelfRepair ({plan.Reason})");
                        startRepair();
                        return false;
                    }
                    catch (Exception ex) when (mustRepair)
                    {
                        AppendLaunchDiagnostic("health", $"could not start required repair: {ex.Message}");
                        Environment.ExitCode = 1;
                        return false;
                    }
                }
                AppendLaunchDiagnostic("health", $"self-repair declined: {plan.Reason}");
                if (mustRepair)
                {
                    Environment.ExitCode = 1;
                    return false;
                }
            }
            else
            {
                if (installDir != null)
                {
                    var cleanupGeneration =
                        VPNRouter.Core.Services.UpdateBackup.GetSnapshotGeneration(installDir);
                    if (cleanupGeneration is not null)
                    {
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            try
                            {
                                System.Threading.Thread.Sleep(TimeSpan.FromSeconds(30));
                                VPNRouter.Core.Services.UpdateBackup.DeleteSnapshot(
                                    installDir,
                                    cleanupGeneration);
                            }
                            catch { }
                        });
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppendLaunchDiagnostic("health", $"check failed: {ex.Message}");
        }


        return true;
    }

    private static bool HandleRouteAppArguments(string[] args)
    {
        var routeAppPath = TryGetArgValue(args, "--route-app");
        if (routeAppPath != null)
        {
            var routeAppCategory = TryGetArgValue(args, "--category");
            if (VPNRouter.App.Services.SingleInstance.TrySendRouteAppToRunningInstance(routeAppPath, routeAppCategory, Serilog.Log.Logger))
                return false;
            PendingRouteAppPath = routeAppPath;
            PendingRouteAppCategory = routeAppCategory;
        }

        var unrouteAppPath = TryGetArgValue(args, "--unroute-app");
        if (unrouteAppPath != null)
        {
            if (VPNRouter.App.Services.SingleInstance.TrySendUnrouteAppToRunningInstance(unrouteAppPath, Serilog.Log.Logger))
                return false;
            PendingUnrouteAppPath = unrouteAppPath;
        }


        return true;
    }

    private static void CleanUpOrphansAndHookProcessExit()
    {
        try { SingBoxFeatures.Prewarm(); } catch { }

        try { OrphanCleanup.KillOrphans(); } catch { }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                CleanupWindowsOrphanedRules();
            }
            else if (OperatingSystem.IsMacOS())
            {
                VPNRouter.Core.Platform.macOS.MacFirewallManager.TryCleanupOrphanedRulesSafe(Serilog.Log.Logger);
            }
            else if (OperatingSystem.IsLinux())
            {
                VPNRouter.Core.Platform.Linux.LinuxFirewallManager.TryCleanupOrphanedRulesSafe(Serilog.Log.Logger);
            }
        }
        catch { }

        try
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try
                {
                    if (OperatingSystem.IsWindows())
                        CleanupWindowsOrphanedRules();
                }
                catch { }
            };
        }
        catch { }
    }

    private static void CleanupWindowsOrphanedRules()
    {
        using var reservation = new TunOwnershipLock();
        if (reservation.TryReserveForCleanup())
            FirewallManager.TryCleanupOrphanedRulesSafe(Serilog.Log.Logger);
    }

#endif

#if PLATFORM_WINDOWS
    private static bool IsAdmin()
    {
        if (!OperatingSystem.IsWindows()) return true;
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }
#endif

    private static void DispatchLaunchRecovery(string action)
    {
        switch (action)
        {
            case "self-repair":
#if PLATFORM_WINDOWS
                try
                {
                    var plan = VPNRouter.App.Services.SelfRepair.Plan(Log.Logger);
                    if (plan.ShouldRun)
                    {
                        AppendLaunchDiagnostic("launch-counter", "3 strikes -- triggering SelfRepair (web reinstall)");
                        VPNRouter.App.Services.SelfRepair.Run(Log.Logger);
                        Environment.Exit(0);
                    }
                    AppendLaunchDiagnostic("launch-counter", $"self-repair declined: {plan.Reason}");
                }
                catch (Exception ex)
                {
                    AppendLaunchDiagnostic("launch-counter", $"self-repair dispatch failed: {ex.Message}");
                }
#else
                AppendLaunchDiagnostic("launch-counter", "self-repair tier reached but only implemented on Windows");
#endif
                break;

            case "config-reset":
                try
                {
                    var cfg = VPNRouter.Core.AppPaths.ConfigYamlPath;
                    if (System.IO.File.Exists(cfg))
                    {
                        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                        var aside = $"{cfg}.crash-recovery-{stamp}";
                        System.IO.File.Move(cfg, aside);
                        AppendLaunchDiagnostic("launch-counter", $"5 strikes -- config moved aside to {aside}, fresh defaults will be created");
                    }
                }
                catch (Exception ex)
                {
                    AppendLaunchDiagnostic("launch-counter", $"config-reset failed: {ex.Message}");
                }
                break;

            case "safe-mode-prompt":
                try
                {
                    var msg =
                        "VPNRouter has failed to start 7 times in a row.\r\n" +
                        "Try the manual recovery script:\r\n" +
                        "  iwr -useb https://vpn.ninitux.com/repair.cmd | iex\r\n" +
                        "Or relaunch with --safe to bypass user config.";
                    AppendLaunchDiagnostic("safe-mode-prompt", msg);
                }
                catch (Exception ex)
                {
                    AppendLaunchDiagnostic("launch-counter", $"safe-mode-prompt failed: {ex.Message}");
                }
                break;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>();
#if AVALONIA_WIN32
        builder.UseWin32().UseSkia().UseHarfBuzz();
#elif AVALONIA_NATIVE
        builder.UseAvaloniaNative().UseSkia().UseHarfBuzz();
#elif AVALONIA_X11
        Services.LinuxFontShaper.Prepare();
        builder.UseX11().UseSkia().UseHarfBuzz();
#endif
#if PLATFORM_WINDOWS && AVALONIA_WIN32
        // Windows 10 1809 / Server 2019 can fail fast inside dcomp.dll when a
        // flyout gives way to a dialog. Keep ANGLE but avoid DirectComposition
        // on that build. Newer Windows keeps Avalonia's default compositor.
        if (OperatingSystem.IsWindows() && Environment.OSVersion.Version.Build == 17763)
            builder.With(new Win32PlatformOptions
            {
                CompositionMode = [Win32CompositionMode.RedirectionSurface]
            });
#endif
        return builder
            .WithInterFont()
            .AfterSetup(_ => VPNRouter.App.Services.UiExceptionGuard.Install())
            .LogToTrace();
    }
}
