using System;
using System.Diagnostics;
using System.Text.Json;
using VPNRouter.Core;
using VPNRouter.Core.Platform.macOS;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class UnixOwnedProcessSignalTests
{
    [Fact]
    public void LinuxPidFdSignal_RejectsWrongIdentityAndPreservesChild()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux pidfd behavior only");

        var (child, exePath) = StartControlledChild();
        try
        {
            var identity = ProcessOwnership.TryReadOwnedSingBoxIdentity(child);
            Assert.NotNull(identity);
            var wrongStart = identity.Value with
            {
                StartedAtUtcTicks = identity.Value.StartedAtUtcTicks + 1
            };
            var wrongPath = identity.Value with
            {
                ExecutablePath = identity.Value.ExecutablePath + ".not-owned"
            };

            Assert.Equal(
                UnixOwnedSignalResult.IdentityMismatch,
                UnixOwnedProcessSignal.SignalLinux(wrongStart, signal: 15));
            Assert.False(child.HasExited);
            Assert.Equal(
                UnixOwnedSignalResult.IdentityMismatch,
                UnixOwnedProcessSignal.SignalLinux(wrongPath, signal: 15));
            Assert.False(child.HasExited);
            Assert.Equal(
                UnixOwnedSignalResult.Unsupported,
                UnixOwnedProcessSignal.SignalLinux(identity.Value, signal: 1));
            Assert.False(child.HasExited);
        }
        finally
        {
            StopControlledChild(child, exePath);
        }
    }

    [Fact]
    public void LinuxPidFdSignal_SignalsOnlyControlledMatchingChild()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux pidfd behavior only");

        var (child, exePath) = StartControlledChild();
        try
        {
            var identity = ProcessOwnership.TryReadOwnedSingBoxIdentity(child);
            Assert.NotNull(identity);

            var result = UnixOwnedProcessSignal.SignalLinux(identity.Value, signal: 15);

            Assert.Equal(UnixOwnedSignalResult.Signaled, result);
            Assert.True(child.WaitForExit(5000));
        }
        finally
        {
            StopControlledChild(child, exePath);
        }
    }

    private static (Process child, string exePath) StartControlledChild()
    {
        var fixtureDir = Path.Combine(AppPaths.BinDir, $"fixture-{Guid.NewGuid():N}");
        Directory.CreateDirectory(fixtureDir);
        var testExe = Path.Combine(fixtureDir, "sleep");
        File.Copy("/bin/sleep", testExe, overwrite: true);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(testExe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var child = Process.Start(new ProcessStartInfo(testExe, "30")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
        if (child == null)
        {
            try { Directory.Delete(fixtureDir, recursive: true); } catch { }
            throw new InvalidOperationException("Could not start controlled sleep child.");
        }
        return (child, testExe);
    }

    private static void StopControlledChild(Process child, string? exePath = null)
    {
        try
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit(5000);
            }
        }
        catch
        {
        }
        finally
        {
            if (!string.IsNullOrEmpty(exePath))
            {
                try
                {
                    var parentDir = Path.GetDirectoryName(exePath);
                    if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir))
                    {
                        Directory.Delete(parentDir, recursive: true);
                    }
                    else if (File.Exists(exePath))
                    {
                        File.Delete(exePath);
                    }
                }
                catch { }
            }
        }
    }
}
