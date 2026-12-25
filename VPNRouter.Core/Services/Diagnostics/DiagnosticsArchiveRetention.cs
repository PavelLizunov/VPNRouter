using System;
using System.IO;
using System.Linq;

namespace VPNRouter.Core.Services.Diagnostics;

/// <summary>
/// Keeps only the most recent per-export diagnostics directories under a diagnostics root
/// while never deleting the active export directory being shared.
/// </summary>
public static class DiagnosticsArchiveRetention
{
    public const string ExportDirPrefix = "vpnrouter-diag-";

    public const int DefaultMaxRetainedExports = 5;

    public static void PruneOldExportDirs(
        string diagnosticsRoot,
        int maxRetained = DefaultMaxRetainedExports,
        string? protectedDir = null)
    {
        if (maxRetained < 1) maxRetained = 1;
        if (string.IsNullOrWhiteSpace(diagnosticsRoot) || !Directory.Exists(diagnosticsRoot)) return;

        string[] allDirs;
        try
        {
            allDirs = Directory.GetDirectories(diagnosticsRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        var exportDirs = allDirs
            .Where(d => Path.GetFileName(d).StartsWith(ExportDirPrefix, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (exportDirs.Length <= maxRetained) return;

        var protectedNormalized = string.IsNullOrWhiteSpace(protectedDir)
            ? null
            : NormalizePath(protectedDir);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var protectedExists = protectedNormalized is not null
            && exportDirs.Any(d => string.Equals(NormalizePath(d), protectedNormalized, comparison));

        var keepFromOthers = Math.Max(0, maxRetained - (protectedExists ? 1 : 0));

        var toDelete = exportDirs
            .Where(d => protectedNormalized is null || !string.Equals(NormalizePath(d), protectedNormalized, comparison))
            .OrderByDescending(GetSortTimestampUtc)
            .ThenByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Skip(keepFromOthers);

        foreach (var dir in toDelete)
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skip locked or still-shared directories; remaining older exports still get pruned.
            }
        }
    }

    private static DateTime GetSortTimestampUtc(string path)
    {
        try { return Directory.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    private static string NormalizePath(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
