using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VPNRouter.Core.Services.Diagnostics;
using Xunit;

namespace VPNRouter.Tests;

public sealed class DiagnosticsArchiveRetentionTests : IDisposable
{
    private readonly string _root;

    public DiagnosticsArchiveRetentionTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"vpnrouter-diag-retention-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void PruneOldExportDirs_KeepsLatestAndLeavesUnrelatedDirsUntouched()
    {
        var unrelated = Directory.CreateDirectory(Path.Combine(_root, "other-folder")).FullName;
        var created = new List<string>();
        var baseTime = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);

        for (var i = 0; i < 8; i++)
        {
            var stamp = baseTime.AddMinutes(i).ToString("yyyyMMdd-HHmmss");
            var dir = Path.Combine(_root, $"{DiagnosticsArchiveRetention.ExportDirPrefix}{stamp}-{i:D2}");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"VPNRouter-diagnostics-{stamp}.zip"), $"zip-{i}");
            Directory.SetLastWriteTimeUtc(dir, baseTime.AddMinutes(i));
            created.Add(dir);

            DiagnosticsArchiveRetention.PruneOldExportDirs(
                _root,
                DiagnosticsArchiveRetention.DefaultMaxRetainedExports,
                protectedDir: dir);
        }

        var remainingExports = Directory.GetDirectories(_root)
            .Where(d => Path.GetFileName(d).StartsWith(DiagnosticsArchiveRetention.ExportDirPrefix, StringComparison.Ordinal))
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(DiagnosticsArchiveRetention.DefaultMaxRetainedExports, remainingExports.Length);
        Assert.Equal(created.Skip(3).ToArray(), remainingExports);
        Assert.True(Directory.Exists(unrelated));
    }

    [Fact]
    public void PruneOldExportDirs_NeverDeletesProtectedActiveExportEvenWhenOlder()
    {
        var baseTime = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        var activeDir = Path.Combine(_root, $"{DiagnosticsArchiveRetention.ExportDirPrefix}20261225-090000-active");
        Directory.CreateDirectory(activeDir);
        File.WriteAllText(Path.Combine(activeDir, "VPNRouter-diagnostics-20261225-090000.zip"), "active");
        Directory.SetLastWriteTimeUtc(activeDir, baseTime.AddHours(-3));

        var newerDirs = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            var stamp = baseTime.AddMinutes(i).ToString("yyyyMMdd-HHmmss");
            var dir = Path.Combine(_root, $"{DiagnosticsArchiveRetention.ExportDirPrefix}{stamp}-{i:D2}");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"VPNRouter-diagnostics-{stamp}.zip"), $"zip-{i}");
            Directory.SetLastWriteTimeUtc(dir, baseTime.AddMinutes(i));
            newerDirs.Add(dir);
        }

        DiagnosticsArchiveRetention.PruneOldExportDirs(_root, maxRetained: 3, protectedDir: activeDir);

        Assert.True(Directory.Exists(activeDir));
        var remaining = Directory.GetDirectories(_root);
        Assert.Equal(3, remaining.Length);
        Assert.Contains(activeDir, remaining);
        Assert.Contains(newerDirs[5], remaining);
        Assert.Contains(newerDirs[4], remaining);
    }
}
