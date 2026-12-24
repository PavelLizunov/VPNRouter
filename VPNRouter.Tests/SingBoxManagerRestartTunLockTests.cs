#nullable enable

using System;
using System.IO;
using System.Net.Http;
using System.Reflection;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class SingBoxManagerRestartTunLockTests : IDisposable
{
    private readonly IProcessRunner? _savedTunDiagRunner;
    private readonly string _savedDataDir;
    private readonly string _testDataDir;

    public SingBoxManagerRestartTunLockTests()
    {
        _savedDataDir = VPNRouter.Core.AppPaths.DataDir;
        _testDataDir = Path.Combine(
            Path.GetTempPath(),
            $"vpnrouter-restart-lock-{Guid.NewGuid():N}");
        VPNRouter.Core.AppPaths.OverrideDataDir(_testDataDir);
        VPNRouter.Core.AppPaths.EnsureDirectories();

        var runnerProp = typeof(TunAdapterDiagnostics).GetProperty(
            "Runner",
            BindingFlags.NonPublic | BindingFlags.Static);
        _savedTunDiagRunner = runnerProp?.GetValue(null) as IProcessRunner;

        var fakeDiagRunner = new FakeProcessRunner()
            .OnRun(_ => true, new ProcessResult(
                ExitCode: 0,
                Stdout: string.Empty,
                Stderr: string.Empty,
                Duration: TimeSpan.Zero,
                TimedOut: false));
        runnerProp?.SetValue(null, fakeDiagRunner);
    }

    public void Dispose()
    {
        var runnerProp = typeof(TunAdapterDiagnostics).GetProperty(
            "Runner",
            BindingFlags.NonPublic | BindingFlags.Static);
        if (_savedTunDiagRunner != null)
            runnerProp?.SetValue(null, _savedTunDiagRunner);

        ReleaseSingletonTunLockBestEffort();
        VPNRouter.Core.AppPaths.OverrideDataDir(_savedDataDir);
        try { Directory.Delete(_testDataDir, recursive: true); } catch { }
    }

    [Fact]
    public void Restart_PreservesTunLock_BehaviourTest()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "Windows-only — Linux/macOS paths go through pkexec / sudo " +
            "escalation chains not routed through IProcessRunner.");

        EnsureConfigDir();

        var runner = new FakeProcessRunner()
            .OnStart(_ => true, _ => new FakeProcessHandle(pid: NewFakePid()));

        var settings = DefaultSettings();
        using var manager = new SingBoxManager(
            settings, logger: null, http: new FakeHttpClient(), runner: runner);

        var initialHandle = new FakeProcessHandle(pid: NewFakePid());
        SetField(manager, "_handle", initialHandle);
        SetField(manager, "_currentConfigPath",
            Path.Combine(VPNRouter.Core.AppPaths.ConfigDir, "current.json"));

        var lockInstance = TunOwnershipLock.Instance(null);
        SetLockOwnedForTest(lockInstance, manager);
        Assert.True(IsLockOwned(lockInstance),
            "Test setup could not seed the isolated lock as owned.");

        manager.Restart();

        Assert.True(IsLockOwned(lockInstance),
            "BUG: Restart() released the TUN ownership lock during the " +
            "Stop→LaunchProcess window. Path 4 (Windows graceful Kill) " +
            "in SingBoxManager.StopInternal's finally block must honour " +
            "the `releaseLock` parameter — Restart passes false to " +
            "preserve the lock for the new process. See Task #53 brief " +
            "plans/task53-singboxmanager-restart-tunlock-2026-05-21.md.");

        var newHandle = GetField(manager, "_handle") as IProcessHandle;
        Assert.NotNull(newHandle);
        Assert.False(newHandle.HasExited,
            "Restart didn't actually spawn a new process — pin Restart " +
            "ran end-to-end before checking lock state.");
        Assert.NotEqual(initialHandle.Pid, newHandle.Pid);

        SetField(manager, "_handle", null);
        initialHandle.Dispose();
        newHandle.Dispose();
    }

    [Fact]
    public void StartWithJson_ThrowingStartedSubscriber_KillsProcessAndReleasesLease()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "Windows-only - other platforms launch through pkexec or sudo.");

        EnsureConfigDir();
        var exe = Path.Combine(_testDataDir, "sing-box-stub.exe");
        File.WriteAllText(exe, "stub");

        var handle = new FakeProcessHandle(pid: NewFakePid());
        var runner = new FakeProcessRunner().OnStart(_ => true, _ => handle);
        var settings = new SingBoxSettings { ExecutablePath = exe, ClashApi = "127.0.0.1:9090" };
        using var manager = new SingBoxManager(
            settings, logger: null, http: new FakeHttpClient(), runner: runner);
        manager.Started += _ => throw new InvalidOperationException("subscriber failed");

        Assert.Throws<InvalidOperationException>(() => manager.StartWithJson("{}"));

        Assert.Equal(1, handle.KillCallCount);
        Assert.True(handle.HasExited);
        Assert.False(IsLockOwned(TunOwnershipLock.Instance(null)),
            "The TUN lease must be released after the failed start.");

        SetField(manager, "_handle", null);
        handle.Dispose();
    }

    [Fact]
    public void Stop_LinuxCapabilityMode_FailedExactStop_PreservesLockAndReportsFailed()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(),
            "Linux-only — exercises the capability-mode Stop branch.");

        using var manager = new SingBoxManager(
            DefaultSettings(), null, new FakeHttpClient(), new FakeProcessRunner());
        var lockInstance = TunOwnershipLock.Instance(null);
        SetLockOwnedForTest(lockInstance, manager);
        var handle = new StubbornProcessHandle(NewFakePid());
        SetField(manager, "_handle", handle);

        try
        {
            manager.Stop();

            Assert.Equal(SingBoxState.Failed, manager.State);
            Assert.True(IsLockOwned(lockInstance),
                "A failed exact stop must preserve TUN ownership.");
            Assert.Same(handle, GetField(manager, "_handle"));
            Assert.True((bool)GetField(manager, "_exactStopUnconfirmed")!);
            Assert.Equal(1, handle.KillCallCount);
        }
        finally
        {
            SetField(manager, "_handle", null);
            SetField(manager, "_ownsTunLock", false);
            SetField(manager, "_exactStopUnconfirmed", false);
            if (IsLockOwned(lockInstance)) lockInstance.Release();
        }
    }

    [Fact]
    public void Start_UnconfirmedExistingLease_IsRejectedBeforeReplacementLaunch()
    {
        var manager = new SingBoxManager(
            DefaultSettings(), null, new FakeHttpClient(), new FakeProcessRunner());
        var lockInstance = TunOwnershipLock.Instance(null);
        SetLockOwnedForTest(lockInstance, manager);
        SetField(manager, "_exactStopUnconfirmed", true);

        try
        {
            Assert.Throws<TunOwnershipException>(() => manager.StartWithJson("{}"));
            Assert.True(IsLockOwned(lockInstance));
        }
        finally
        {
            SetField(manager, "_ownsTunLock", false);
            SetField(manager, "_exactStopUnconfirmed", false);
            manager.Dispose();
            lockInstance.Release();
        }
    }

    [Fact]
    public void Restart_LinuxCapabilityMode_FailedExactStop_DoesNotLaunchReplacement()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(),
            "Linux-only — exercises the capability-mode Stop branch.");

        var runner = new FakeProcessRunner();
        var manager = new SingBoxManager(DefaultSettings(), null, new FakeHttpClient(), runner);
        var lockInstance = TunOwnershipLock.Instance(null);
        SetLockOwnedForTest(lockInstance, manager);
        var handle = new StubbornProcessHandle(NewFakePid());
        SetField(manager, "_handle", handle);

        try
        {
            manager.Restart();

            Assert.Equal(SingBoxState.Failed, manager.State);
            Assert.Empty(runner.StartCalls);
            Assert.Same(handle, GetField(manager, "_handle"));
            Assert.True(IsLockOwned(lockInstance));
        }
        finally
        {
            manager.Dispose();
            if (IsLockOwned(lockInstance)) lockInstance.Release();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReloadConfigJsonWithResult_UnixFailedExactStop_PreservesActiveFileHandleAndLock(bool escalated)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || (OperatingSystem.IsMacOS() && escalated),
            "Requires the Linux capability or Unix escalated stop path.");

        var priorDataDir = GetAppPathsDataDir();
        var tempDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-failed-stop-{Guid.NewGuid():N}");
        VPNRouter.Core.AppPaths.OverrideDataDir(tempDir);
        EnsureConfigDir();

        var runner = new FakeProcessRunner();
        var manager = new SingBoxManager(DefaultSettings(), null, new FakeHttpClient(), runner);
        var lockInstance = TunOwnershipLock.Instance(null);
        SetLockOwnedForTest(lockInstance, manager);
        var handle = new StubbornProcessHandle(NewFakePid());
        SetField(manager, "_handle", handle);

        try
        {
            if (OperatingSystem.IsMacOS())
            {
                SetField(manager, "_macLaunchPending", true);
                SetField(manager, "_macPrivilegeLaunchId", Guid.NewGuid().ToString("N"));
                runner.OnRun(_ => true, new ProcessResult(66, "", "", TimeSpan.Zero, false));
            }
            else if (escalated)
            {
                SetField(manager, "_linuxUsedPkexec", true);
                // The isolated record points at an absent child. Exact stop refuses before sending a signal.
                ProcessOwnership.WriteRuntimeOwnerRecord(Path.Combine(tempDir, "runtime-owner.json"),
                    new OwnedProcessIdentity(int.MaxValue, 1, Path.Combine(tempDir, "fixture-sing-box")));
            }
            const string previous = """{"route":{"final":"proxy"}}""";
            const string replacement = """
                {
                    "inbounds": [{"type": "tun", "tag": "tun-in"}],
                    "outbounds": [{"type": "direct", "tag": "direct"}],
                    "route": {"final": "direct"}
                }
                """;
            var configPath = manager.WriteConfigToDisk(previous);
            var result = manager.ReloadConfigJsonWithResult(replacement, forceRestart: true);

            Assert.Equal(previous, File.ReadAllText(configPath));
            Assert.Empty(Directory.EnumerateFiles(VPNRouter.Core.AppPaths.ConfigDir, "current-*.tmp"));

            Assert.False(result, "ReloadConfigJsonWithResult must return false when exact stop is unconfirmed.");
            Assert.Equal(SingBoxState.Failed, manager.State);
            Assert.Empty(runner.StartCalls);
            Assert.Same(handle, GetField(manager, "_handle"));
            Assert.False(handle.DisposeCalled);
            Assert.True((bool)GetField(manager, "_exactStopUnconfirmed")!);
            Assert.True(IsLockOwned(lockInstance));
            if (OperatingSystem.IsMacOS())
                Assert.Single(runner.RunCalls);
        }
        finally
        {
            SetField(manager, "_handle", null);
            SetField(manager, "_ownsTunLock", false);
            SetField(manager, "_exactStopUnconfirmed", false);
            manager.Dispose();
            if (IsLockOwned(lockInstance)) lockInstance.Release();
            RestoreAppPathsDataDir(priorDataDir);
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void MacStop_NeverSpawnedLauncher_ReleasesLockWithoutCallingHelper()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Exercises the managed macOS stop path.");

        var runner = new FakeProcessRunner();
        using var manager = new SingBoxManager(DefaultSettings(), null, new FakeHttpClient(), runner);
        var lockInstance = TunOwnershipLock.Instance(null);
        SetLockOwnedForTest(lockInstance, manager);
        var launcher = new FakeProcessHandle(pid: 0);
        SetField(manager, "_handle", launcher);
        SetField(manager, "_macLaunchPending", true);
        SetField(manager, "_macPrivilegeLaunchId", Guid.NewGuid().ToString("N"));

        manager.Stop();

        Assert.Equal(SingBoxState.Stopped, manager.State);
        Assert.False(IsLockOwned(lockInstance));
        Assert.Empty(runner.RunCalls);
        Assert.Equal(0, launcher.KillCallCount);
        Assert.Equal(1, launcher.DisposeCallCount);
    }

    private static SingBoxSettings DefaultSettings() => new()
    {
        ExecutablePath = @"C:\nonexistent\sing-box.exe",
        ClashApi = "127.0.0.1:9090"
    };

    private static bool IsLockOwned(TunOwnershipLock lockInstance)
    {
        var f = typeof(TunOwnershipLock).GetField("_owned",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(f);
        return (bool)f!.GetValue(lockInstance)!;
    }

    private static void SetLockOwnedForTest(
        TunOwnershipLock lockInstance,
        SingBoxManager manager)
    {
        SetField(manager, "_ownsTunLock", true);
        SetField(manager, "_exactStopUnconfirmed", false);
        lockInstance.Release();

        var semaphoreField = typeof(TunOwnershipLock).GetField(
            "_semaphore", BindingFlags.Instance | BindingFlags.NonPublic);
        var ownedField = typeof(TunOwnershipLock).GetField(
            "_owned", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(semaphoreField);
        Assert.NotNull(ownedField);

        (semaphoreField!.GetValue(lockInstance) as IDisposable)?.Dispose();
        semaphoreField.SetValue(lockInstance, new Semaphore(0, 1));
        ownedField!.SetValue(lockInstance, true);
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

    private static int _fakePidCounter = 10000;

    private static int NewFakePid() => System.Threading.Interlocked.Increment(ref _fakePidCounter);

    private static void EnsureConfigDir()
    {
        try
        {
            Directory.CreateDirectory(VPNRouter.Core.AppPaths.ConfigDir);
        }
        catch { }
    }

    private static string? GetAppPathsDataDir()
    {
        var f = typeof(VPNRouter.Core.AppPaths).GetField("_dataDir", BindingFlags.Static | BindingFlags.NonPublic)
             ?? typeof(VPNRouter.Core.AppPaths).GetField("_dataDirOverride", BindingFlags.Static | BindingFlags.NonPublic);
        return (string?)f?.GetValue(null);
    }

    private static void RestoreAppPathsDataDir(string? priorDataDir)
    {
        var f = typeof(VPNRouter.Core.AppPaths).GetField("_dataDir", BindingFlags.Static | BindingFlags.NonPublic)
             ?? typeof(VPNRouter.Core.AppPaths).GetField("_dataDirOverride", BindingFlags.Static | BindingFlags.NonPublic);
        f?.SetValue(null, priorDataDir);
    }

    private static object? GetField(SingBoxManager m, string fieldName)
    {
        var f = typeof(SingBoxManager).GetField(fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException(
                $"SingBoxManager has no field '{fieldName}'");
        return f.GetValue(m);
    }

    private static void SetField(SingBoxManager m, string fieldName, object? value)
    {
        var f = typeof(SingBoxManager).GetField(fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException(
                $"SingBoxManager has no field '{fieldName}'");
        f.SetValue(m, value);
    }

    private sealed class StubbornProcessHandle(int pid) : IProcessHandle
    {
        private volatile bool _hasExited;
        public int Pid { get; } = pid;
        public bool HasExited => _hasExited;
        public int KillCallCount { get; private set; }
        public bool DisposeCalled { get; private set; }
        public event EventHandler<string>? OutputLine { add { } remove { } }
        public event EventHandler<string>? ErrorLine { add { } remove { } }
        public event EventHandler<int>? Exited { add { } remove { } }

        public Task<int> WaitForExitAsync(CancellationToken ct)
            => _hasExited
                ? Task.FromResult(0)
                : Task.FromException<int>(new OperationCanceledException(ct));

        public void Kill(bool entireProcessTree = true) => KillCallCount++;
        public void Terminate() { } // ignores SIGTERM, like a wedged sing-box
        public void SuppressExitedEvent() { }
        public ProcessSnapshot? TryGetSnapshot() => null;
        public void Dispose() => DisposeCalled = true;
        public void SignalExit() => _hasExited = true;
    }
}
