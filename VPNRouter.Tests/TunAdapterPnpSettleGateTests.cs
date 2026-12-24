#nullable enable
using System.Reflection;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class TunAdapterPnpSettleGateTests
{
    private const string InstanceId = @"ROOT\NET\VPNROUTER_R3";

    [Fact]
    public async Task Removal_DeviceNeverDisappears_FailsClosedAfterBoundedPolls()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows-only PnP behavior.");

        var queryCount = 0;
        var fake = NewTunRunner();

        await WithTunRunnerAsync(fake, async () =>
        {
            await Assert.ThrowsAsync<TunAdapterNotReadyException>(() =>
                TunAdapterDiagnostics.TryRemoveAdapterAsync(
                    logger: null, "VPNRouter-TUN", "test.timeout"));
        }, nativeQuery: _ =>
        {
            queryCount++;
            return new NativePnpPresenceResult(NativePnpPresence.Present, 0);
        });

        Assert.Equal(40, queryCount);
    }

    [Fact]
    public async Task Restart_DoesNotSpawnUntilQueuedRemovalCompletes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows-only PnP behavior.");

        var resolveCall = 0;
        var queuedRemovalEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseQueuedRemoval = new TaskCompletionSource<ProcessResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var tunRunner = new FakeProcessRunner()
            .OnRun(IsNetshShow, Ok(string.Empty))
            .OnRun(IsNetshDisable, Ok());

        var nextPid = 49040;
        var processRunner = new FakeProcessRunner()
            .OnStart(_ => true, _ => new FakeProcessHandle(pid: nextPid++));
        var manager = NewManager(processRunner);

        await WithTunRunnerAsync(tunRunner, async () =>
        {
            AcquireTunOwnership(manager);
            InvokeLaunch(manager);
            Assert.Single(processRunner.StartCalls);

            var restart = Task.Run(manager.Restart);
            await queuedRemovalEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(900);

            Assert.Single(processRunner.StartCalls);

            releaseQueuedRemoval.TrySetResult(Ok(string.Empty));
            await restart.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, processRunner.StartCalls.Count);
        }, cleanup: () =>
        {
            releaseQueuedRemoval.TrySetResult(Ok(string.Empty));
            DisposeAndDrain(manager);
        }, nativeLookup: _ =>
        {
            var call = Interlocked.Increment(ref resolveCall);
            if (call == 2)
            {
                queuedRemovalEntered.TrySetResult(true);
                releaseQueuedRemoval.Task.GetAwaiter().GetResult();
            }
            return new NativePnpLookupResult(true, Array.Empty<string>(), null);
        });
    }

    private static SingBoxManager NewManager(IProcessRunner processRunner)
    {
        var manager = new SingBoxManager(
            new SingBoxSettings { ExecutablePath = @"C:\nonexistent\sing-box.exe" },
            http: new FakeHttpClient(),
            runner: processRunner);
        typeof(SingBoxManager).GetField("_currentConfigPath",
                BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(manager, Path.Combine(Path.GetTempPath(), "vpnrouter-r3-current.json"));
        return manager;
    }

    private static void InvokeLaunch(SingBoxManager manager) =>
        typeof(SingBoxManager).GetMethod("LaunchProcess",
                BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(manager, new object?[] { @"C:\nonexistent\sing-box.exe", null, null, null });

    private static void AcquireTunOwnership(SingBoxManager manager) =>
        Assert.True((bool)typeof(SingBoxManager).GetMethod("TryAcquireTunOwnership",
                BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(manager, null)!);

    private static void DisposeAndDrain(SingBoxManager? manager)
    {
        if (manager == null) return;
        manager.Dispose();
        try
        {
            typeof(SingBoxManager).GetMethod("WaitForQueuedTunAdapterRemoval",
                    BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(manager, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is TunAdapterNotReadyException)
        {
        }
    }

    private static FakeProcessRunner NewTunRunner() =>
        new FakeProcessRunner()
            .OnRun(IsNetshShow, Ok("VPNRouter-TUN\r\n"))
            .OnRun(IsNetshDisable, Ok())
            .OnRun(IsResolve, Ok(InstanceId + "\r\n"));

    private static async Task WithTunRunnerAsync(
        FakeProcessRunner fake,
        Func<Task> body,
        Action? cleanup = null,
        Func<string, NativePnpRemovalResult>? nativeRemove = null,
        Func<string, NativePnpPresenceResult>? nativeQuery = null,
        Func<string, NativePnpLookupResult>? nativeLookup = null)
    {
        var previousRunner = TunAdapterDiagnostics.Runner;
        var previousDelay = TunAdapterDiagnostics.RemovalDelayAsync;
        var previousRequirement = TunAdapterDiagnostics.RequiresNativePnpApi;
        var previousRemove = TunAdapterDiagnostics.RemoveNativePnpDevice;
        var previousQuery = TunAdapterDiagnostics.QueryNativePnpPresence;
        var previousLookup = TunAdapterDiagnostics.ResolveNativePnpDeviceIds;
        SingBoxManager.ResetTunRemovalQueueForTests();
        TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        TunAdapterDiagnostics.SetNetAdapterModuleAvailableForTests(true);
        TunAdapterDiagnostics.Runner = fake;
        TunAdapterDiagnostics.RemovalDelayAsync = static (_, _) => Task.CompletedTask;
        TunAdapterDiagnostics.RequiresNativePnpApi = static () => true;
        TunAdapterDiagnostics.RemoveNativePnpDevice = nativeRemove ??
            (_ => new NativePnpRemovalResult(true, false, 0));
        TunAdapterDiagnostics.QueryNativePnpPresence = nativeQuery ??
            (_ => new NativePnpPresenceResult(NativePnpPresence.Absent, 0x0D));
        TunAdapterDiagnostics.ResolveNativePnpDeviceIds = nativeLookup ??
            (_ => new NativePnpLookupResult(true, new[] { InstanceId }, null));
        try
        {
            await body();
        }
        finally
        {
            cleanup?.Invoke();
            TunAdapterDiagnostics.Runner = previousRunner;
            TunAdapterDiagnostics.RemovalDelayAsync = previousDelay;
            TunAdapterDiagnostics.RequiresNativePnpApi = previousRequirement;
            TunAdapterDiagnostics.RemoveNativePnpDevice = previousRemove;
            TunAdapterDiagnostics.QueryNativePnpPresence = previousQuery;
            TunAdapterDiagnostics.ResolveNativePnpDeviceIds = previousLookup;
            SingBoxManager.ResetTunRemovalQueueForTests();
            TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        }
    }

    private static ProcessResult Ok(string stdout = "") =>
        new(0, stdout, string.Empty, TimeSpan.Zero, false);

    private static bool IsNetshShow(ProcessRequest request) =>
        request.ExecutablePath == "netsh" && request.Arguments.Contains("show");

    private static bool IsNetshDisable(ProcessRequest request) =>
        request.ExecutablePath == "netsh" && request.Arguments.Contains("admin=disabled");

    private static bool IsResolve(ProcessRequest request) =>
        request.ExecutablePath == "powershell.exe"
        && request.Arguments.Any(argument => argument.Contains("PnPDeviceID"));

}
