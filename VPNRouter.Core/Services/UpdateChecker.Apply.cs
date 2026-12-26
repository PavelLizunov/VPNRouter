using System.Diagnostics;

namespace VPNRouter.Core.Services;

public partial class UpdateChecker
{
    public void ApplyUpdate(string extractedDir) =>
        ApplyUpdate(extractedDir, writeInstallReceipt: true);

    private void ApplyUpdate(string extractedDir, bool writeInstallReceipt)
    {
        if (OperatingSystem.IsMacOS())
            ApplyUpdateMac(extractedDir, writeInstallReceipt);
        else if (OperatingSystem.IsLinux())
            ApplyUpdateLinux(extractedDir, writeInstallReceipt);
        else
            ApplyUpdateWindows(extractedDir, writeInstallReceipt);
    }

    private void ApplyUpdateMac(string extractedDir, bool writeInstallReceipt)
    {
        var stagedApp = Directory.GetDirectories(extractedDir, "*.app", SearchOption.TopDirectoryOnly)
            .FirstOrDefault();
        if (stagedApp == null)
            throw new InvalidOperationException(
                "Mac update ZIP does not contain a .app bundle at its top level. " +
                "Re-package the release with build-mac.sh or verify the downloaded asset.");

        var targetApp = FindCurrentAppBundle()
            ?? throw new InvalidOperationException("Cannot locate current .app bundle.");

        var pid        = Environment.ProcessId;
        var logPath    = ResolveMacUpdateLogPath(pid);
        var scriptPath = Path.Combine(extractedDir, $"vpnrouter-update-{Guid.NewGuid():N}.sh");

        if (writeInstallReceipt)
            TryWriteInstallReceipt(logPath, message => StatusChanged?.Invoke(message));

        var script = BuildMacUpdateScript(stagedApp, targetApp, pid, logPath, scriptPath);
        File.WriteAllText(scriptPath, script);

        var bashPsi = new ProcessStartInfo
        {
            FileName = "/bin/bash",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        bashPsi.ArgumentList.Add(scriptPath);
        using var helper = Process.Start(bashPsi) ?? throw new IOException("Could not start the macOS updater.");
        if (helper.WaitForExit(500))
            throw new IOException($"The macOS updater exited before handoff (exit {helper.ExitCode}).");
    }

    internal static string ResolveMacUpdateLogPath(int pid)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDir);
            return Path.Combine(AppPaths.LogsDir, "update.log");
        }
        catch
        {
            return Path.Combine(Path.GetTempPath(), $"vpnrouter-update-{pid}.log");
        }
    }

    internal static string BuildMacUpdateScript(
        string stagedApp,
        string targetApp,
        int pid,
        string logPath,
        string scriptPath)
    {
        var safeLogPath = EscapeShellArgument(logPath);
        var safeStagedApp = EscapeShellArgument(stagedApp);
        var safeTargetApp = EscapeShellArgument(targetApp);
        var safeScriptPath = EscapeShellArgument(scriptPath);

        return $$"""
            #!/bin/bash
            exec >>'{{safeLogPath}}' 2>&1
            log() { echo "[$(date '+%Y-%m-%dT%H:%M:%S%z')] $*" || true; }
            target='{{safeTargetApp}}'
            stage='{{safeStagedApp}}'
            work=''
            cleanup() {
              rm -f '{{safeScriptPath}}'
              # Never remove the only usable copy when recovery itself failed.
              if [ -n "$work" ] && [ ! -e "$work/previous.app" ]; then rm -rf "$work"; fi
            }
            trap cleanup EXIT
            reopen() {
              open "$target" || log 'FAIL: could not reopen previous application'
            }
            restore() {
              if [ -e "$target" ] || ! mv "$work/previous.app" "$target"; then
                log "FAIL: could not restore previous application. Backup retained in $work"
                exit 13
              fi
              log 'Restored previous application'
              reopen
            }
            log 'VPNRouter macOS updater'
            log 'Old PID: {{pid}}'
            for i in $(seq 1 75); do
              if ! kill -0 {{pid}} 2>/dev/null; then break; fi
              sleep 0.2
            done
            if kill -0 {{pid}} 2>/dev/null; then
              log 'FAIL: old process did not exit. No files replaced.'
              exit 9
            fi
            work=$(mktemp -d "$target.update.XXXXXXXX") || {
              log 'FAIL: cannot create a staging directory next to the application'
              reopen
              exit 10
            }
            ditto --rsrc "$stage" "$work/new.app" || {
              log 'FAIL: ditto copy'
              reopen
              exit 11
            }
            xattr -dr com.apple.quarantine "$work/new.app" 2>/dev/null
            chmod -R +x "$work/new.app/Contents/MacOS" 2>/dev/null
            mv "$target" "$work/previous.app" || {
              log 'FAIL: mv old bundle aside'
              reopen
              exit 10
            }
            if ! mv "$work/new.app" "$target"; then
              log 'FAIL: could not install staged application'
              restore
              exit 11
            fi
            if ! open "$target"; then
              log 'FAIL: could not open updated application'
              mv "$target" "$work/rejected.app" || {
                log "FAIL: could not move failed application. Backup retained in $work"
                exit 13
              }
              restore
              exit 12
            fi
            rm -rf "$work/previous.app"
            log 'Done.'

            """;
    }

    internal static Task CheckSelfUpdateSupportAsync(string targetVersion) =>
        Task.Run(() =>
        {
            if (OperatingSystem.IsLinux())
                EnsureLinuxSelfUpdateAllowed(AppContext.BaseDirectory.TrimEnd('/'));
            CheckSavedConfigForDowngrade(targetVersion, AppPaths.ConfigYamlPath);
        });

    internal static void EnsureLinuxSelfUpdateAllowed(string installDir, Func<string, int?>? queryOwnership = null)
    {
        if (installDir.Contains("/.mount_", StringComparison.OrdinalIgnoreCase) ||
            installDir.StartsWith("/tmp/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Localization.Strings.AppImageManualUpdate);

        queryOwnership ??= QueryDpkgOwnership;
        if (queryOwnership(Path.Combine(installDir, "VPNRouter.App")) is int exit)
            EnsureDpkgAllowsSelfUpdate(exit);
    }

    private static int? QueryDpkgOwnership(string executable)
    {
        const string dpkgQuery = "/usr/bin/dpkg-query";
        if (!File.Exists(dpkgQuery)) return null;
        var (exit, _, _) = RunWithCapture(dpkgQuery, new[] { "--search", "--", executable }, timeoutMs: 5_000);
        return exit;
    }

    private void ApplyUpdateLinux(string extractedDir, bool writeInstallReceipt)
    {
        var logPath = Path.Combine(AppPaths.LogsDir, "update.log");
        using var updateLog = OpenUpdateLog(logPath);
        void Log(string msg)
        {
            var line = $"[{DateTime.UtcNow:HH:mm:ss}] {msg}";
            try { updateLog.WriteLine(line); updateLog.Flush(); } catch { }
        }

        Log($"=== Linux update started (pid {Environment.ProcessId}) ===");
        Log($"Source: {extractedDir}");

        var sourceDir = Path.Combine(extractedDir, "VPNRouter");
        if (!Directory.Exists(sourceDir))
            sourceDir = extractedDir;
        Log($"Effective source: {sourceDir}");

        var installDir = AppContext.BaseDirectory.TrimEnd('/');
        Log($"Install dir: {installDir}");

        // Keep the publication guard even when the desktop already checked before disconnect.
        EnsureLinuxSelfUpdateAllowed(installDir);

        var ownedTarget = ProcessOwnership.FindOwnedSingBox(ProcessOwnership.ConfiguredExePath);
        Log(ownedTarget is { } target
            ? $"Owned sing-box target: PID {target.Pid}"
            : "Owned sing-box target: none");

        var needsRoot = installDir.StartsWith("/opt/", StringComparison.OrdinalIgnoreCase) ||
                        installDir.StartsWith("/usr/", StringComparison.OrdinalIgnoreCase);
        var pkexec = needsRoot ? LinuxRuntimeEnvironment.ResolvePkexec() : null;
        Log($"Needs root (pkexec): {needsRoot}");
        if (needsRoot && pkexec == null)
            throw new InvalidOperationException("Trusted pkexec not found; cannot update a root-owned Linux installation.");

        if (needsRoot)
        {
            const string helper = "/usr/libexec/vpnrouter-update-helper";
            var helperSupportsExactSignal = HelperSupportsExactOwnedSignal(helper);
            if (!helperSupportsExactSignal)
            {
                Log($"WARNING: {helper} missing or legacy — using exact inline helper path");
                RunLegacyPrivilegedSteps(sourceDir, installDir, Log, logPath, pkexec, ownedTarget);
            }
            else
            {
                Log($"Invoking update helper via pkexec: {helper}");
                var helperArgs = new List<string> { helper, sourceDir, installDir };
                AppendOwnedSignalArguments(helperArgs, ownedTarget);
                var (hExit, hOut, hErr) = RunWithCapture(
                    pkexec!,
                    helperArgs,
                    timeoutMs: 120_000);
                Log($"helper exit={hExit} stdout={Truncate(hOut)} stderr={Truncate(hErr)}");
                if (hExit != 0)
                {
                    var hint = hExit switch
                    {
                        126 => " (authentication dialog was dismissed)",
                        127 => " (pkexec / polkit agent not available — install policykit-1 and try again)",
                        2   => " (helper: bad arguments)",
                        3   => " (helper: refused destination for safety)",
                        4   => " (helper: staging dir missing or not a directory)",
                        5   => " (helper: source missing VPNRouter.App)",
                        6   => " (helper: exact owned sing-box stop failed)",
                        7   => " (helper: dpkg ownership check blocked the update)",
                        8   => " (helper: sing-box capabilities could not be applied and verified)",
                        _   => ""
                    };
                    throw new InvalidOperationException(
                        $"Update helper failed (exit {hExit}){hint}: {Truncate(hErr, 200)}".Trim());
                }
            }
        }
        else
        {
            RunLegacyPrivilegedSteps(sourceDir, installDir, Log, logPath, null, ownedTarget);
        }

        if (writeInstallReceipt)
            TryWriteInstallReceipt(logPath, Log);

        var newAppPath = Path.Combine(installDir, "VPNRouter.App");
        Log($"Launching new binary via detached relaunch helper: {newAppPath}");
        try
        {
            var parentPid = Environment.ProcessId;
            var helperPath = Path.Combine(extractedDir, $"vpnrouter-relaunch-{Guid.NewGuid():N}.sh");
            var helperLog  = Path.Combine(AppPaths.LogsDir, "update-relaunch.log");
            var helperScript = BuildLinuxRelaunchScript(newAppPath, parentPid, helperLog, helperPath);
            File.WriteAllText(helperPath, helperScript);
            try { File.SetUnixFileMode(helperPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
            catch { }

            var psi = new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = installDir,
            };
            psi.ArgumentList.Add(helperPath);
            using var helperProc = Process.Start(psi);
            if (helperProc == null)
            {
                Log("FATAL: relaunch helper Process.Start returned null");
                throw new InvalidOperationException(
                    $"Failed to launch relaunch helper. See {logPath}.");
            }
            if (helperProc.WaitForExit(500))
            {
                Log($"FAIL: helper exited early with exit {helperProc.ExitCode}");
                throw new InvalidOperationException($"The relaunch helper stopped before handoff. See {helperLog}.");
            }
            Log($"Relaunch helper detached (helper log: {helperLog})");
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            Log($"FATAL: relaunch helper launch threw: {ex.Message}");
            throw new InvalidOperationException(
                $"Failed to launch relaunch helper: {ex.Message}. See {logPath}.");
        }
        Log("Files installed, handing off to relaunch helper");
    }

    internal static string BuildLinuxRelaunchScript(string newAppPath, int parentPid, string helperLog, string helperPath)
    {
        var safeHelperLog = EscapeShellArgument(helperLog);
        var safeNewAppPath = EscapeShellArgument(newAppPath);
        var safeHelperPath = EscapeShellArgument(helperPath);
        return
            "#!/bin/sh\n" +
            "set +e\n" +
            $"exec >>'{safeHelperLog}' 2>&1\n" +
            $"cleanup() {{ rm -f '{safeHelperPath}'; }}\n" +
            "trap cleanup EXIT\n" +
            $"[ -x '{safeNewAppPath}' ] && command -v setsid >/dev/null && command -v nohup >/dev/null || {{ echo 'FAIL: missing executable or relaunch utility'; exit 1; }}\n" +
            $"echo \"[$(date -u +%H:%M:%S)] vpnrouter-relaunch helper started, parent={parentPid}\"\n" +
            "for i in $(seq 1 150); do\n" +
            $"  if ! kill -0 {parentPid} 2>/dev/null; then\n" +
            $"    break\n" +
            $"  fi\n" +
            $"  sleep 0.2\n" +
            $"done\n" +
            $"if kill -0 {parentPid} 2>/dev/null; then echo 'FAIL: old process still running'; exit 2; fi\n" +
            "echo \"[$(date -u +%H:%M:%S)] parent gone, launching update\"\n" +
            $"setsid --fork nohup '{safeNewAppPath}' </dev/null >/dev/null 2>&1\n" +
            "rc=$?\n" +
            "echo \"[$(date -u +%H:%M:%S)] setsid returned $rc\"\n" +
            "exit $rc\n";
    }

    internal static void EnsureDpkgAllowsSelfUpdate(int queryExitCode)
    {
        if (queryExitCode == 0)
            throw new InvalidOperationException(Localization.Strings.DpkgManualUpdate);
        if (queryExitCode != 1)
            throw new InvalidOperationException(Localization.Strings.DpkgOwnershipUnknown);
    }

    private void RunLegacyPrivilegedSteps(string sourceDir, string installDir,
        Action<string> log, string logPath, string? pkexec,
        OwnedProcessIdentity? ownedTarget)
    {
        var needsRoot = installDir.StartsWith("/opt/", StringComparison.OrdinalIgnoreCase) ||
                        installDir.StartsWith("/usr/", StringComparison.OrdinalIgnoreCase);

        if (ownedTarget is { } target)
        {
            var hostPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(hostPath) || !Path.IsPathFullyQualified(hostPath))
                throw new InvalidOperationException("Current VPNRouter helper executable is unavailable.");

            var helperArgs = SingBoxManager.BuildLinuxOwnedSignalHelperArguments(
                hostPath,
                target,
                signal: 9);
            var helperCommand = hostPath;
            IReadOnlyList<string> signalArgs = helperArgs.Skip(1).ToArray();
            if (needsRoot)
            {
                helperCommand = pkexec!;
                signalArgs = helperArgs;
            }

            var (signalExit, _, signalError) = RunWithCapture(helperCommand, signalArgs, 30_000);
            log($"exact owned sing-box signal exit={signalExit} stderr={Truncate(signalError)}");
            if (signalExit != 0)
                throw new InvalidOperationException(
                    $"Exact owned sing-box stop failed (exit {signalExit}): {Truncate(signalError, 200)}".Trim());
        }

        {
            var cpCmd = needsRoot ? pkexec! : "/bin/cp";
            var cpArgs = needsRoot
                ? new[] { "cp", "-rfT", sourceDir, installDir }
                : new[] { "-rfT", sourceDir, installDir };
            var (cpExit, _, cpErr) = RunWithCapture(cpCmd, cpArgs, 120_000);
            log($"cp exit={cpExit} stderr={Truncate(cpErr)}");
            if (cpExit != 0)
            {
                var hint = cpExit switch
                {
                    126 => " (authentication dismissed)",
                    127 => " (pkexec / polkit agent not available)",
                    _   => ""
                };
                throw new InvalidOperationException(
                    $"Update copy failed (exit {cpExit}){hint}: {Truncate(cpErr, 200)}".Trim());
            }
        }

        try
        {
            var chmodCmd = needsRoot ? pkexec! : "/bin/chmod";
            var chmodArgs = needsRoot
                ? new[] { "chmod", "+x", $"{installDir}/VPNRouter.App", $"{installDir}/sing-box" }
                : new[] { "+x", $"{installDir}/VPNRouter.App", $"{installDir}/sing-box" };
            var (chExit, _, chErr) = RunWithCapture(chmodCmd, chmodArgs, 10_000);
            log($"chmod exit={chExit} stderr={Truncate(chErr)}");
        }
        catch (Exception ex) { log($"chmod threw: {ex.Message}"); }
    }

    internal static bool HelperSupportsExactOwnedSignal(string path)
    {
        try
        {
            return File.Exists(path)
                   && File.ReadAllText(path).Contains("--owned-signal-v1", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    internal static void AppendOwnedSignalArguments(
        ICollection<string> args,
        OwnedProcessIdentity? target)
    {
        if (target is not { } owned) return;
        args.Add("--owned-signal-v1");
        args.Add(owned.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        args.Add(owned.StartedAtUtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        args.Add(owned.ExecutablePath);
    }

    private static StreamWriter OpenUpdateLog(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new StreamWriter(path, append: true);
        }
        catch
        {
            var ms = new MemoryStream();
            return new StreamWriter(ms);
        }
    }

    internal static string EscapeShellArgument(string arg) =>
        arg.Replace("'", "'\\''");

    private static string Truncate(string s, int max = 120)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace('\n', ' ').Replace('\r', ' ').Trim();
        return s.Length <= max ? s : s.Substring(0, max) + "…";
    }

    private static string? FindCurrentAppBundle()
    {
        var dir = AppContext.BaseDirectory.TrimEnd('/');
        while (!string.IsNullOrEmpty(dir))
        {
            if (dir.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                return dir;
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }
}
