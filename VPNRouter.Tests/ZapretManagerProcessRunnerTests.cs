#nullable enable

using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class ZapretManagerProcessRunnerTests : IDisposable
{
    private readonly string _winwsPath = ZapretUpdater.WinwsExePath;
    private readonly bool _seededStub;

    public ZapretManagerProcessRunnerTests()
    {
        try
        {
            Directory.CreateDirectory(ZapretUpdater.BinDir);
            if (!File.Exists(_winwsPath))
            {
                File.WriteAllText(_winwsPath, "fake winws stub for tests");
                _seededStub = true;
            }
            else
            {
                _seededStub = false;
            }
        }
        catch (UnauthorizedAccessException)
        {
            _seededStub = false;
        }
        catch (IOException)
        {
            _seededStub = false;
        }
    }

    public void Dispose()
    {
        try
        {
            if (_seededStub && File.Exists(_winwsPath))
            {
                var content = File.ReadAllText(_winwsPath);
                if (content == "fake winws stub for tests")
                {
                    File.Delete(_winwsPath);
                }
            }
        }
        catch { }
    }

    private bool SeededOrRealExe() =>
        _seededStub || File.Exists(_winwsPath);

    [Fact]
    public void Start_LaunchesWinwsWithSeparateArgumentsAndInheritsConsoleStreams()
    {
        if (!SeededOrRealExe()) return;

        var fake = new FakeProcessRunner();
        var handle = new FakeProcessHandle(pid: 88001);
        fake.OnStart(_ => true, _ => handle);

        var sut = new ZapretManager(logger: null, runner: fake);
        try
        {
            sut.Start("--wf-tcp=443 --dpi-desync=fake,multisplit");

            Assert.Single(fake.StartCalls);
            var call = fake.StartCalls[0];

            Assert.Equal(ZapretUpdater.WinwsExePath, call.ExecutablePath);
            Assert.Equal(new[] { "--wf-tcp=443", "--dpi-desync=fake,multisplit" }, call.Arguments);
            Assert.Equal(ZapretUpdater.BinDir, call.WorkingDirectory);
            Assert.Equal(OperatingSystem.IsWindows(), call.ClearInheritedEnvironment);

            Assert.False(call.CaptureStdout,
                "Cygwin winws.exe needs a real console; pipe-redirected stdout breaks it.");
            Assert.False(call.CaptureStderr,
                "Cygwin winws.exe needs a real console; pipe-redirected stderr breaks it.");
        }
        finally
        {
            sut.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DriverConflictPreservesRunningHandleOnManualOrInstalledStrategyRestart(bool installed)
    {
        var runner = new FakeProcessRunner();
        var handle = new FakeProcessHandle(pid: 88006);
        runner.OnStart(_ => true, _ => handle);
        bool conflict = false;
        using var manager = new ZapretManager(runner: runner) { HasDriverConflict = () => conflict };
        manager.Start("--wf-tcp=443");
        conflict = true;

        string bat = Path.Combine(ZapretUpdater.ZapretDir, $"general (test-{Guid.NewGuid():N}).bat");
        try
        {
            if (installed)
            {
                File.WriteAllText(bat, "start \"\" \"%BIN%winws.exe\" --wf-tcp=443");
                Assert.Throws<InvalidOperationException>(() => manager.StartFromBat(bat, "ignored"));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => manager.Start("--wf-tcp=80"));
            }
            Assert.Single(runner.StartCalls);
            Assert.Equal(0, handle.KillCallCount);
            Assert.Equal(handle.Pid, manager.Pid);
        }
        finally { if (installed) File.Delete(bat); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompetingHelperPreservesOwnedHandleOnManualOrInstalledStrategyRestart(bool installed)
    {
        var runner = new FakeProcessRunner();
        var handle = new FakeProcessHandle(pid: 88008);
        runner.OnStart(_ => true, _ => handle);
        bool otherRunning = false;
        var excludedPids = new List<int?>();
        using var manager = new ZapretManager(runner: runner)
        {
            HasCompetingHelper = pid =>
            {
                excludedPids.Add(pid);
                return otherRunning;
            }
        };
        manager.Start("--wf-tcp=443");
        otherRunning = true;

        string bat = Path.Combine(ZapretUpdater.ZapretDir, $"general (test-{Guid.NewGuid():N}).bat");
        try
        {
            if (installed) File.WriteAllText(bat, "start \"\" \"%BIN%winws.exe\" --wf-tcp=443");
            var error = Assert.Throws<InvalidOperationException>(() =>
            {
                if (installed) manager.StartFromBat(bat, "ignored");
                else manager.Start("--wf-tcp=80");
            });
            Assert.Equal(VPNRouter.Core.Localization.Strings.ZapretOtherHelper, error.Message);
            Assert.Equal(new int?[] { null, handle.Pid }, excludedPids);
            Assert.Single(runner.StartCalls);
            Assert.Equal(0, handle.KillCallCount);
            Assert.Equal(handle.Pid, manager.Pid);
        }
        finally { if (installed) File.Delete(bat); }
    }

    [Fact]
    public async Task ConcurrentManagersCheckOwnershipBeforeLaunchingAnotherHelper()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = TimeSpan.FromSeconds(5);
        var spawning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var contended = new ManualResetEventSlim();
        var owner = new FakeProcessHandle(pid: 88009);
        var ownerStarted = 0;
        var ownerRunner = new FakeProcessRunner().OnStart(_ => true, _ =>
        {
            spawning.SetResult();
            Assert.True(contended.Wait(timeout, ct));
            Volatile.Write(ref ownerStarted, 1);
            return owner;
        });
        var otherRunner = new FakeProcessRunner();
        using var first = new ZapretManager(runner: ownerRunner);
        using var second = new ZapretManager(runner: otherRunner)
        {
            HasCompetingHelper = _ => Volatile.Read(ref ownerStarted) != 0 && !owner.HasExited
        };
        var previousObserver = ZapretRuntimeDirectory.TestLockContended;
        ZapretRuntimeDirectory.TestLockContended = contended.Set;
        try
        {
            var initialStart = Task.Run(() => first.Start("--wf-tcp=443"), ct);
            await spawning.Task.WaitAsync(timeout, ct);
            var concurrentStart = Task.Run(() => Record.Exception(() => second.Start("--wf-tcp=80")), ct);
            await Task.WhenAll(initialStart, concurrentStart).WaitAsync(timeout, ct);

            var error = Assert.IsType<InvalidOperationException>(await concurrentStart);
            Assert.Equal(VPNRouter.Core.Localization.Strings.ZapretOtherHelper, error.Message);
            Assert.Empty(otherRunner.StartCalls);
            Assert.Equal(owner.Pid, first.Pid);
        }
        finally { ZapretRuntimeDirectory.TestLockContended = previousObserver; }
    }

    [Fact]
    public void Start_HandleExitsBeforeRunnerReturns_FiresImmediateExitEvent()
    {
        if (!SeededOrRealExe()) return;

        var fake = new FakeProcessRunner();
        var handle = new FakeProcessHandle(pid: 88002);
        fake.OnStart(_ => true, _ => handle);
        fake.AfterObserversAttached = (_, started) => started.SignalExit(-1);

        var sut = new ZapretManager(logger: null, runner: fake);
        var immediateExitFired = 0;
        sut.ImmediateExitDetected += () => Interlocked.Increment(ref immediateExitFired);

        try
        {
            sut.Start("--wf-tcp=443");
            Assert.Equal(1, immediateExitFired);
            Assert.False(sut.IsRunning);
        }
        finally
        {
            sut.Dispose();
        }
    }

    [Fact]
    public void UnknownNativeProcessStateIsDistinctFromTheLegacyHasExitedFallback()
    {
        using var process = new System.Diagnostics.Process();
        using var handle = new ProcessHandle(process, new ProcessRequest("unused", []));
        Assert.True(handle.HasExited);
        Assert.Null(handle.QueryHasExited());
    }

    [Fact]
    public void FailedStopKeepsOwnershipAndBlocksReplacementUntilRetrySucceeds()
    {
        var runner = new FakeProcessRunner();
        var handle = new FakeProcessHandle { RefuseKill = true };
        runner.OnStart(_ => true, _ => handle);
        using var manager = new ZapretManager(runner: runner) { HasDriverConflict = () => false };
        manager.Start("--wf-tcp=443");

        manager.Stop();
        Assert.Equal(handle.Pid, manager.Pid);
        Assert.Throws<InvalidOperationException>(() => manager.Start("--wf-tcp=80"));
        Assert.Single(runner.StartCalls);
        Assert.Equal(0, handle.DisposeCallCount);

        handle.RefuseKill = false;
        manager.Stop();
        Assert.False(manager.IsRunning);
        Assert.Equal(1, handle.DisposeCallCount);
    }

    [Fact]
    public void Stop_OnRunningManager_KillsHandleAndDisposes()
    {
        if (!SeededOrRealExe()) return;

        var fake = new FakeProcessRunner();
        var handle = new FakeProcessHandle(pid: 88004);
        fake.OnStart(_ => true, _ => handle);

        var sut = new ZapretManager(logger: null, runner: fake);
        try
        {
            sut.Start("--wf-tcp=443");

            Assert.True(sut.IsRunning);
            Assert.Equal(88004, sut.Pid);

            sut.Stop();

            Assert.False(sut.IsRunning);
            Assert.Null(sut.Pid);
            Assert.True(handle.HasExited);
            Assert.Equal(1, handle.KillCallCount);
            Assert.False(handle.LastKillIncludedChildren);
        }
        finally
        {
            sut.Dispose();
        }
    }
}
