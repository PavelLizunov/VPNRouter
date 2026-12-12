using System.IO;
using System.Linq;
using System.Threading;
using VPNRouter.Core;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class ServiceAppCoexistenceTests
{
    [Fact]
    public void TunOwnershipLock_InstanceAfterDispose_ReturnsUsableReplacement()
    {
        var disposed = TunOwnershipLock.Instance();
        disposed.Dispose();

        var replacement = TunOwnershipLock.Instance();
        try
        {
            Assert.NotSame(disposed, replacement);
            Assert.False(IsDisposed(replacement));
        }
        finally
        {
            replacement.Dispose();
        }
    }

    [Fact]
    public void TunOwnershipLock_ReconnectReplacement_RearmsOwnerMonitor()
    {
        TunOwnershipLock.Instance().Dispose();
        var first = TunOwnershipLock.Instance();
        using var firstSemaphore = SeedProcessOnlyOwnership(first);
        ProcessOwnership.ConfiguredExePath = UniqueMissingExecutable("first");
        var firstMonitor = OwnerMonitor(first);
        Assert.NotNull(firstMonitor);
        Assert.False(firstMonitor!.IsCancellationRequested);

        first.Dispose();

        var second = TunOwnershipLock.Instance();
        Semaphore? secondSemaphore = null;
        try
        {
            secondSemaphore = SeedProcessOnlyOwnership(second);
            ProcessOwnership.ConfiguredExePath = UniqueMissingExecutable("second");
            var secondMonitor = OwnerMonitor(second);

            Assert.NotSame(first, second);
            Assert.NotNull(secondMonitor);
            Assert.NotSame(firstMonitor, secondMonitor);
            Assert.False(secondMonitor!.IsCancellationRequested);
        }
        finally
        {
            ProcessOwnership.ConfiguredExePath = null;
            if (!IsDisposed(second))
                second.Dispose();
            else
                SetField(second, "_owned", false);
            secondSemaphore?.Dispose();
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void CleanupReservation_RequiresAndHoldsWindowsSemaphore(int initialCount, bool expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows TUN reservation");
        using var semaphore = new Semaphore(initialCount, 1);
        using var reservation = new TunOwnershipLock();
        SetField(reservation, "_semaphore", semaphore);

        Assert.Equal(expected, reservation.TryReserveForCleanup());
        Assert.False(semaphore.WaitOne(0));
    }

    [Fact]
    public void CleanupReservation_WindowsSemaphoreUnavailable_DoesNotAuthorizeCleanup()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows TUN reservation");
        using var reservation = new TunOwnershipLock();
        var semaphore = new Semaphore(1, 1);
        semaphore.Dispose();
        SetField(reservation, "_semaphore", semaphore);

        Assert.False(reservation.TryReserveForCleanup());
    }

    [Fact]
    public void CleanupReservation_BlocksCleanupWhileAnotherOwnerExistsAndHoldsLeaseDuringCleanup()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsLinux(), "Requires a managed TUN lease.");
        var previousRuntimeDir = LinuxTunOwnership.OverrideRuntimeDirectory;
        var root = Directory.CreateTempSubdirectory();
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(root.FullName, AppPaths.PrivateUnixDirectoryMode);
            LinuxTunOwnership.OverrideRuntimeDirectory = root.FullName;
        }

        try
        {
            var cleanupCalls = 0;
            using (var owner = new TunOwnershipLock())
            {
                Assert.True(owner.TryReserveForCleanup());
                TunOwnershipLock.RunWithCleanupReservation(() => cleanupCalls++);
                Assert.Equal(0, cleanupCalls);
                Assert.True(owner.HasOwnership);
            }

            TunOwnershipLock.RunWithCleanupReservation(() =>
            {
                using var contender = new TunOwnershipLock();
                Assert.False(contender.TryReserveForCleanup());
                cleanupCalls++;
            });
            Assert.Equal(1, cleanupCalls);
            using var nextOwner = new TunOwnershipLock();
            Assert.True(nextOwner.TryReserveForCleanup());
        }
        finally
        {
            LinuxTunOwnership.OverrideRuntimeDirectory = previousRuntimeDir;
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void DryRunPreview_ReplacesOnlyThePreview()
    {
        var previousDataDir = AppPaths.DataDir;
        var root = Directory.CreateTempSubdirectory();
        AppPaths.OverrideDataDir(root.FullName);
        try
        {
            Directory.CreateDirectory(AppPaths.ConfigDir);
            const string liveJson = "{\"route\":{\"final\":\"proxy\"}}";
            File.WriteAllText(AppPaths.CurrentConfigPath, liveJson);
            var preview = AppPaths.WriteSingBoxConfigPreview("{}");
            const string updatedPreview = "{\"route\":{\"final\":\"direct\"}}";
            Assert.Equal(preview, AppPaths.WriteSingBoxConfigPreview(updatedPreview));
            Assert.Equal(Path.Combine(AppPaths.ConfigDir, "dry-run.json"), preview);
            Assert.Equal(updatedPreview, File.ReadAllText(preview));
            Assert.Equal(liveJson, File.ReadAllText(AppPaths.CurrentConfigPath));
            Assert.Empty(Directory.GetFiles(AppPaths.ConfigDir, "*.tmp"));
        }
        finally
        {
            AppPaths.OverrideDataDir(previousDataDir);
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void WatcherShutdown_UsesOwnedDisposalAndCliRoutesSweepsThroughReservation()
    {
        var service = Assert.IsType<string>(LoadSource("VPNRouter.Service", "VPNRouterService.cs"));
        var startup = service.IndexOf("private async Task AutostartVpnAsync", StringComparison.Ordinal);
        var ownership = service.IndexOf("TunOwnershipLock.IsOwnedByAnyone()", startup, StringComparison.Ordinal);
        var construction = service.IndexOf(".CreateVpnEngine(", startup, StringComparison.Ordinal);
        Assert.True(startup < ownership && ownership < construction);

        var shutdown = service[service.IndexOf("public override async Task StopAsync", StringComparison.Ordinal)..];
        Assert.Contains("_engine?.DisposeOwnedSession()", shutdown);
        Assert.DoesNotContain("_engine?.Stop()", shutdown);

        var cli = Assert.IsType<string>(LoadSource("VPNRouter.CLI", "Commands", "StartCommand.cs"));
        Assert.Contains("FirewallManager.TryCleanupUnownedRules", cli);
        Assert.DoesNotContain("TryCleanupOrphanedRulesSafe", cli);
        Assert.Contains("AppPaths.WriteSingBoxConfigPreview(configJson)", cli);
    }

    private static string? LoadSource(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (var i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        return null;
    }

    private static string StripLineComments(string src)
    {
        return string.Join('\n',
            src.Split('\n').Select(l =>
                l.Contains("//") ? l[..l.IndexOf("//")] : l));
    }

    private static bool IsDisposed(TunOwnershipLock instance)
        => (bool)GetField(instance, "_disposed")!;

    private static CancellationTokenSource? OwnerMonitor(TunOwnershipLock instance)
        => GetField(instance, "_ownerRecordMonitorCts") as CancellationTokenSource;

    private static Semaphore SeedProcessOnlyOwnership(TunOwnershipLock instance)
    {
        var semaphore = new Semaphore(1, 1);
        Assert.True(semaphore.WaitOne(0));
        SetField(instance, "_semaphore", semaphore);
        SetField(instance, "_owned", true);
        return semaphore;
    }

    private static string UniqueMissingExecutable(string label)
        => Path.Combine(
            Path.GetTempPath(),
            $"vpnrouter-owner-monitor-{label}-{System.Guid.NewGuid():N}.exe");

    private static object? GetField(TunOwnershipLock instance, string fieldName)
    {
        var field = typeof(TunOwnershipLock).GetField(
            fieldName,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);
        return field!.GetValue(instance);
    }

    private static void SetField(TunOwnershipLock instance, string fieldName, object? value)
    {
        var field = typeof(TunOwnershipLock).GetField(
            fieldName,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);
        field!.SetValue(instance, value);
    }

    private static string ExtractStartupRegion(string src)
    {
        var idx = src.IndexOf("OrphanCleanup.KillOrphans", System.StringComparison.Ordinal);
        if (idx < 0) return src;
        var start = System.Math.Max(0, idx - 800);
        var end = System.Math.Min(src.Length, idx + 800);
        return src.Substring(start, end - start);
    }
}
