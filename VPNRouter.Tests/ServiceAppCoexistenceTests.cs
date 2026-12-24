using System.IO;
using System.Linq;
using System.Threading;
using VPNRouter.Core;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class ServiceAppCoexistenceTests
{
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
}
