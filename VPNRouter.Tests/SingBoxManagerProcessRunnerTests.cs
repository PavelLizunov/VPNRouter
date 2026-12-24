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
}
