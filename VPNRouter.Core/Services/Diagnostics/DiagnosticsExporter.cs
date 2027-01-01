using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace VPNRouter.Core.Services.Diagnostics;

public static class DiagnosticsExporter
{
    public const int LogTailLines = 40_000;

    public const long MaxTailReadBytes = 12L * 1024 * 1024;

    public const int LogWindowDays = 3;

    internal static Func<string?>? WindowsInstallDirOverride { get; set; }
    internal static Func<string>? TempDirOverride { get; set; }

    public sealed record Result(
        string ZipPath,
        IReadOnlyList<string> Entries,
        IReadOnlyList<string> Warnings);

    public static Result Export(DateTime timestamp, bool connected, string? destinationDir = null)
    {
        var warnings = new List<string>();
        var entries = new List<string>();

        var stamp = timestamp.ToString("yyyyMMdd-HHmmss");
        var staging = Path.Combine(Path.GetTempPath(), $"vpnrouter-diag-{stamp}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);

        try
        {
            AddText(staging, "README.txt", BuildReadme(), entries);
            AddText(staging, "summary.txt", BuildSummary(timestamp, connected, warnings), entries);
            AddText(staging, "windows-services.txt", BuildWindowsServicesSnapshot(warnings), entries);

            AddText(staging, "antivirus-integrity.txt", BuildAntivirusSnapshot(warnings), entries);

            AddRedactedFile(staging, AppPaths.ConfigYamlPath, "config.redacted.yaml",
                DiagnosticsRedactor.RedactConfigYaml, entries, warnings);

            AddConfigBackups(staging, entries, warnings);

            AddRedactedFile(staging, AppPaths.CurrentConfigPath, "current.redacted.json",
                DiagnosticsRedactor.RedactSingboxJson, entries, warnings);

            AddRedactedFile(staging, AppPaths.StatePath, "state.redacted.json",
                DiagnosticsRedactor.RedactSingboxJson, entries, warnings);

            var appLogs = FindRecentAppLogs();
            if (appLogs.Count == 0)
                warnings.Add("no vpnrouter*.log found — skipped");
            foreach (var log in appLogs)
                AddLogTail(staging, log, Path.GetFileName(log), entries, warnings);

            AddLogTail(staging, Path.Combine(AppPaths.LogsDir, "update.log"), "update.log", entries, warnings);
            AddInstallUpdateLog(staging, entries, warnings);
            AddInstallRollbackLogs(staging, entries);

            AddCrashReports(staging, entries, warnings);
            var tempDir = TempDirOverride?.Invoke() ?? Path.GetTempPath();
            if (OperatingSystem.IsWindows() || TempDirOverride != null)
            {
                AddOptionalLogTail(staging, Path.Combine(tempDir, "vpnrouter-trampoline.log"), "trampoline.log", entries);
                AddOptionalLogTail(staging, Path.Combine(tempDir, "vpnrouter-bootstrap.log"), "bootstrap.log", entries);
            }
            AddOptionalLogTail(staging, Path.Combine(AppPaths.LogsDir, "vpnrouter-launch-error.log"), "launch-error.log", entries);
            AddOptionalLogTail(staging, Path.Combine(AppPaths.DataDir, "launch-counter.json"), "launch-counter.json", entries);
            AddOptionalLogTail(staging, Path.Combine(AppPaths.LogsDir, "update-relaunch.log"), "update-relaunch.log", entries);
            // Never sweep a shared /tmp for other users' historical updater logs.
            if (TempDirOverride != null || OperatingSystem.IsMacOS())
                AddRecentTempLogs(staging, tempDir, entries);

            AddLogTail(staging, AppPaths.SingBoxLogPath, "singbox-tail.log", entries, warnings);
            var singBoxOld = Path.Combine(AppPaths.LogsDir, "singbox.old.log");
            if (File.Exists(singBoxOld))
                AddLogTail(staging, singBoxOld, "singbox-old-tail.log", entries, warnings);

            AddText(staging, "geo-manifest.txt", BuildGeoManifest(), entries);

            var destDir = ResolveDestination(destinationDir);
            Directory.CreateDirectory(destDir);
            var zipPath = SaveArchive(staging, destDir, stamp);

            return new Result(zipPath, entries, warnings);
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private static string SaveArchive(string staging, string destination, string stamp)
    {
        // Build on the destination volume. Only publish complete files, and never
        // replace a previous export when two requests have the same timestamp.
        var partial = Path.Combine(destination, $".vpnrouter-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
                ZipFile.CreateFromDirectory(staging, stream, CompressionLevel.Optimal, includeBaseDirectory: false);

            for (int attempt = 1; ; attempt++)
            {
                var suffix = attempt == 1 ? string.Empty : $"-{attempt}";
                var path = Path.Combine(destination, $"VPNRouter-diagnostics-{stamp}{suffix}.zip");
                try
                {
                    File.Move(partial, path);
                    return path;
                }
                catch (IOException) when (attempt < 1000 && File.Exists(path)) { }
            }
        }
        catch
        {
            try { File.Delete(partial); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static string BuildReadme() => string.Join(Environment.NewLine, new[]
    {
        "VPNRouter diagnostics bundle",
        "============================",
        "",
        "This archive was generated locally on your machine. Nothing was uploaded.",
        "Credentials have been removed: VLESS UUIDs, passwords, Reality short IDs,",
        "subscription tokens and unknown fields are replaced with \"***\". Only",
        "non-secret values (server host, ports, routing rules, log lines) are kept.",
        "",
        "PLEASE OPEN AND REVIEW THIS ARCHIVE before attaching it to a support",
        "message, so you are comfortable with what it contains. Then attach it",
        "wherever you already get support (Discord / Telegram / GitHub issue).",
        "",
        "Contents:",
        "  summary.txt            - version, OS, channel, connected state, memory, health check",
        "  windows-services.txt   - Windows service/driver state for VPNRouter + True Split",
        "  config.redacted.yaml   - your settings (secrets removed)",
        "  current.redacted.json  - the config sing-box actually loaded (secrets removed)",
        "  state.redacted.json    - runtime state (PID etc.)",
        "  vpnrouter*.log          - app logs, last few days (scrubbed)",
        "  update.log              - updater log from data logs dir, if present (scrubbed)",
        "  update-install.log      - Windows updater log from install dir, if present (scrubbed)",
        "  rollback-*.log          - Windows rollback worker logs from install dir, if present (scrubbed)",
        "  crash-*.txt            - the last crash reports of the app (unhandled exceptions, scrubbed) and crash-index.txt",
        "  trampoline.log         - the launcher stub log, if present (scrubbed)",
        "  bootstrap.log          - the Windows bootstrap swap log, if present (scrubbed)",
        "  launch-error.log       - startup/elevation/recovery error log, if present (scrubbed)",
        "  launch-counter.json    - consecutive launch failure & self-repair counter, if present",
        "  singbox-tail.log        - sing-box log, current (scrubbed)",
        "  singbox-old-tail.log    - sing-box log, previous rotation if present (scrubbed)",
        "  geo-manifest.txt        - geo rule file sizes & dates (not the files)",
    });

    private static string BuildSummary(DateTime timestamp, bool connected, List<string> warnings)
    {
        var sb = new StringBuilder();
        var isPrerelease = AppVersion.Version.Contains("-r", StringComparison.OrdinalIgnoreCase);
        sb.AppendLine("VPNRouter diagnostics summary");
        sb.AppendLine("=============================");
        sb.AppendLine($"Version:    {AppVersion.Version}");
        sb.AppendLine($"Channel:    {(isPrerelease ? "experimental (prerelease)" : "stable")}");
        sb.AppendLine($"OS:         {Environment.OSVersion}");
        sb.AppendLine($"Platform:   {(OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "other")}");
        sb.AppendLine($"64-bit:     {Environment.Is64BitProcess}");
        sb.AppendLine($"CLR:        {Environment.Version}");
        sb.AppendLine($"Connected:  {connected}");
        sb.AppendLine($"Generated:  {timestamp:o} (local) / {timestamp.ToUniversalTime():o} (UTC)");
        sb.AppendLine();
        AppendMemorySection(sb, warnings);
        sb.AppendLine();
        AppendUpdateStateSection(sb);
        sb.AppendLine();
        sb.AppendLine("──── Health check ────");
        try
        {
            sb.AppendLine(HealthCheck.FormatReport(HealthCheck.RunAll()));
        }
        catch (Exception ex)
        {
            warnings.Add($"health check failed: {ex.GetType().Name}");
            sb.AppendLine("(health check could not run)");
        }
        return sb.ToString();
    }

    private static void AppendMemorySection(StringBuilder sb, List<string> warnings)
    {
        sb.AppendLine("──── Memory ────");
        try
        {
            using var current = Process.GetCurrentProcess();
            var workingSet = current.WorkingSet64;
            var privateMemory = current.PrivateMemorySize64;
            var managedHeap = GC.GetTotalMemory(forceFullCollection: false);
            var gcInfo = GC.GetGCMemoryInfo();
            var gen0 = GC.CollectionCount(0);
            var gen1 = GC.CollectionCount(1);
            var gen2 = GC.CollectionCount(2);

            sb.AppendLine(
                $"CurrentProcess: PID={current.Id} WorkingSet={FormatMiB(workingSet)} PrivateMemory={FormatMiB(privateMemory)} " +
                $"ManagedGC={FormatMiB(managedHeap)} GCCommitted={FormatMiB(gcInfo.TotalCommittedBytes)} " +
                $"GC(Gen0={gen0}, Gen1={gen1}, Gen2={gen2})");
        }
        catch (Exception ex)
        {
            warnings.Add($"memory telemetry failed: {ex.GetType().Name}");
            sb.AppendLine("(current process memory unavailable)");
        }

        var singBoxFound = false;
        var seenPids = new HashSet<int>();
        foreach (var procName in new[] { "sing-box", "sing-box-lx" })
        {
            Process[]? procs = null;
            try
            {
                procs = Process.GetProcessesByName(procName);
                foreach (var proc in procs)
                {
                    try
                    {
                        var pid = proc.Id;
                        if (!seenPids.Add(pid)) continue;
                        var ws = proc.WorkingSet64;
                        var pm = proc.PrivateMemorySize64;
                        sb.AppendLine($"sing-box ({procName}): PID={pid} WorkingSet={FormatMiB(ws)} PrivateMemory={FormatMiB(pm)}");
                        singBoxFound = true;
                    }
                    catch
                    {
                        // Process may have exited or denied access between enumeration and read.
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"sing-box memory query ({procName}) failed: {ex.GetType().Name}");
            }
            finally
            {
                if (procs != null)
                {
                    foreach (var proc in procs)
                    {
                        try { proc.Dispose(); }
                        catch { }
                    }
                }
            }
        }

        if (!singBoxFound)
            sb.AppendLine("sing-box: (not running)");
    }

    private static string FormatMiB(long bytes) =>
        (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MiB";

    private static string BuildWindowsServicesSnapshot(List<string> warnings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Windows services and drivers");
        sb.AppendLine("============================");
        sb.AppendLine("True Split notes:");
        sb.AppendLine("- err=5 on \\\\.\\MULLVADSPLITTUNNEL means another agent holds the exclusive split-driver device.");
        sb.AppendLine("- StartService err=183 means Windows still has an old split-driver object; reboot is usually required.");
        sb.AppendLine("- WFP/BFE 0x80320009 means a duplicate split-tunnel object exists, commonly after Amnezia/Mullvad split-driver conflict.");
        sb.AppendLine("- ping 'General failure' while True Split is active is a local WFP/driver block, not an MTU measurement.");
        if (!OperatingSystem.IsWindows())
        {
            sb.AppendLine("(not Windows)");
            return sb.ToString();
        }

        var scPath = WindowsServiceCommand.GetSystemScPath();
        AppendSc("sc qc VPNRouter", "qc", "VPNRouter");
        AppendSc("sc query VPNRouter", "query", "VPNRouter");
        AppendSc("sc qc mullvad-split-tunnel", "qc", "mullvad-split-tunnel");
        AppendSc("sc query mullvad-split-tunnel", "query", "mullvad-split-tunnel");
        AppendSc("sc qc AmneziaVPNSplitTunnel", "qc", "AmneziaVPNSplitTunnel");
        AppendSc("sc query AmneziaVPNSplitTunnel", "query", "AmneziaVPNSplitTunnel");
        AppendSc("sc qc AmneziaVPN-service", "qc", "AmneziaVPN-service");
        AppendSc("sc query AmneziaVPN-service", "query", "AmneziaVPN-service");

        AppendPowerShell(sb, warnings, "matching Win32_SystemDriver rows",
            "Get-CimInstance Win32_SystemDriver | " +
            "? { $_.Name -match 'mullvad|split|vpnrouter' -or $_.PathName -match 'mullvad|split|vpnrouter' } | " +
            "Select Name,State,Started,StartMode,PathName | Format-Table -AutoSize | Out-String -Width 4096");

        AppendPowerShell(sb, warnings, "matching processes",
            "Get-Process *mullvad*,*vpnrouter*,sing-box -ErrorAction SilentlyContinue | " +
            "Select Id,ProcessName,Path | Format-Table -AutoSize | Out-String -Width 4096");

        AppendPowerShell(sb, warnings, "recent System driver/service events",
            "Get-WinEvent -FilterHashtable @{LogName='System'; StartTime=(Get-Date).AddHours(-12)} -ErrorAction SilentlyContinue | " +
            "? { $_.ProviderName -match 'Service Control Manager|BugCheck|WER-SystemErrorReporting' -or $_.Message -match 'mullvad|Amnezia|split|BugCheck|bugcheck' } | " +
            "Select -First 80 TimeCreated,Id,ProviderName,LevelDisplayName,Message | Format-List | Out-String -Width 4096");

        return sb.ToString();

        void AppendSc(string title, params string[] args) =>
            AppendCommand(sb, warnings, title,
                () => CreateWindowsCaptureStartInfo(Environment.SystemDirectory, scPath, args));
    }

    private static string BuildAntivirusSnapshot(List<string> warnings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Antivirus and install integrity");
        sb.AppendLine("===============================");
        if (AppPaths.IsLinuxDesktopPackage && SingBoxRuntimePolicy.Current == null)
        {
            var trusted = AppPaths.IsPackageRuntimeAllowed(AppPaths.SingBoxExePath);
            sb.AppendLine(trusted ? "Packaged sing-box: verified" : "Packaged sing-box: missing or untrusted");
            if (!trusted) warnings.Add(Localization.Strings.LinuxRuntimeNeedsRepair);
            return sb.ToString();
        }
        sb.AppendLine("Why this file exists: several users report VPNRouter 'disappearing'");
        sb.AppendLine("after a reboot. The binaries are UNSIGNED and do TUN + process-scan +");
        sb.AppendLine("firewall work, so an antivirus can quarantine them on a boot scan. The");
        sb.AppendLine("installer adds a Defender exclusion, but Tamper Protection silently");
        sb.AppendLine("no-ops that. If our EXEs are missing below, or the AV event log shows a");
        sb.AppendLine("quarantine of them, that is the deletion — add VPNRouter to your AV's");
        sb.AppendLine("exclusions (and the install dir), or use a signed build once available.");

        sb.AppendLine();
        sb.AppendLine("---- install files present ----");
        var appDir = AppContext.BaseDirectory;
        foreach (var name in new[] { "VPNRouter.App.exe", "VPNRouter.CLI.exe",
                     "VPNRouter.Service.exe", "sing-box.exe", "sing-box-lx.exe" })
        {
            var p = Path.Combine(appDir, name);
            var exists = File.Exists(p);
            sb.AppendLine($"{name,-26} {(exists ? "present" : "MISSING")}");
            if (!exists && (name == "VPNRouter.App.exe" || name.StartsWith("sing-box")))
                warnings.Add($"{name} MISSING from the install dir — likely AV-quarantined (see antivirus-integrity.txt)");
        }
        var policy = SingBoxRuntimePolicy.Current;
        if (policy != null)
        {
            var selected = policy.SelectedExecutablePath;
            var ok = false;
            try
            {
                policy.Authorize(SingBoxRuntimeOperation.Inspect);
                ok = !string.IsNullOrEmpty(selected) && File.Exists(selected);
            }
            catch
            {
                ok = false;
            }
            sb.AppendLine($"{"sing-box (policy)",-26} {(ok ? "present" : "MISSING/UNTRUSTED")}");
            if (!ok)
                warnings.Add("sing-box is missing or untrusted under runtime policy");
        }
        else
        {
            var installBin = AppPaths.SingBoxExePath;
            sb.AppendLine($"{"bin/sing-box.exe (ProgramData)",-26} {(File.Exists(installBin) ? "present" : "MISSING")}");
            if (!File.Exists(installBin))
                warnings.Add("bin/sing-box.exe MISSING from ProgramData — likely AV-quarantined");
        }

        if (!OperatingSystem.IsWindows())
        {
            sb.AppendLine();
            sb.AppendLine("(not Windows — AV queries skipped)");
            return sb.ToString();
        }

        AppendPowerShell(sb, warnings, "Defender status (RTP / Tamper Protection / mode / version)",
            "try { Get-MpComputerStatus | Select AMRunningMode,RealTimeProtectionEnabled,IsTamperProtected," +
            "AntivirusEnabled,AMProductVersion,AntivirusSignatureLastUpdated | Format-List | Out-String -Width 4096 } " +
            "catch { 'Get-MpComputerStatus unavailable: ' + $_.Exception.Message }");

        AppendPowerShell(sb, warnings, "registered antivirus products (catches 3rd-party)",
            "try { Get-CimInstance -Namespace 'root/SecurityCenter2' -ClassName AntiVirusProduct -ErrorAction Stop | " +
            "Select displayName,productState,pathToSignedProductExe | Format-List | Out-String -Width 4096 } " +
            "catch { 'SecurityCenter2 query failed: ' + $_.Exception.Message }");

        AppendPowerShell(sb, warnings, "our Defender exclusion present?",
            "try { (Get-MpPreference).ExclusionPath | Out-String -Width 4096 } catch { 'n/a' }");

        AppendPowerShell(sb, warnings, "past threat detections (Defender)",
            "try { Get-MpThreatDetection -ErrorAction SilentlyContinue | " +
            "Select InitialDetectionTime,@{n='Threat';e={$_.ThreatID}},@{n='Files';e={($_.Resources -join '; ')}} | " +
            "Sort InitialDetectionTime -Descending | Select -First 30 | Format-List | Out-String -Width 4096 } " +
            "catch { 'Get-MpThreatDetection unavailable' }");

        AppendPowerShell(sb, warnings, "Defender quarantine/remove events naming our binaries (30d)",
            "try { Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Windows Defender/Operational';" +
            "StartTime=(Get-Date).AddDays(-30)} -ErrorAction SilentlyContinue | " +
            "? { $_.Message -match 'VPNRouter|sing-box|singbox' } | " +
            "Select -First 40 TimeCreated,Id,LevelDisplayName,Message | Format-List | Out-String -Width 4096 } " +
            "catch { 'Defender event log unavailable' }");

        AppendPowerShell(sb, warnings, "Authenticode status of our binaries (unsigned = AV-prone)",
            "@('VPNRouter.App.exe','sing-box.exe','VPNRouter.Service.exe') | % { " +
            "$p = Join-Path '" + appDir.Replace("'", "''").TrimEnd('\\') + "' $_; " +
            "if (Test-Path $p) { $s = Get-AuthenticodeSignature $p; \"$_ -> $($s.Status)\" } else { \"$_ -> MISSING\" } } | " +
            "Out-String -Width 4096");

        return sb.ToString();
    }

    private static string BuildGeoManifest()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Geo rule files (sizes + dates only — files themselves not included)");
        sb.AppendLine("===================================================================");
        try
        {
            if (Directory.Exists(AppPaths.GeoDir))
            {
                var files = Directory.GetFiles(AppPaths.GeoDir, "*.srs")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                if (files.Count == 0)
                    sb.AppendLine("(no .srs files present)");
                foreach (var f in files)
                {
                    var fi = new FileInfo(f);
                    sb.AppendLine($"{fi.Name,-24} {fi.Length,10} bytes   {fi.LastWriteTimeUtc:o}");
                }
            }
            else
            {
                sb.AppendLine("(geo directory does not exist)");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"(could not enumerate geo dir: {ex.GetType().Name})");
        }
        return sb.ToString();
    }

    private static void AppendPowerShell(StringBuilder dest, List<string> warnings, string title, string command) =>
        AppendCommand(dest, warnings, title, () => CreatePowerShellStartInfo(Environment.SystemDirectory, command));

    private static void AppendCommand(StringBuilder dest, List<string> warnings, string title,
        Func<ProcessStartInfo> createStartInfo)
    {
        dest.AppendLine();
        dest.AppendLine("---- " + title + " ----");
        try { dest.AppendLine(RunCapture(createStartInfo())); }
        catch (Exception ex)
        {
            warnings.Add($"{title} failed: {ex.GetType().Name}");
            dest.AppendLine($"(failed: {ex.GetType().Name}: {ex.Message})");
        }
    }

    internal static ProcessStartInfo CreatePowerShellStartInfo(string systemDirectory, string command) =>
        CreateWindowsCaptureStartInfo(systemDirectory,
            Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command]);

    private static ProcessStartInfo CreateWindowsCaptureStartInfo(string systemDirectory, string executable,
        IReadOnlyList<string> args)
    {
        if (!Path.IsPathFullyQualified(systemDirectory) || !Path.IsPathFullyQualified(executable))
            throw new IOException("The Windows system command path could not be resolved.");

        var windows = Directory.GetParent(systemDirectory)!.FullName;
        var powershell = Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0");
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = systemDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment.Clear();
        start.Environment["SystemRoot"] = start.Environment["WINDIR"] = windows;
        start.Environment["SystemDrive"] = Path.GetPathRoot(systemDirectory)!.TrimEnd(Path.DirectorySeparatorChar);
        start.Environment["ComSpec"] = Path.Combine(systemDirectory, "cmd.exe");
        start.Environment["PATHEXT"] = ".COM;.EXE;.BAT;.CMD";
        start.Environment["PATH"] = string.Join(';', systemDirectory, windows, Path.Combine(systemDirectory, "Wbem"), powershell);
        start.Environment["PSModulePath"] = Path.Combine(powershell, "Modules");
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return start;
    }

    private static string RunCapture(ProcessStartInfo start)
    {
        using var proc = new Process { StartInfo = start };
        if (!proc.Start()) return "(failed to start)";
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(5000))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return "(timed out after 5s)";
        }
        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();

        var sb = new StringBuilder();
        sb.AppendLine($"exit={proc.ExitCode}");
        if (!string.IsNullOrWhiteSpace(stdout)) sb.AppendLine(stdout.TrimEnd());
        if (!string.IsNullOrWhiteSpace(stderr))
        {
            sb.AppendLine("[stderr]");
            sb.AppendLine(stderr.TrimEnd());
        }
        return sb.ToString().TrimEnd();
    }

    private static void AddText(string staging, string name, string content, List<string> entries)
    {
        File.WriteAllText(Path.Combine(staging, name), content);
        entries.Add(name);
    }

    private static void AddConfigBackups(string staging, List<string> entries, List<string> warnings)
    {
        try
        {
            if (!Directory.Exists(AppPaths.DataDir)) return;
            var backups = Directory.GetFiles(AppPaths.DataDir, "config.yaml.*")
                .Where(f => Path.GetFileName(f).StartsWith("config.yaml.unloadable-", StringComparison.OrdinalIgnoreCase) ||
                            Path.GetFileName(f).StartsWith("config.yaml.invalid-", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(5)
                .ToList();

            foreach (var backup in backups)
            {
                var fileName = Path.GetFileName(backup);
                var outName = fileName.Replace("config.yaml.", "config.");
                if (!outName.EndsWith(".redacted.yaml", StringComparison.OrdinalIgnoreCase))
                {
                    outName += ".redacted.yaml";
                }
                AddRedactedFile(staging, backup, outName, DiagnosticsRedactor.RedactConfigYaml, entries, warnings);
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"failed to search config backups ({ex.GetType().Name}) — skipped");
        }
    }

    private static void AddRedactedFile(string staging, string sourcePath, string outName,
        Func<string, string> redact, List<string> entries, List<string> warnings)
    {
        try
        {
            if (!File.Exists(sourcePath))
            {
                warnings.Add($"{Path.GetFileName(sourcePath)} not found — skipped");
                return;
            }
            var raw = ReadAllTextShared(sourcePath);
            File.WriteAllText(Path.Combine(staging, outName), redact(raw));
            entries.Add(outName);
        }
        catch (Exception ex)
        {
            warnings.Add($"{Path.GetFileName(sourcePath)} could not be read ({ex.GetType().Name}) — skipped");
        }
    }

    private static void AddLogTail(string staging, string? sourcePath, string outName,
        List<string> entries, List<string> warnings)
    {
        try
        {
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                warnings.Add($"{outName} source not found — skipped");
                return;
            }
            var tail = TailLines(sourcePath, LogTailLines);
            File.WriteAllText(Path.Combine(staging, outName), DiagnosticsRedactor.RedactLogText(tail));
            entries.Add(outName);
        }
        catch (Exception ex)
        {
            warnings.Add($"{outName} could not be read ({ex.GetType().Name}) — skipped");
        }
    }

    public const int MaxCrashReports = 5;

    // An unhandled exception kills the process before it can write to the normal log, so its report lives in <data>\crashes.
    // crash-index.txt also lists the graceful-shutdown markers: a start without a matching marker is a process that did not exit cleanly.
    private static void AddCrashReports(string staging, List<string> entries, List<string> warnings)
    {
        try
        {
            var dir = Path.Combine(AppPaths.DataDir, "crashes");
            if (!Directory.Exists(dir))
            {
                warnings.Add("no crashes folder - no crash report was ever written");
                return;
            }

            var index = new StringBuilder();
            index.AppendLine("Newest first. crash-* = unhandled exception report; shutdown-* = graceful exit marker.");
            foreach (var file in Directory.GetFiles(dir)
                         .OrderByDescending(File.GetLastWriteTimeUtc)
                         .Take(40))
            {
                index.AppendLine($"{File.GetLastWriteTime(file):yyyy-MM-dd HH:mm:ss}  {new FileInfo(file).Length,8} B  {Path.GetFileName(file)}");
            }
            AddText(staging, "crash-index.txt", index.ToString(), entries);

            var reports = Directory.GetFiles(dir, "crash-*.txt")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(MaxCrashReports)
                .ToList();
            if (reports.Count == 0)
                warnings.Add("crashes folder has no crash-*.txt report");
            foreach (var report in reports)
                AddLogTail(staging, report, Path.GetFileName(report), entries, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add($"crash reports could not be read ({ex.GetType().Name}) - skipped");
        }
    }

    private static string? ResolveInstallUpdateDir()
    {
        if (WindowsInstallDirOverride != null)
            return WindowsInstallDirOverride();
#if !PLATFORM_ANDROID
        return OperatingSystem.IsWindows() ? UpdateChecker.WindowsInstallDir : null;
#else
        return null;
#endif
    }

    private static void AddInstallUpdateLog(string staging, List<string> entries, List<string> warnings)
    {
        try
        {
            var installDir = ResolveInstallUpdateDir();
            if (string.IsNullOrWhiteSpace(installDir))
                return;

            var installUpdateLog = Path.Combine(installDir, "update.log");
            var dataUpdateLog = Path.Combine(AppPaths.LogsDir, "update.log");
            if (string.Equals(
                    Path.GetFullPath(installUpdateLog),
                    Path.GetFullPath(dataUpdateLog),
                    StringComparison.OrdinalIgnoreCase))
                return;

            if (File.Exists(installUpdateLog))
                AddLogTail(staging, installUpdateLog, "update-install.log", entries, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add($"update-install.log could not be read ({ex.GetType().Name}) — skipped");
        }
    }

    private static void AddInstallRollbackLogs(string staging, List<string> entries)
    {
        try
        {
            var installDir = ResolveInstallUpdateDir();
            if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir))
                return;

            foreach (var file in Directory.GetFiles(installDir, "rollback-*.log")
                         .OrderByDescending(File.GetLastWriteTimeUtc)
                         .Take(5))
            {
                AddOptionalLogTail(staging, file, Path.GetFileName(file), entries);
            }
        }
        catch
        {
            // optional rollback logs: ignore unreadable directories
        }
    }

    private static void AddRecentTempLogs(string staging, string tempDir, List<string> entries)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(tempDir) || !Directory.Exists(tempDir))
                return;
            if (OperatingSystem.IsMacOS() &&
                (File.GetUnixFileMode(tempDir) & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
                return;

            foreach (var file in Directory.EnumerateFiles(tempDir, "vpnrouter-update-*.log")
                         .Where(path => int.TryParse(Path.GetFileNameWithoutExtension(path)["vpnrouter-update-".Length..],
                             NumberStyles.None, CultureInfo.InvariantCulture, out var pid) && pid > 0)
                         .OrderByDescending(File.GetLastWriteTimeUtc)
                         .Take(3))
            {
                AddOptionalLogTail(staging, file, Path.GetFileName(file), entries);
            }
        }
        catch
        {
            // optional temp logs: ignore unreadable temp directories
        }
    }

    private static void AppendUpdateStateSection(StringBuilder sb)
    {
        sb.AppendLine("──── Update state ────");
        try
        {
            var appDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            var installDir = ResolveInstallUpdateDir();
            sb.AppendLine($"AppDir:            {appDir}");
            if (!string.IsNullOrWhiteSpace(installDir))
                sb.AppendLine($"InstallDir:        {installDir}");

            var dataReceipt = Path.Combine(AppPaths.DataDir, ".update-installed-version");
            var installReceipt = !string.IsNullOrWhiteSpace(installDir)
                ? Path.Combine(installDir, ".update-installed-version")
                : null;
            AppendReceiptPresence(sb, "DataReceipt", dataReceipt);
            if (installReceipt != null && !string.Equals(installReceipt, dataReceipt, StringComparison.OrdinalIgnoreCase))
                AppendReceiptPresence(sb, "InstallReceipt", installReceipt);

#if !PLATFORM_ANDROID
            var failureMarker = Path.Combine(appDir, UpdateBackup.FailureMarkerName);
#else
            var failureMarker = Path.Combine(appDir, ".update-failed");
#endif
            AppendFailureMarkerPresence(sb, "FailureMarker", failureMarker);
            AppendFilePresence(sb, "SelfRepairMarker", Path.Combine(AppPaths.DataDir, "self-repair-marker"));

            if (!string.IsNullOrWhiteSpace(installDir))
            {
                var backupDir = Path.Combine(installDir, "app.bak");
                sb.AppendLine($"BackupSnapshot:    {(Directory.Exists(backupDir) ? "present" : "absent")}");
                AppendFilePresence(sb, "BackupSnapshotId", Path.Combine(installDir, "app.bak.id"));
                AppendFilePresence(sb, "InstallUpdateLog", Path.Combine(installDir, "update.log"));
            }
            AppendFilePresence(sb, "DataUpdateLog", Path.Combine(AppPaths.LogsDir, "update.log"));
        }
        catch (Exception ex)
        {
            sb.AppendLine($"(update state unavailable: {ex.GetType().Name})");
        }

        static void AppendFilePresence(StringBuilder dest, string label, string path)
        {
            if (!File.Exists(path))
            {
                dest.AppendLine($"{label + ":",-19}absent");
                return;
            }
            var fi = new FileInfo(path);
            dest.AppendLine($"{label + ":",-19}present ({fi.Length} B, {fi.LastWriteTimeUtc:o})");
        }

        static void AppendReceiptPresence(StringBuilder dest, string label, string path)
        {
            if (!File.Exists(path))
            {
                dest.AppendLine($"{label + ":",-19}absent");
                return;
            }
            try
            {
                var fi = new FileInfo(path);
                var lines = ReadAllTextShared(path)
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var summary = lines.Length >= 2
                    ? $"started={DiagnosticsRedactor.RedactLogText(lines[0])}, prev={DiagnosticsRedactor.RedactLogText(lines[1])}"
                    : $"{fi.Length} B";
                dest.AppendLine($"{label + ":",-19}present ({summary}, mtime={fi.LastWriteTimeUtc:o})");
            }
            catch
            {
                AppendFilePresence(dest, label, path);
            }
        }

        static void AppendFailureMarkerPresence(StringBuilder dest, string label, string path)
        {
            if (!File.Exists(path))
            {
                dest.AppendLine($"{label + ":",-19}absent");
                return;
            }
            try
            {
                var fi = new FileInfo(path);
                var text = DiagnosticsRedactor.RedactLogText(ReadAllTextShared(path))
                    .Replace('\r', ' ')
                    .Replace('\n', ' ')
                    .Trim();
                if (text.Length > 160) text = text.Substring(0, 160) + "...";
                dest.AppendLine($"{label + ":",-19}present ({text}, mtime={fi.LastWriteTimeUtc:o})");
            }
            catch
            {
                AppendFilePresence(dest, label, path);
            }
        }
    }

    private static void AddOptionalLogTail(string staging, string path, string outName, List<string> entries)
    {
        try
        {
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return;
            File.WriteAllText(Path.Combine(staging, outName), DiagnosticsRedactor.RedactLogText(TailLines(path, 2_000)));
            entries.Add(outName);
        }
        catch
        {
            // optional file: a missing or locked one is not worth a warning
        }
    }

    internal static List<string> FindRecentAppLogs()
    {
        try
        {
            if (!Directory.Exists(AppPaths.LogsDir)) return new List<string>();
            var all = Directory.GetFiles(AppPaths.LogsDir, "vpnrouter*.log")
                .Where(f => !Path.GetFileName(f).Contains("launch-error", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (all.Count == 0) return new List<string>();

            var cutoff = DateTime.UtcNow - TimeSpan.FromDays(LogWindowDays);
            var recent = all
                .Where(f => File.GetLastWriteTimeUtc(f) >= cutoff)
                .OrderBy(File.GetLastWriteTimeUtc)
                .ToList();

            if (recent.Count == 0)
                recent.Add(all.OrderByDescending(File.GetLastWriteTimeUtc).First());

            return recent;
        }
        catch { return new List<string>(); }
    }

    private static string ReadAllTextShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sr = new StreamReader(fs);
        return sr.ReadToEnd();
    }

    internal static string TailLines(string path, int maxLines, long maxReadBytes = MaxTailReadBytes)
    {
        if (maxLines <= 0) return string.Empty;
        if (maxReadBytes <= 0) maxReadBytes = MaxTailReadBytes;

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        bool seeked = fs.Length > maxReadBytes;
        if (seeked) fs.Seek(-maxReadBytes, SeekOrigin.End);

        using var sr = new StreamReader(fs);
        string? discardedFirstLine = seeked ? sr.ReadLine() : null;

        var ring = new string[maxLines];
        int count = 0;
        string? line;
        while ((line = sr.ReadLine()) != null)
        {
            ring[count % maxLines] = line;
            count++;
        }

        if (count == 0)
            return discardedFirstLine ?? string.Empty;

        int keep = Math.Min(count, maxLines);
        int start = count >= maxLines ? count % maxLines : 0;
        var sb = new StringBuilder();
        for (int i = 0; i < keep; i++)
        {
            if (i > 0) sb.Append(Environment.NewLine);
            sb.Append(ring[(start + i) % maxLines]);
        }
        return sb.ToString();
    }

    private static string ResolveDestination(string? destinationDir)
    {
        if (!string.IsNullOrWhiteSpace(destinationDir)) return destinationDir!;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrEmpty(desktop)) return desktop;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return !string.IsNullOrEmpty(home) ? home : Path.GetTempPath();
    }
}
