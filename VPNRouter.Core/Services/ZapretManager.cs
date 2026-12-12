using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Serilog;

namespace VPNRouter.Core.Services;

public class ZapretManager : IDisposable
{
    private readonly ILogger _logger;
    private readonly IProcessRunner _runner;
    private readonly object _processGate = new();
    private IProcessHandle? _handle;
    private Action? _restartStrategy;
    private bool _disposed;
    private Task? _serviceStop;
    internal TimeSpan ServiceStopRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    internal static IProcessRunner Runner { get; set; } = new ProcessRunner();

    internal Func<bool> HasDriverConflict { get; init; } = ZapretActions.HasDriverConflict;
    internal Func<int?, bool> HasCompetingHelper { get; init; } = CheckCompetingHelper;

    internal bool HasOwnedProcess
    {
        get { lock (_processGate) return _handle != null && _handle.QueryHasExited() != true; }
    }

    public bool IsRunning => Pid.HasValue;
    public int? Pid
    {
        get { lock (_processGate) return _handle is { } handle && handle.QueryHasExited() == false ? handle.Pid : null; }
    }

    public ZapretEdition Edition { get; }

    public static bool IsWinwsRunning() => IsWinwsRunning(ZapretEdition.V1);

    public static bool IsWinwsRunning(ZapretEdition edition) => GetWinwsPid(edition).HasValue;

    internal static bool AnyHelperRunning() =>
        OperatingSystem.IsWindows() && ZapretRuntimeDirectory.TestRoot == null && AnyHelperRunning(null);

    private static bool AnyHelperRunning(int? ownedPid) =>
        ProcessQuery.AnyAliveExcept("winws", ownedPid) || ProcessQuery.AnyAliveExcept("winws2", ownedPid);

    private static bool CheckCompetingHelper(int? ownedPid)
    {
        if (!OperatingSystem.IsWindows() || ZapretRuntimeDirectory.TestRoot != null) return false;
        if (AnyHelperRunning(ownedPid)) return true;
        try
        {
            using var service = WindowsServiceRegistration.Open(ZapretServiceOwnership.Service, false);
            // A start-pending service can own the runtime before its PID is visible.
            return service?.IsActive == true;
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }

    public static int? WinwsPid => GetWinwsPid(ZapretEdition.V1);

    public static int? GetWinwsPid(ZapretEdition edition)
    {
        if (!OperatingSystem.IsWindows() || !ZapretUpdater.IsInstalled(edition)) return null;
        var expected = Path.Combine(
            ZapretUpdater.GetPackageDisplayPath(edition),
            "bin",
            ZapretEditionSpec.ExecutableName(edition));
        var processes = Process.GetProcessesByName(ZapretEditionSpec.ProcessName(edition));
        try
        {
            foreach (var process in processes)
                if (ProcessOwnership.IsSamePath(ProcessOwnership.ImagePathOf(process), expected)) return process.Id;
            return null;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    public event Action? ImmediateExitDetected;

    public static readonly TimeSpan ImmediateExitWindow = TimeSpan.FromSeconds(2);

    public ZapretManager(ILogger? logger = null, IProcessRunner? runner = null)
        : this(ZapretEdition.V1, logger, runner)
    {
    }

    public ZapretManager(ZapretEdition edition, ILogger? logger = null, IProcessRunner? runner = null)
    {
        Edition = edition;
        _logger = logger ?? Log.Logger;
        _runner = runner ?? Runner;
    }

    public void StartFromBat(string batPath, string parsedArgs) => StartInstalledStrategy(batPath);

    private void StartInstalledStrategy(string batPath) =>
        ZapretRuntimeDirectory.WithPackage(Edition, _ => StartWinws(ResolveInstalledStrategyArguments(batPath, Edition),
            () => StartInstalledStrategy(batPath)));

    public static string[] ResolveInstalledStrategyArguments(string batPath, ZapretEdition edition = ZapretEdition.V1) =>
        ExpandArguments(FindInstalledStrategy(batPath, edition).Arguments, fromPackage: true, edition);

    private static ZapretStrategy FindInstalledStrategy(string batPath, ZapretEdition edition)
    {
        // Resolve the current installed strategy even when the caller has cached its arguments.
        var fullPath = Path.GetFullPath(batPath);
        return ZapretUpdater.ParseStrategies(edition).FirstOrDefault(strategy =>
            string.Equals(strategy.BatPath, fullPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("Select a strategy from the installed Zapret package.", nameof(batPath));
    }

    internal Action PrepareStrategyStart(string? batPath, string args, bool verifyPackage = false) =>
        ZapretRuntimeDirectory.WithPackage<Action>(Edition, package =>
        {
            if (!ZapretUpdater.HasInstalledPackage(package, Edition) ||
                (verifyPackage && !ZapretUpdater.HasUsableInstalledPackage(package, Edition)))
                throw new FileNotFoundException(Localization.Strings.ZapretRepairPackage);
            if (HasDriverConflict())
                throw new InvalidOperationException(Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict));

            var options = batPath == null ? args : FindInstalledStrategy(batPath, Edition).Arguments;
            ExpandArguments(options, fromPackage: batPath != null, Edition);
            if (!ZapretUpdater.StrategyFilesExist(package, options, Edition))
                throw new FileNotFoundException(Localization.Strings.ZapretRepairPackage);

            return batPath == null ? () => Start(args) : () => StartInstalledStrategy(batPath);
        });

    public void Start(string args) =>
        ZapretRuntimeDirectory.WithPackage(Edition, _ => StartWinws(ExpandArguments(args, fromPackage: false, Edition), () => Start(args)));

    internal static string[] ExpandArguments(string args, bool fromPackage, ZapretEdition edition = ZapretEdition.V1)
    {
        var tokens = FirewallManager.SplitShellArgs(args);
        if (tokens.Length == 0) throw new ArgumentException("Select a Zapret strategy or enter its options.", nameof(args));
        var root = ZapretUpdater.GetZapretDir(edition);
        var bin = Path.Combine(root, "bin") + Path.DirectorySeparatorChar;
        var lists = Path.Combine(root, "lists") + Path.DirectorySeparatorChar;
        var lua = Path.Combine(root, "lua") + Path.DirectorySeparatorChar;
        for (var index = 0; index < tokens.Length; index++)
        {
            var token = tokens[index];
            var split = token.IndexOf('=');
            var option = split < 0 ? token : token[..split];
            var value = split < 0 ? string.Empty : token[(split + 1)..];
            if (!fromPackage)
            {
                bool supported = edition == ZapretEdition.V2
                    ? option is "--new" or "--chdir" or "--name" or "--template" or "--import"
                        or "--wf-tcp-out" or "--wf-udp-out" or "--wf-tcp-in" or "--wf-udp-in"
                        or "--wf-tcp-empty" or "--wf-raw-part" or "--wf-l3" or "--ipcache-hostname"
                        or "--filter-tcp" or "--filter-udp" or "--filter-l3" or "--filter-l7"
                        or "--payload" or "--in-range" or "--out-range"
                        or "--hostlist" or "--hostlist-exclude" or "--hostlist-domains" or "--hostlist-exclude-domains"
                        or "--ipset" or "--ipset-exclude"
                        or "--lua-init" or "--lua-desync" or "--blob"
                    : option is "--new" or "--wf-tcp" or "--wf-udp" or "--wf-l3"
                        or "--filter-tcp" or "--filter-udp" or "--filter-l3" or "--filter-l7"
                        or "--hostlist" or "--hostlist-exclude" or "--hostlist-domains" or "--hostlist-exclude-domains"
                        or "--ip-id" or "--ipset" or "--ipset-exclude"
                        or "--dpi-desync" || option.StartsWith("--dpi-desync-", StringComparison.Ordinal);

                var trimmedValue = edition == ZapretEdition.V2 && option == "--lua-init" && value.StartsWith('@') ? value[1..] : value;
                var file = trimmedValue.StartsWith("%BIN%", StringComparison.OrdinalIgnoreCase) ? trimmedValue[5..]
                    : trimmedValue.StartsWith("%LISTS%", StringComparison.OrdinalIgnoreCase) ? trimmedValue[7..]
                    : edition == ZapretEdition.V2 && trimmedValue.StartsWith("%LUA%", StringComparison.OrdinalIgnoreCase) ? trimmedValue[5..]
                    : trimmedValue;
                bool isLuaInitValid = edition != ZapretEdition.V2 || option != "--lua-init"
                    || (value.StartsWith('@') && trimmedValue.StartsWith("%LUA%", StringComparison.OrdinalIgnoreCase) && file.Length > 0);
                bool allowColonAndSpace = edition == ZapretEdition.V2 && option is "--lua-desync" or "--blob" or "--name";
                bool validChars = isLuaInitValid && file is not ("." or "..") && file.All(c =>
                    char.IsAsciiLetterOrDigit(c) || c is ',' or '.' or '-' or '_' or '+' or '='
                    || (allowColonAndSpace && c is ':' or ' '));
                if (!supported || !validChars)
                    throw new ArgumentException("This custom winws option or file path is unsupported. Select an installed strategy or use a file from BIN, LISTS or LUA.", nameof(args));
            }
            var expanded = token
                .Replace("%BIN%", bin, StringComparison.OrdinalIgnoreCase)
                .Replace("%LISTS%", lists, StringComparison.OrdinalIgnoreCase);
            if (edition == ZapretEdition.V2)
                expanded = expanded.Replace("%LUA%", lua, StringComparison.OrdinalIgnoreCase);
            tokens[index] = expanded;
        }
        return tokens;
    }

    private void StartWinws(string[] arguments, Action restartStrategy)
    {
        var exe = ZapretUpdater.GetWinwsExePath(Edition);
        if (!File.Exists(exe))
            throw new FileNotFoundException("Download Zapret in VPNRouter to install the protected runtime.", exe);
        lock (_processGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (HasDriverConflict())
                throw new InvalidOperationException(Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict));
            // Both Start entry points hold the same installation lock as SCM changes.
            int? ownedPid = null;
            if (_handle is { } owned)
            {
                var exited = owned.QueryHasExited();
                if (exited == null) throw new InvalidOperationException(Localization.Strings.ZapretStopPending);
                if (exited == false) ownedPid = owned.Pid;
            }
            if (HasCompetingHelper(ownedPid))
                throw new InvalidOperationException(Localization.Strings.ZapretOtherHelper);
            if (!StopOwnedProcess())
                throw new InvalidOperationException(Localization.Strings.ZapretStopPending);
            if (ownedPid.HasValue && HasCompetingHelper(null))
                throw new InvalidOperationException(Localization.Strings.ZapretOtherHelper);

            var startedAt = Stopwatch.GetTimestamp();
            _handle = _runner.Start(new ProcessRequest(exe, arguments, ZapretUpdater.GetBinDir(Edition),
                EnvironmentOverrides: OperatingSystem.IsWindows() ? ZapretRuntimeDirectory.ProcessEnvironment() : null,
                CaptureStdout: false, CaptureStderr: false) { ClearInheritedEnvironment = OperatingSystem.IsWindows() },
                handle => handle.Exited += (_, code) => DetectImmediateExit(Stopwatch.GetElapsedTime(startedAt), code));
            _restartStrategy = restartStrategy;
            _logger.Information("[Zapret] Started {Process} (PID {Pid})", ZapretEditionSpec.ProcessName(Edition), _handle.Pid);
        }
    }

    private void DetectImmediateExit(TimeSpan runtime, int? exitCode)
    {
        if (runtime >= ImmediateExitWindow) return;
        if (exitCode == 0) return;

        _logger.Warning(
            "[Zapret] Immediate exit detected (code={Code}, runtime={Ms}ms) — surfaced AV whitelist hint",
            exitCode, (int)runtime.TotalMilliseconds);
        try { ImmediateExitDetected?.Invoke(); }
        catch (Exception ex)
        {
            _logger.Debug(ex, "[Zapret] ImmediateExitDetected handler threw");
        }
    }

    public static string BuildLegacyArgs(string strategy, int targetPort = 443)
    {
        return strategy switch
        {
            "multisplit" =>
                $"--wf-tcp={targetPort},8443 --wf-l3=ipv4 " +
                $"--dpi-desync=multisplit --dpi-desync-split-seqovl=2 --dpi-desync-split-pos=2",

            "fake+multisplit" =>
                $"--wf-tcp={targetPort},8443 --wf-l3=ipv4 " +
                $"--dpi-desync=fake,multisplit --dpi-desync-ttl=2 " +
                $"--dpi-desync-split-seqovl=2 --dpi-desync-split-pos=2 " +
                $"--dpi-desync-fake-tls=0x00000000000000000000",

            _ => throw new ArgumentException($"Unknown legacy strategy: {strategy}")
        };
    }

    // Keep only the application strategy selection. A retry revalidates the installed package and driver.
    internal Action? SuspendOwnedStrategy()
    {
        lock (_processGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_handle == null) return null;
            var exited = _handle.QueryHasExited() ?? throw new InvalidOperationException(Localization.Strings.ZapretStopPending);
            var restart = exited ? null : _restartStrategy;
            if (!StopOwnedProcess()) throw new InvalidOperationException(Localization.Strings.ZapretStopPending);
            return restart;
        }
    }

    public void Stop() => TryStop();

    internal bool TryStop()
    {
        lock (_processGate) return StopOwnedProcess();
    }

    private bool StopOwnedProcess()
    {
        var handle = _handle;
        if (handle == null) return true;
        var exited = handle.QueryHasExited();
        if (exited == null) return false;
        if (exited == false)
        {
            try
            {
                handle.SuppressExitedEvent();
                handle.Kill(entireProcessTree: false);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                handle.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "[Zapret] Could not confirm winws exit");
            }
            if (handle.QueryHasExited() != true)
            {
                _logger.Warning("[Zapret] winws is still running (PID {Pid})", handle.Pid);
                return false;
            }
        }
        try { handle.DisposeAfterExit(); }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Zapret] Could not release the owned winws handle");
            return false;
        }
        _handle = null;
        _restartStrategy = null;
        return true;
    }

    internal Task StopForServiceAsync()
    {
        lock (_processGate)
        {
            _disposed = true; // A queued startup must not replace the process being drained.
            if (_serviceStop is { IsCompleted: false })
            {
                // A second managed stop can retry a refusal while the first waits for exit.
                if (_handle?.QueryHasExited() == false)
                {
                    try { _handle.Kill(entireProcessTree: false); }
                    catch (Exception ex) { _logger.Warning(ex, "[Zapret] Service stop retry failed"); }
                }
                return _serviceStop;
            }
            return _serviceStop = DrainServiceProcessAsync();
        }
    }

    private async Task DrainServiceProcessAsync()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (TryDispose()) return;
            if (attempt < 2) await Task.Delay(ServiceStopRetryDelay).ConfigureAwait(false);
        }

        IProcessHandle? remaining;
        lock (_processGate) remaining = _handle;
        if (remaining == null) return;
        _logger.Warning("[Zapret] Service stop is pending until its winws process exits");
        // A host deadline is not evidence of exit. Normally the single native wait stays asleep.
        // If Windows refuses the wait itself, retain the handle and pace recovery attempts.
        while (true)
        {
            try
            {
                await remaining.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                break;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[Zapret] Could not wait for the owned winws process");
                await Task.Delay(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                if (TryDispose()) return;
            }
        }
        lock (_processGate)
        {
            if (!ReferenceEquals(_handle, remaining)) return;
            remaining.DisposeAfterExit();
            _handle = null;
            _restartStrategy = null;
        }
    }

    internal bool TryDispose()
    {
        lock (_processGate)
        {
            if (!StopOwnedProcess()) return false;
            _disposed = true;
            return true;
        }
    }

    public void Dispose()
    {
        if (!TryDispose()) throw new InvalidOperationException(Localization.Strings.ZapretStopPending);
    }
}
