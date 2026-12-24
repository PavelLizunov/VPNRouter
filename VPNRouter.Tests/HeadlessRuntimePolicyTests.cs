#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.FreeConfigs;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public class HeadlessRuntimePolicyTests : IDisposable
{
    private readonly string _savedDataDir;
    private readonly string _testDataDir;
    private readonly string? _savedRuntimeDir;

    public HeadlessRuntimePolicyTests()
    {
        SingBoxFeatures.ResetForTests();
        SingBoxRuntimePolicy.GeteuidOverrideForTests = () => 1000;

        _savedDataDir = AppPaths.DataDir;
        _testDataDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-policy-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDataDir);
        AppPaths.OverrideDataDir(_testDataDir);
        AppPaths.EnsureDirectories();

        _savedRuntimeDir = LinuxTunOwnership.OverrideRuntimeDirectory;
        if (OperatingSystem.IsLinux())
        {
            var runtime = Path.Combine(_testDataDir, "runtime");
            Directory.CreateDirectory(runtime, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            LinuxTunOwnership.OverrideRuntimeDirectory = runtime;
        }

        ReleaseSingletonTunLockBestEffort();
    }

    public void Dispose()
    {
        SingBoxFeatures.ResetForTests();
        SingBoxRuntimePolicy.GeteuidOverrideForTests = null;

        ReleaseSingletonTunLockBestEffort();

        if (OperatingSystem.IsLinux())
        {
            LinuxTunOwnership.OverrideRuntimeDirectory = _savedRuntimeDir;
        }

        AppPaths.OverrideDataDir(_savedDataDir);
        try
        {
            if (Directory.Exists(_testDataDir))
                Directory.Delete(_testDataDir, recursive: true);
        }
        catch { /* best effort */ }
    }

    private static void ReleaseSingletonTunLockBestEffort()
    {
        try
        {
            var lockInstance = TunOwnershipLock.Instance(null);
            lockInstance.Release();
            lockInstance.Dispose();
        }
        catch
        {
        }
    }

    [Fact]
    public void UntrustedFile_InitialHashMismatch_ThrowsUntrustedFailure()
    {
        var tempFile = Path.Combine(_testDataDir, "untrusted-sb-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(tempFile, new byte[] { 0x01, 0x02, 0x03 });

        try
        {
            var wrongHash = new string('a', 64);
            var policy = SingBoxRuntimePolicy.ForTestFile(tempFile, wrongHash);
            using var _ = SingBoxRuntimePolicy.EnterScope(policy);

            Assert.False(policy.IsAvailable);

            var ex = Assert.Throws<SingBoxRuntimePolicyException>(() => policy.Authorize(SingBoxRuntimeOperation.Start));
            Assert.Equal(SingBoxRuntimeFailure.Untrusted, ex.Failure);
            Assert.Equal(SingBoxRuntimeOperation.Start, ex.Operation);
            Assert.Equal("sing-box runtime is unavailable or untrusted.", ex.Message);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void RefuseRootLaunch_WhenEuidZero()
    {
        var tempFile = Path.Combine(_testDataDir, "root-sb-" + Guid.NewGuid().ToString("N") + ".bin");
        var bytes = new byte[] { 0x01, 0x02 };
        File.WriteAllBytes(tempFile, bytes);

        try
        {
            using var sha = SHA256.Create();
            var hash = Convert.ToHexString(sha.ComputeHash(bytes));

            var policy = SingBoxRuntimePolicy.ForTestFile(tempFile, hash);
            using var _ = SingBoxRuntimePolicy.EnterScope(policy);

            // Normal non-root operation succeeds
            SingBoxRuntimePolicy.GeteuidOverrideForTests = () => 1000;
            Assert.True(policy.IsAvailable);
            policy.Authorize(SingBoxRuntimeOperation.Inspect);
            policy.Authorize(SingBoxRuntimeOperation.Probe);
            policy.Authorize(SingBoxRuntimeOperation.Verify);
            policy.Authorize(SingBoxRuntimeOperation.Start);
            policy.Authorize(SingBoxRuntimeOperation.Restart);

            // Simulate EUID = 0 (root)
            SingBoxRuntimePolicy.GeteuidOverrideForTests = () => 0;

            // IsAvailable must be consistent with executable operation authorization -> false for root
            Assert.False(policy.IsAvailable);

            var exProbe = Assert.Throws<SingBoxRuntimePolicyException>(() => policy.Authorize(SingBoxRuntimeOperation.Probe));
            Assert.Equal(SingBoxRuntimeFailure.Untrusted, exProbe.Failure);
            Assert.Equal(SingBoxRuntimeOperation.Probe, exProbe.Operation);

            var exVerify = Assert.Throws<SingBoxRuntimePolicyException>(() => policy.Authorize(SingBoxRuntimeOperation.Verify));
            Assert.Equal(SingBoxRuntimeFailure.Untrusted, exVerify.Failure);
            Assert.Equal(SingBoxRuntimeOperation.Verify, exVerify.Operation);

            var exStart = Assert.Throws<SingBoxRuntimePolicyException>(() => policy.Authorize(SingBoxRuntimeOperation.Start));
            Assert.Equal(SingBoxRuntimeFailure.Untrusted, exStart.Failure);
            Assert.Equal(SingBoxRuntimeOperation.Start, exStart.Operation);

            var exRestart = Assert.Throws<SingBoxRuntimePolicyException>(() => policy.Authorize(SingBoxRuntimeOperation.Restart));
            Assert.Equal(SingBoxRuntimeFailure.Untrusted, exRestart.Failure);
            Assert.Equal(SingBoxRuntimeOperation.Restart, exRestart.Operation);
        }
        finally
        {
            SingBoxRuntimePolicy.GeteuidOverrideForTests = () => 1000;
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void SymlinkLeaf_ThrowsUntrustedFailure()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var targetFile = Path.Combine(_testDataDir, "target-sb-" + Guid.NewGuid().ToString("N") + ".bin");
        var symlinkFile = Path.Combine(_testDataDir, "symlink-sb-" + Guid.NewGuid().ToString("N") + ".bin");
        var bytes = new byte[] { 0x05, 0x06, 0x07 };
        File.WriteAllBytes(targetFile, bytes);

        try
        {
            File.CreateSymbolicLink(symlinkFile, targetFile);

            using var sha = SHA256.Create();
            var hash = Convert.ToHexString(sha.ComputeHash(bytes));

            var policy = SingBoxRuntimePolicy.ForTestFile(symlinkFile, hash);
            using var _ = SingBoxRuntimePolicy.EnterScope(policy);

            Assert.False(policy.IsAvailable);

            var ex = Assert.Throws<SingBoxRuntimePolicyException>(() => policy.Authorize(SingBoxRuntimeOperation.Inspect));
            Assert.Equal(SingBoxRuntimeFailure.Untrusted, ex.Failure);
            Assert.Equal(SingBoxRuntimeOperation.Inspect, ex.Operation);
            Assert.Equal("sing-box runtime is unavailable or untrusted.", ex.Message);
        }
        finally
        {
            try { File.Delete(symlinkFile); } catch { }
            try { File.Delete(targetFile); } catch { }
        }
    }

    [Fact]
    public void SingBoxManager_TamperOnRestart_ThrowsChangedFailure_AndAbortsRestart_OnLinux()
    {
        // Linux only: calling manager Start/Restart avoids Windows adapter cleanup.
        // This test provides genuine Linux policy evidence and does not claim Windows evidence.
        if (!OperatingSystem.IsLinux())
            return;

        var tempFile = Path.Combine(_testDataDir, "tamper-sb-" + Guid.NewGuid().ToString("N") + ".bin");
        var originalBytes = new byte[] { 0x11, 0x22, 0x33, 0x44 };
        File.WriteAllBytes(tempFile, originalBytes);

        try
        {
            using var sha = SHA256.Create();
            var hash = Convert.ToHexString(sha.ComputeHash(originalBytes));
            var policy = SingBoxRuntimePolicy.ForTestFile(tempFile, hash);

            var fakeRunner = new FakeProcessRunner();
            var fakeHandle = new FakeProcessHandle(pid: int.MaxValue);
            fakeRunner.OnStart(_ => true, _ => fakeHandle);

            using (SingBoxRuntimePolicy.EnterScope(policy))
            {
                using var manager = new SingBoxManager(new SingBoxSettings(), Log.Logger, runner: fakeRunner);

                // Initial start succeeds
                manager.StartWithJson("{}");
                Assert.Equal(SingBoxState.Running, manager.State);
                Assert.Single(fakeRunner.StartCalls);

                // Tamper with binary before restart (different content)
                var tamperedBytes = new byte[] { 0x99, 0x88, 0x77, 0x66 };
                File.WriteAllBytes(tempFile, tamperedBytes);

                // Restart must detect tamper, throw SingBoxRuntimePolicyException with Changed failure,
                // and abort without issuing a second Start call to runner
                var ex = Assert.Throws<SingBoxRuntimePolicyException>(() => manager.Restart());
                Assert.Equal(SingBoxRuntimeFailure.Changed, ex.Failure);
                Assert.Equal(SingBoxRuntimeOperation.Restart, ex.Operation);

                // Only 1 start call was ever issued (initial start); restart was refused before spawn
                Assert.Single(fakeRunner.StartCalls);
            }
        }
        finally
        {
            ProcessOwnership.ConfiguredExePath = null;
            try { File.Delete(tempFile); } catch { }
        }
    }
}
