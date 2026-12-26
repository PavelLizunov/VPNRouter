using System.Globalization;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Services.Diagnostics;

namespace VPNRouter.Core.Services;

public partial class UpdateChecker
{
    private const long MaxReceiptLogReadBytes = 64 * 1024;
    private const int MaxReceiptReasonLength = 240;
    private static readonly TimeSpan ReceiptLogClockSkewTolerance = TimeSpan.FromSeconds(5);
    internal const string UpdateHelperDidNotWriteLogReason =
        "Update helper did not write update.log after update started (it may have been blocked by antivirus or exited before starting).";
    internal static bool IsVersionDowngrade(string currentVersion, string targetVersion) =>
        TryParseSemVer(currentVersion, out var current) &&
        TryParseSemVer(targetVersion, out var target) &&
        target.CompareTo(current) < 0;

    internal static bool ShouldWriteInstallReceipt(string currentVersion, string targetVersion) =>
        !IsVersionDowngrade(currentVersion, targetVersion);

    internal static void DeleteInstallReceiptForDowngrade(string? dataDir = null)
    {
        if (dataDir is null && UseProtectedWindowsReceipt)
            DeleteInstallReceiptForDowngrade(WindowsInstallDir);
        var receiptPath = Path.Combine(dataDir ?? AppPaths.DataDir, ".update-installed-version");
        if (!File.Exists(receiptPath))
            return;
        File.Delete(receiptPath);
        if (File.Exists(receiptPath))
            throw new IOException(Strings.DowngradeReceiptCleanupFailed);
    }

    internal static string? BackupConfigForDowngrade(
        string targetVersion,
        string? configPath = null)
    {
        if (!TryParseSemVer(targetVersion, out _))
            throw new InvalidOperationException(Strings.DowngradeInvalidVersion);

        configPath ??= AppPaths.ConfigYamlPath;
        using var source = OpenDowngradeConfig(configPath);
        if (source == null)
            return null;

        CheckSavedConfigForDowngrade(targetVersion, source);
        var backupPath =
            $"{configPath}.before-downgrade-to-{targetVersion}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}";
        using var destination = AppPaths.CreatePrivateFile(backupPath);
        source.CopyTo(destination);
        destination.Flush(flushToDisk: true);
        return backupPath;
    }

    private static FileStream? OpenDowngradeConfig(string path)
    {
        // Only a missing file means there is no saved profile to protect.
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(Strings.RollbackConfigUnreadable);
        }
    }

    internal static void CheckSavedConfigForDowngrade(string targetVersion, string configPath)
    {
        if (RollbackConfigCompatibility.SupportsHysteriaPins(targetVersion)) return;
        using var source = OpenDowngradeConfig(configPath);
        if (source != null) CheckSavedConfigForDowngrade(targetVersion, source);
    }

    private static void CheckSavedConfigForDowngrade(string targetVersion, FileStream source)
    {
        if (RollbackConfigCompatibility.SupportsHysteriaPins(targetVersion)) return;
        // Recheck the same stream that will be backed up. Never migrate or rewrite it on refusal.
        using var reader = new StreamReader(source, leaveOpen: true);
        var saved = SettingsLoader.ParseLiveCandidate(reader.ReadToEnd())
            ?? throw new InvalidOperationException(Strings.RollbackConfigUnreadable);
        if (RollbackConfigCompatibility.HasSavedHysteriaPins(saved))
            throw new InvalidOperationException(Strings.RollbackAssistanceIncompatibleBody(
                RollbackConfigCompatibility.HysteriaServerPin));
        source.Position = 0;
    }

    private static bool UseProtectedWindowsReceipt => OperatingSystem.IsWindows() && ZapretRuntimeDirectory.TestRoot is null;
    internal static string WindowsInstallDir => UpdateBackup.SnapshotInstallDirectory(AppContext.BaseDirectory)
        ?? Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    public static string? CheckInstallReceipt(
        string currentVersion,
        string? receiptPathOverride = null,
        string? updateLogPathOverride = null)
    {
        try
        {
            var protectedReceipt = UseProtectedWindowsReceipt ? Path.Combine(WindowsInstallDir, ".update-installed-version") : null;
            var receiptPath = receiptPathOverride ??
                (protectedReceipt != null && File.Exists(protectedReceipt)
                    ? protectedReceipt
                    : Path.Combine(AppPaths.DataDir, ".update-installed-version"));
            if (!File.Exists(receiptPath))
                return null;

            var lines = File.ReadAllLines(receiptPath);
            if (lines.Length < 2) { TryDelete(receiptPath); return null; }
            DateTimeOffset? receiptTimestampUtc = DateTimeOffset.TryParse(
                lines[0].Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsedReceiptUtc)
                ? parsedReceiptUtc
                : null;
            var previousVersion = lines[1].Trim();

            if (!TryParseSemVer(previousVersion, out var prev) ||
                !TryParseSemVer(currentVersion, out var cur))
            {
                TryDelete(receiptPath);
                return null;
            }

            if (cur.CompareTo(prev) > 0)
            {
                // Capture the confirmed previous installation before the receipt
                // is consumed. This is evidence for the rollback assistant, not
                // proof that the old configuration worked.
                ConnectionRollbackHistory.CapturePreviousInstalledVersion(
                    previousVersion, "update-receipt");
                TryDelete(receiptPath);
                return null;
            }

            var updateLogPath = updateLogPathOverride
                ?? Path.Combine(receiptPath == protectedReceipt ? WindowsInstallDir : AppPaths.LogsDir, "update.log");
            string? reason;
            if (receiptTimestampUtc is { } attemptUtc &&
                IsUpdateLogMissingOrPredatesAttempt(updateLogPath, attemptUtc))
            {
                reason = UpdateHelperDidNotWriteLogReason;
            }
            else
            {
                reason = TryReadLastUpdateFailureReason(updateLogPath);
            }
            return string.IsNullOrEmpty(reason)
                ? $"Last update attempt did not take effect. Still running {currentVersion}. See {updateLogPath} for details."
                : $"Last update attempt did not take effect. Still running {currentVersion}. Reason: {reason} See {updateLogPath} for details.";
        }
        catch { return null; }

        static void TryDelete(string p) { try { File.Delete(p); } catch { } }
    }

    internal static bool IsUpdateLogMissingOrPredatesAttempt(string updateLogPath, DateTimeOffset attemptStartedUtc)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(updateLogPath) || !File.Exists(updateLogPath))
                return true;
            var logWriteUtc = new DateTimeOffset(File.GetLastWriteTimeUtc(updateLogPath), TimeSpan.Zero);
            return logWriteUtc < attemptStartedUtc - ReceiptLogClockSkewTolerance;
        }
        catch
        {
            return false;
        }
    }

    internal static string? TryReadLastUpdateFailureReason(string updateLogPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(updateLogPath) || !File.Exists(updateLogPath))
                return null;

            string text;
            using (var fs = new FileStream(updateLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var seeked = fs.Length > MaxReceiptLogReadBytes;
                if (seeked) fs.Seek(-MaxReceiptLogReadBytes, SeekOrigin.End);
                using var sr = new StreamReader(fs);
                if (seeked) sr.ReadLine();
                text = sr.ReadToEnd();
            }

            var lines = text
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length == 0)
                return null;

            var runStart = 0;
            for (var i = lines.Length - 1; i >= 0; i--)
            {
                if (IsUpdateRunHeader(lines[i]))
                {
                    runStart = i;
                    break;
                }
            }

            string? explicitError = null;
            var completedCleanly = false;
            string? lastDetailLine = null;
            for (var i = runStart; i < lines.Length; i++)
            {
                var stripped = StripLeadingTimestamp(lines[i]);
                if (string.IsNullOrWhiteSpace(stripped))
                    continue;

                if (TryStripErrorPrefix(stripped, out var errorDetail))
                {
                    explicitError = errorDetail;
                    continue;
                }

                if (IsCleanCompletionLine(stripped))
                {
                    completedCleanly = true;
                    continue;
                }

                if (!IsUpdateRunHeader(lines[i]) &&
                    !stripped.StartsWith("Relaunching ", StringComparison.OrdinalIgnoreCase) &&
                    !stripped.StartsWith("Relaunched ", StringComparison.OrdinalIgnoreCase))
                {
                    lastDetailLine = stripped;
                }
            }

            var candidate = explicitError ?? (completedCleanly ? null : lastDetailLine);
            if (string.IsNullOrWhiteSpace(candidate))
                return null;

            var redacted = DiagnosticsRedactor.RedactLogText(candidate)
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Trim();
            if (string.IsNullOrEmpty(redacted))
                return null;

            return redacted.Length <= MaxReceiptReasonLength
                ? redacted
                : redacted.Substring(0, MaxReceiptReasonLength) + "...";
        }
        catch
        {
            return null;
        }
    }

    private static bool IsUpdateRunHeader(string line) =>
        line.Contains("Windows update publisher started", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("VPNRouter macOS updater", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Linux update started", StringComparison.OrdinalIgnoreCase);

    private static bool IsCleanCompletionLine(string stripped) =>
        stripped.Equals("helper done", StringComparison.OrdinalIgnoreCase) ||
        stripped.Equals("Done.", StringComparison.OrdinalIgnoreCase) ||
        stripped.StartsWith("Update successful", StringComparison.OrdinalIgnoreCase);

    private static string StripLeadingTimestamp(string line)
    {
        if (line.Length > 2 && line[0] == '[')
        {
            var close = line.IndexOf(']');
            if (close > 0 && close < 40)
                return line.Substring(close + 1).Trim();
        }
        return line.Trim();
    }

    private static bool TryStripErrorPrefix(string line, out string detail)
    {
        foreach (var prefix in new[] { "ERROR:", "FAIL:", "FATAL:", "ABORT:" })
        {
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                detail = line.Substring(prefix.Length).Trim();
                return !string.IsNullOrEmpty(detail);
            }
        }
        detail = string.Empty;
        return false;
    }

    private void TryWriteInstallReceipt(string logPath, Action<string> log)
    {
        try
        {
            var receiptPath = Path.Combine(AppPaths.DataDir, ".update-installed-version");
            File.WriteAllText(receiptPath, $"{DateTime.UtcNow:o}\n{_currentVersion}\n");
            log($"Receipt written: {receiptPath}");
        }
        catch (Exception ex)
        {
            log($"Receipt write failed: {ex.Message}");
        }
    }

    private void TryWriteInstallReceipt()
    {
        try
        {
            var receiptPath = Path.Combine(WindowsInstallDir, ".update-installed-version");
            File.WriteAllText(receiptPath, $"{DateTime.UtcNow:o}\n{_currentVersion}\n");
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Install receipt write failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
