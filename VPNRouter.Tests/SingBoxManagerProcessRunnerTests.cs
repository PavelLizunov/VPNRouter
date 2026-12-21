#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class SingBoxManagerProcessRunnerTests : IDisposable
{
    private readonly string _previousDataDir;
    private readonly string _tempDataDir;

    public SingBoxManagerProcessRunnerTests()
    {
        _previousDataDir = AppPaths.DataDir;
        _tempDataDir = Path.Combine(
            Path.GetTempPath(),
            $"vpnrouter-sbm-runner-{Guid.NewGuid():N}");
        AppPaths.OverrideDataDir(_tempDataDir);
        AppPaths.EnsureDirectories();
    }

    public void Dispose()
    {
        AppPaths.OverrideDataDir(_previousDataDir);
        try { Directory.Delete(_tempDataDir, recursive: true); } catch { }
    }

    private static SingBoxSettings DefaultSettings(string exePath) => new()
    {
        ExecutablePath = exePath,
        ClashApi = "127.0.0.1:9090"
    };

    private static SingBoxManager BuildManager(IProcessRunner runner, string exePath)
    {
        return new SingBoxManager(
            DefaultSettings(exePath),
            logger: null,
            http: new FakeHttpClient(),
            runner: runner);
    }

    private static string CreateStubExe()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"sbm-stub-{Guid.NewGuid():N}.exe");
        File.WriteAllText(tmp, "stub");
        return tmp;
    }

    [Fact]
    public void ManagerWithoutPathMonitorHasNoVerifiedPath()
    {
        using var manager = BuildManager(new FakeProcessRunner(), "unused");
        Assert.Null(manager.VerifiedPrimaryIpv6);
    }

    [Fact]
    public void LaunchProcess_ArgvShapePin_Windows()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fake = new FakeProcessRunner();
        var spawnedRequest = (ProcessRequest?)null;
        var fakeHandle = new FakeProcessHandle(pid: 9999);
        fake.OnStart(_ => true, req =>
        {
            spawnedRequest = req;
            return fakeHandle;
        });

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(fake, exe);

            manager.StartWithJson("{\"log\":{\"level\":\"info\"}}");

            Assert.NotNull(spawnedRequest);
            Assert.Equal(exe, spawnedRequest!.ExecutablePath);
            Assert.True(spawnedRequest.CaptureStdout);
            Assert.True(spawnedRequest.CaptureStderr);

            Assert.Equal(3, spawnedRequest.Arguments.Count);
            Assert.Equal("run", spawnedRequest.Arguments[0]);
            Assert.Equal("-c", spawnedRequest.Arguments[1]);
            Assert.EndsWith("current.json", spawnedRequest.Arguments[2]);
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GOMEMLIMIT")))
            {
                Assert.NotNull(spawnedRequest.EnvironmentOverrides);
                Assert.Equal(SingBoxManager.DefaultGoMemLimit, spawnedRequest.EnvironmentOverrides!["GOMEMLIMIT"]);
            }

            Assert.Single(fake.StartCalls);

            Assert.Equal(SingBoxState.Running, manager.State);
            Assert.Equal(9999, manager.Pid);
        }
        finally
        {
            try { File.Delete(exe); } catch { }
        }
    }

    [Fact]
    public void StartWithJson_WhenHandleAlive_IsNoOp_NotRestart()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fake = new FakeProcessRunner();
        var fakeHandle = new FakeProcessHandle(pid: 4242);
        fake.OnStart(_ => true, _ => fakeHandle);

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(fake, exe);

            manager.StartWithJson("{\"log\":{\"level\":\"info\"}}");
            manager.StartWithJson("{\"log\":{\"level\":\"debug\"}}");

            Assert.Single(fake.StartCalls);
            Assert.False(fakeHandle.HasExited);
            Assert.Equal(0, fakeHandle.KillCallCount);
            Assert.Equal(SingBoxState.Running, manager.State);
            Assert.Equal(4242, manager.Pid);
        }
        finally
        {
            try { File.Delete(exe); } catch { }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GuardedLaunch_RejectsAtSpawnWithoutStartingCandidate(bool restart, bool afterPublish)
    {
        if (!OperatingSystem.IsWindows()) return;

        const string acceptedJson = "{\"log\":{\"level\":\"info\"}}";
        const string candidateJson = "{\"log\":{\"level\":\"debug\"}}";
        var runner = new FakeProcessRunner();
        var accepted = new FakeProcessHandle(pid: 4242);
        runner.OnStart(_ => true, _ => accepted);
        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(runner, exe);
            if (restart) manager.StartWithJson(acceptedJson);
            else File.WriteAllText(AppPaths.CurrentConfigPath, acceptedJson);

            var feed = new SubscriptionEntry { Url = "https://revocation.invalid/fixture" };
            var journal = new SubscriptionRejectionJournal(Path.Combine(_tempDataDir, "settings.yaml"));
            var checks = 0;
            var finalCheck = 2 + (restart ? 1 : 0) - (afterPublish ? 0 : 1);
            bool MayLaunch()
            {
                if (++checks == finalCheck)
                {
                    if (restart) Assert.True(accepted.HasExited);
                    Assert.Equal(afterPublish ? candidateJson : acceptedJson, File.ReadAllText(AppPaths.CurrentConfigPath));
                    journal.Record(new(feed, [], feed, true, "Hysteria2 pinSHA256"));
                }
                return !journal.IsCacheRevoked(feed.Url, feed.LastRefreshedAt);
            }

            if (restart)
                Assert.Equal(ConfigApplyState.LaunchRejectedAfterStop,
                    manager.ReloadConfigJsonWithOutcome(candidateJson, forceRestart: true, mayReplaceTunnel: MayLaunch));
            else
                Assert.Throws<TunnelLaunchRejectedException>(() => manager.StartWithJson(candidateJson, MayLaunch));

            Assert.Equal(finalCheck, checks);
            Assert.Equal(restart ? 1 : 0, runner.StartCalls.Count);
            Assert.Equal(SingBoxState.Stopped, manager.State);
            Assert.Null(manager.OwnedProcessHandle);
            Assert.False(manager.HasActiveTunnel);
            Assert.Empty(Directory.GetFiles(AppPaths.ConfigDir, "current-*.tmp"));
            if (afterPublish) Assert.False(File.Exists(AppPaths.CurrentConfigPath));
            else Assert.Equal(acceptedJson, File.ReadAllText(AppPaths.CurrentConfigPath));
        }
        finally
        {
            File.Delete(exe);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void GuardedSpawnOrdersHotAndColdLaunchAgainstRevocation(bool restart, bool writerFirst)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture uses the direct Windows launch path.");
        const string candidate = "{\"log\":{\"level\":\"debug\"}}";
        var settingsPath = Path.Combine(_tempDataDir, $"settings-{restart}-{writerFirst}.yaml");
        var writer = new SubscriptionRejectionJournal(settingsPath);
        var launcher = new SubscriptionRejectionJournal(settingsPath);
        var feed = new SubscriptionEntry { Url = "https://revocation.invalid/fixture" };
        var writerReachedBoundary = false;
        var spawnReachedBoundary = false;
        var calls = 0;
        void Revoke() => writer.Record(new(feed, [], feed, true, "Hysteria2 pinSHA256"));
        var runner = new FakeProcessRunner().OnStart(_ => true, _ =>
        {
            if (++calls == (restart ? 2 : 1))
            {
                spawnReachedBoundary = true;
                Assert.False(writerFirst);
                Assert.Throws<IOException>(() => writer.EnterSpawnOrder(TimeSpan.Zero));
                Assert.False(writer.IsCacheRevoked(feed.Url, null));
            }
            return new FakeProcessHandle(pid: 48000 + calls);
        });

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(runner, exe);
            if (restart) manager.StartWithJson("{}");
            manager.LaunchJournal = launcher;
            var originalGeneration = manager.SpawnGeneration;
            var checks = 0;
            bool MayLaunch()
            {
                if (writerFirst && ++checks == (restart ? 2 : 1))
                {
                    Revoke();
                    writerReachedBoundary = true;
                    return true;
                }
                return !launcher.IsCacheRevoked(feed.Url, null);
            }

            if (restart)
                Assert.Equal(writerFirst ? ConfigApplyState.LaunchRejectedAfterStop : ConfigApplyState.Confirmed,
                    manager.ReloadConfigJsonWithOutcome(candidate, mayReplaceTunnel: MayLaunch));
            else if (writerFirst)
                Assert.Throws<TunnelLaunchRejectedException>(() => manager.StartWithJson(candidate, MayLaunch));
            else
                manager.StartWithJson(candidate, MayLaunch);

            Assert.Equal(writerFirst, writerReachedBoundary);
            Assert.Equal(!writerFirst, spawnReachedBoundary);
            Assert.Equal(originalGeneration + (writerFirst ? 0 : 1), manager.SpawnGeneration);
            if (!writerFirst) Revoke();
            Assert.True(launcher.IsCacheRevoked(feed.Url, null));
        }
        finally { File.Delete(exe); }
    }

    [Fact]
    public void VerifiedNetworkChangeAtFinalSpawnAdmission_PreventsColdLaunch()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The fixture uses the direct Windows launch path.");
        var runner = new FakeProcessRunner();
        var currentNetwork = 1;
        var checks = 0;
        var admission = new VerifiedLaunchAdmission(() => currentNetwork == 1);
        string exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(runner, exe);
            bool MayLaunch()
            {
                if (++checks == 2) currentNetwork++;
                return admission.IsCurrent();
            }

            Assert.Throws<TunnelLaunchRejectedException>(() => manager.StartWithJson("{}", MayLaunch));

            Assert.Equal(2, checks);
            Assert.True(admission.Rejected);
            Assert.Empty(runner.StartCalls);
            Assert.False(manager.HasActiveTunnel);
        }
        finally { File.Delete(exe); }
    }

    [Fact]
    public void Handle_Exited_FiresCrashed_EventBubblesToSubscriber()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fake = new FakeProcessRunner();
        var fakeHandle = new FakeProcessHandle(pid: 7777);
        fake.OnStart(_ => true, _ => fakeHandle);

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(fake, exe);
            var crashedFired = false;
            manager.Crashed += (_, _) => crashedFired = true;

            manager.StartWithJson("{}");

            fakeHandle.SignalExit(exitCode: 137);

            Assert.True(crashedFired,
                "OnProcessExited must invoke the Crashed event after IProcessHandle.Exited fires.");
            Assert.Equal(SingBoxState.Failed, manager.State);
        }
        finally
        {
            try { File.Delete(exe); } catch { }
        }
    }

    [Fact]
    public void Stop_Kills_And_WaitsForExit_OnRunningHandle()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fake = new FakeProcessRunner();
        var fakeHandle = new FakeProcessHandle(pid: 5555);
        fake.OnStart(_ => true, _ => fakeHandle);

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(fake, exe);
            manager.StartWithJson("{}");

            Assert.False(fakeHandle.HasExited);
            Assert.Equal(0, fakeHandle.KillCallCount);

            manager.Stop();

            Assert.True(fakeHandle.HasExited);
            Assert.True(fakeHandle.KillCallCount >= 1,
                "Stop must call Kill on the running handle.");
            Assert.Equal(SingBoxState.Stopped, manager.State);
        }
        finally
        {
            try { File.Delete(exe); } catch { }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WindowsStopRetainsTheExactHandleUntilExitIsObservable(bool unknownBeforeSignal)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Exercises the Windows stop path.");
        var runner = new FakeProcessRunner();
        var loseStatusAfterWait = !unknownBeforeSignal;
        FakeProcessHandle? handle = null;
        handle = new FakeProcessHandle(5555) { OnWaitForExit = () =>
        {
            if (loseStatusAfterWait) handle!.ExitQueryUnavailable = true;
        } };
        runner.OnStart(_ => true, _ => handle);
        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(runner, exe);
            manager.StartWithJson("{}");
            try
            {
                handle.ExitQueryUnavailable = unknownBeforeSignal;
                manager.Stop();
                Assert.True(manager.ExactStopUnconfirmed);
                Assert.Same(handle, manager.OwnedProcessHandle);
                Assert.Equal(unknownBeforeSignal ? 0 : 1, handle.KillCallCount);
                Assert.Equal(0, handle.DisposeCallCount);
            }
            finally
            {
                loseStatusAfterWait = false;
                handle.ExitQueryUnavailable = false;
                manager.Stop();
            }
            Assert.Null(manager.OwnedProcessHandle);
            Assert.False(manager.ExactStopUnconfirmed);
        }
        finally { File.Delete(exe); }
    }

    [Fact]
    public void Stop_IsIdempotent_AcrossLifecycle()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fake = new FakeProcessRunner();
        var fakeHandle = new FakeProcessHandle(pid: 6666);
        fake.OnStart(_ => true, _ => fakeHandle);

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(fake, exe);
            manager.StartWithJson("{}");

            manager.Stop();
            manager.Stop();

            Assert.Equal(SingBoxState.Stopped, manager.State);
        }
        finally
        {
            try { File.Delete(exe); } catch { }
        }
    }

    [Fact]
    public void Restart_PreservesTunLock_BehaviourPin()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fake = new FakeProcessRunner();
        var handles = new System.Collections.Generic.List<FakeProcessHandle>();
        fake.OnStart(_ => true, _ =>
        {
            var h = new FakeProcessHandle(pid: 10_000 + handles.Count);
            handles.Add(h);
            return h;
        });

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(fake, exe);
            manager.StartWithJson("{}");

            Assert.Single(handles);
            Assert.False(handles[0].HasExited);

            manager.Restart();

            Assert.Equal(2, handles.Count);
            Assert.True(handles[0].HasExited,
                "Restart must kill the prior handle during its intermediate Stop step.");
            Assert.False(handles[1].HasExited,
                "Restart must spawn a fresh handle for the relaunched sing-box.");
            Assert.Equal(SingBoxState.Running, manager.State);
        }
        finally
        {
            try { File.Delete(exe); } catch { }
        }
    }

    [Fact]
    public void Restart_WhenLaunchThrows_ReleasesTunLockAndSetsFailedState()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fake = new FakeProcessRunner();
        int startCount = 0;
        fake.OnStart(_ => true, _ =>
        {
            startCount++;
            if (startCount == 2)
                throw new InvalidOperationException("Simulated second launch failure inside Restart");
            return new FakeProcessHandle(pid: 7777);
        });

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(fake, exe);
            manager.StartWithJson("{}");

            var ex = Assert.Throws<InvalidOperationException>(() => manager.Restart());
            Assert.Equal("Simulated second launch failure inside Restart", ex.Message);
            Assert.Equal(SingBoxState.Failed, manager.State);

            using var secondManager = BuildManager(fake, exe);
            var started = Record.Exception(() => secondManager.StartWithJson("{}"));
            Assert.Null(started);
        }
        finally
        {
            try { File.Delete(exe); } catch { }
        }
    }

    [Fact]
    public void Stop_WhenHandleNulled_SuppressesExitEventUsingEventCode()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fake = new FakeProcessRunner();
        var fakeHandle = new FakeProcessHandle(pid: 8888) { SimulateExitedRaceLost = true };
        fake.OnStart(_ => true, _ => fakeHandle);

        var exe = CreateStubExe();
        try
        {
            using var manager = BuildManager(fake, exe);
            bool crashedFired = false;
            manager.Crashed += (_, _) => crashedFired = true;

            manager.StartWithJson("{}");
            manager.Stop();

            Assert.False(crashedFired, "Intentional stop must suppress Crashed even if Exited callback arrives late.");
            Assert.Equal(SingBoxState.Stopped, manager.State);
        }
        finally
        {
            try { File.Delete(exe); } catch { }
        }
    }

    [Fact]
    public void BuildGoMemLimitOverride_DefaultsTo256MiBAndRespectsExistingEnv()
    {
        var defaultEnv = SingBoxManager.BuildGoMemLimitOverride(existingEnvValue: null, useProcessEnv: false);
        Assert.NotNull(defaultEnv);
        Assert.Equal(SingBoxManager.DefaultGoMemLimit, defaultEnv!["GOMEMLIMIT"]);

        var deepVerifyEnv = SingBoxManager.BuildGoMemLimitOverride(
            SingBoxManager.DeepVerifyGoMemLimit, existingEnvValue: null, useProcessEnv: false);
        Assert.NotNull(deepVerifyEnv);
        Assert.Equal(SingBoxManager.DeepVerifyGoMemLimit, deepVerifyEnv!["GOMEMLIMIT"]);

        Assert.Null(SingBoxManager.BuildGoMemLimitOverride(existingEnvValue: "512MiB", useProcessEnv: false));
    }
}
