using System;
using System.Diagnostics;
using System.Text.Json;
using VPNRouter.Core;
using VPNRouter.Core.Platform.Linux;
using VPNRouter.Core.Platform.macOS;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class UnixOwnedProcessSignalTests
{
    [Fact]
    public void LinuxProcessClock_UsesKernelStartAndParentWithAnUnusualCommandName()
    {
        const string stat = "77 (user ) task) S 32 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21 345 23";
        Assert.Equal((34_500_001L, 32), LinuxProcessClock.Parse(stat, 1, 100));
        Assert.Throws<IOException>(() => LinuxProcessClock.Parse("77 (user) S", 1, 100));
        Assert.Throws<IOException>(() => LinuxProcessClock.Parse(stat, 1, 0));
    }

    [Fact]
    public void LinuxProcessClock_UsesSameTimeBaseForRegistrationAndChild()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux process clock only");
        var cutoff = LinuxProcessClock.LaunchCutoff();
        var (child, path) = StartControlledChild();
        try
        {
            var start = ProcessOwnership.StartTicks(child);
            Assert.InRange(start, cutoff, DateTime.UtcNow.Ticks);
            Assert.Equal(start, ProcessOwnership.TryReadIdentityByPid(child.Id)?.StartedAtUtcTicks);
        }
        finally { StopControlledChild(child, path); }
    }

    [Theory]
    [InlineData("/opt/vpnrouter/VPNRouter.App", true)]
    [InlineData("/opt/vpnrouter/VPNRouter.CLI", true)]
    [InlineData("/opt/vpnrouter/VPNRouter.App.dll", false)]
    [InlineData("/tmp/VPNRouter.App.bak", false)]
    [InlineData("VPNRouter.App", false)]
    public void LinuxSignalHost_RequiresTheExactUnixApphost(string path, bool supported)
    {
        if (!OperatingSystem.IsLinux()) return;
        Assert.Equal(supported ? path : null, SingBoxManager.ResolveSignalHelperHost(path));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void PackagedChildRetainsOwnershipAndOnlyAcceptsAnExactStop(bool portable, bool delegated)
    {
        var host = Environment.GetEnvironmentVariable("VPNROUTER_TEST_PACKAGED_HOST");
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(host))
            Assert.Skip("Requires the isolated hosted Linux package fixture.");
        Assert.Equal(host, SingBoxManager.ResolveSignalHelperHost(host));
        Assert.True(LinuxDesktopPackage.IsRuntimeTrusted(LinuxDesktopPackage.Runtime));
        var oldDir = AppPaths.DataDir;
        var oldRuntime = LinuxTunOwnership.OverrideRuntimeDirectory;
        var root = Directory.CreateTempSubdirectory("vpnrouter-package-");
        try
        {
            AppPaths.OverrideDataDir(Path.Combine(root.FullName, "vpnrouter"));
            AppPaths.EnsureDirectories();
            LinuxTunOwnership.OverrideRuntimeDirectory = root.FullName;
            using var ownership = TunOwnershipLock.Instance();
            Assert.True(ownership.TryAcquire());
            var executable = LinuxDesktopPackage.Runtime;
            if (portable)
            {
                executable = Path.Combine(AppPaths.BinDir, "sing-box");
                File.Copy(LinuxDesktopPackage.Runtime, executable);
                File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }
            TunOwnershipLock.RegisterExecutablePath(executable);
            // No inbounds, TUN device, user credentials or outbound traffic.
            AppPaths.WritePrivateText(AppPaths.CurrentConfigPath, """{"log":{"disabled":true}}""");
            using var child = Process.Start(new ProcessStartInfo(executable)
            {
                UseShellExecute = false, WorkingDirectory = root.FullName,
                ArgumentList = { "run", "-c", AppPaths.CurrentConfigPath }
            })!;
            try
            {
                Assert.Null(ProcessOwnership.ReadLinuxChild(child.Id, Environment.ProcessId + 1, executable));
                Assert.Null(ProcessOwnership.ReadLinuxChild(child.Id, Environment.ProcessId, executable + ".backup"));
                var owned = ProcessOwnership.ReadLinuxChild(child.Id, Environment.ProcessId, executable);
                Assert.NotNull(owned);
                TunOwnershipLock.RegisterExecutablePath(executable, child.Id);
                Assert.True(SpinWait.SpinUntil(() => ProcessOwnership.PersistedChildIsAlive(child.Id), 5000));
                Assert.Equal(owned, ProcessOwnership.FindOwnedSingBox(null));

                int Signal(OwnedProcessIdentity target)
                {
                    var start = new ProcessStartInfo(delegated ? "/usr/bin/sudo" : host!)
                    {
                        UseShellExecute = false
                    };
                    if (delegated)
                    {
                        start.ArgumentList.Add("-n");
                        start.ArgumentList.Add("--");
                        start.ArgumentList.Add("/usr/bin/env");
                        start.ArgumentList.Add("DOTNET_ROOT=" + Environment.GetEnvironmentVariable("DOTNET_ROOT"));
                    }
                    else start.Environment["XDG_CONFIG_HOME"] = root.FullName;
                    var args = SingBoxManager.BuildLinuxOwnedSignalHelperArguments(host!, target, 15);
                    foreach (var arg in args.Skip(delegated ? 0 : 1))
                        start.ArgumentList.Add(arg);
                    using var helper = Process.Start(start)!;
                    Assert.True(helper.WaitForExit(15000));
                    return helper.ExitCode;
                }

                // A stale request is a no-op, a non-private config is refused.
                Assert.Equal(0, Signal(owned.Value with { StartedAtUtcTicks = owned.Value.StartedAtUtcTicks + 1 }));
                Assert.False(child.HasExited);
                if (delegated)
                {
                    File.SetUnixFileMode(AppPaths.ConfigDir, AppPaths.PrivateUnixDirectoryMode | UnixFileMode.GroupRead);
                    Assert.Equal(74, Signal(owned.Value));
                    Assert.False(child.HasExited);
                    File.SetUnixFileMode(AppPaths.ConfigDir, AppPaths.PrivateUnixDirectoryMode);
                }
                Assert.Equal(0, Signal(owned.Value));
                Assert.True(child.WaitForExit(5000));
                Assert.Null(ProcessOwnership.FindOwnedSingBox(null));
            }
            finally
            {
                if (!child.HasExited) { child.Kill(); child.WaitForExit(5000); }
            }
        }
        finally
        {
            LinuxTunOwnership.OverrideRuntimeDirectory = oldRuntime;
            AppPaths.OverrideDataDir(oldDir);
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void LinuxHelperArguments_PreserveExactIdentityAsSeparateTokens()
    {
        var target = new OwnedProcessIdentity(4321, 638923456789012345, "/tmp/owned sing-box");

        var pkexec = SingBoxManager.BuildLinuxOwnedSignalHelperArguments(
            "/opt/vpnrouter/VPNRouter.App", target, signal: 9);
        var sudo = SingBoxManager.BuildLinuxOwnedSignalHelperArguments(
            "/opt/vpnrouter/VPNRouter.App", target, signal: 9, nonInteractiveSudo: true);

        Assert.Equal(new[]
        {
            "/opt/vpnrouter/VPNRouter.App",
            UnixOwnedProcessSignal.HelperFlag,
            "4321",
            "638923456789012345",
            "/tmp/owned sing-box",
            "9"
        }, pkexec);
        Assert.Equal("-n", sudo[0]);
        Assert.Equal(pkexec, sudo.Skip(1));
        Assert.DoesNotContain("-f", pkexec);
    }

    [Fact]
    public void MacStop_UsesManagedHelperTypedRequestWithoutSignalArguments()
    {
        var fake = new FakeProcessRunner();
        fake.OnRun(r => r.ExecutablePath == MacPrivilegePaths.SudoPath,
            new ProcessResult(0, "", "", TimeSpan.Zero, false));
        var client = new MacPrivilegedClient(fake);

        Assert.True(client.Stop(4321, 1234));

        var call = Assert.Single(fake.RunCalls);
        Assert.Equal(new[] { "-n", MacPrivilegePaths.HelperPath }, call.Arguments);
        Assert.DoesNotContain("/bin/kill", call.Arguments);
        using var document = JsonDocument.Parse(call.StdinInput!);
        Assert.Equal("stop", document.RootElement.GetProperty("op").GetString());
        Assert.Equal(4321, document.RootElement.GetProperty("pid").GetInt32());
        Assert.Equal(1234, document.RootElement.GetProperty("start_time").GetInt64());
    }

    [Fact]
    public void InternalHelper_RejectsMalformedIdentityWithoutSignaling()
    {
        var handled = UnixOwnedProcessSignal.TryHandleHelper(
            new[] { UnixOwnedProcessSignal.HelperFlag, "0", "bad", "", "99" },
            out var exitCode);

        Assert.True(handled);
        Assert.Equal(64, exitCode);
    }

    [Fact]
    public void InternalHelper_IgnoresOrdinaryApplicationArguments()
    {
        Assert.False(UnixOwnedProcessSignal.TryHandleHelper(Array.Empty<string>(), out var emptyExitCode));
        Assert.Equal(0, emptyExitCode);
        Assert.False(UnixOwnedProcessSignal.TryHandleHelper(new[] { "--minimized" }, out var exitCode));
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void LinuxUpdateHelperCapability_RejectsMissingAndLegacyHelpers()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vpnrouter-helper-{Guid.NewGuid():N}");
        try
        {
            Assert.False(UpdateChecker.HelperSupportsStagedUpdate(path));
            File.WriteAllText(path, "#!/bin/sh\n# legacy helper\n");
            Assert.False(UpdateChecker.HelperSupportsStagedUpdate(path));
            File.AppendAllText(path, "# --owned-signal-v1\n");
            Assert.False(UpdateChecker.HelperSupportsStagedUpdate(path));
            File.AppendAllText(path, "# vpnrouter-staged-update-v1\n");
            Assert.True(UpdateChecker.HelperSupportsStagedUpdate(path));
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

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
    public void LinuxPidFdSignal_MissingTargetIsNoOp()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux pidfd behavior only");

        var result = UnixOwnedProcessSignal.SignalLinux(
            new OwnedProcessIdentity(int.MaxValue, 1, "/nonexistent/sing-box"),
            signal: 15);

        Assert.Equal(UnixOwnedSignalResult.TargetGone, result);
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
