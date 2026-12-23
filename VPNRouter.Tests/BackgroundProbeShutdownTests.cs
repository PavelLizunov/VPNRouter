#nullable enable

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Serilog;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using VPNRouter.Tests.Fakes;
using CoreStrings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class BackgroundProbeShutdownTests
{
    private const string OfficialFeedUrl = "https://ninitux.com/sub/test-only";

    private static NicSnapshot PhysicalNic(string name = "Ethernet", int index = 7, string ip = "192.168.1.50") =>
        new(name, "Intel Ethernet", NetworkInterfaceType.Ethernet, IsUp: true, HasV4Gateway: true,
            V4: IPAddress.Parse(ip), V6: null, Index: index);

    private static BackgroundProbeTarget Target(string ip = "8.8.8.8") =>
        BackgroundProbeTarget.TryCreate(OfficialFeedUrl, BackgroundProbeTargetTests.DirectReality(ip))!;

    private static BackgroundProbeEnvironment ReadyEnvironment() =>
        new(true, PhysicalNic(), 1, null, [Target()]);

    private static string CreateFakeSingBoxBinary()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fake-sb-hp-{Guid.NewGuid():N}.exe");
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static UpdateSourceInfo FakeRelease() => new(
        "99.0.0",
        "https://example.test/release",
        "app.zip",
        "https://example.test/app.zip",
        42,
        new string('a', 64),
        false,
        "fixture");

    [Fact]
    public async Task VerifyForBackgroundProbeDeletesTempConfigAfterBindAndKillsChildOnCancellation()
    {
        var binPath = CreateFakeSingBoxBinary();
        using var logger = new LoggerConfiguration().CreateLogger();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        TcpListener? listener = null;
        string? tmpConfigPath = null;
        try
        {
            var bound = new TaskCompletionSource<TcpListener>(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = new FakeProcessHandle(pid: 5101);
            var runner = new FakeProcessRunner().OnStart(_ => true, request =>
            {
                tmpConfigPath = request.Arguments[2];
                return handle;
            });
            runner.AfterObserversAttached = (request, child) =>
            {
                var configPath = request.Arguments[2];
                Assert.True(File.Exists(configPath));
                using var config = JsonDocument.Parse(File.ReadAllText(configPath));
                var port = config.RootElement.GetProperty("inbounds")[0].GetProperty("listen_port").GetInt32();
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                child.EmitOutput($"INFO[0000] inbound/http[verify-in]: tcp server started at 127.0.0.1:{port}");
                bound.TrySetResult(listener);
            };

            var verifier = new VlessDeepVerifier(logger, binPath, runner);
            using var cancelProbe = new CancellationTokenSource();
            var verifyTask = verifier.VerifyForBackgroundProbeAsync(
                Target().ProbeServer,
                localDns: null,
                outboundInterface: "Ethernet",
                overallTimeout: TimeSpan.FromSeconds(10),
                httpTimeout: TimeSpan.FromSeconds(6),
                cancelProbe.Token);

            var engineListener = await bound.Task.WaitAsync(timeout.Token);
            using var pendingClient = await engineListener.AcceptTcpClientAsync(timeout.Token);

            Assert.NotNull(tmpConfigPath);
            Assert.False(File.Exists(tmpConfigPath!));

            cancelProbe.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => verifyTask.WaitAsync(timeout.Token));

            Assert.True(handle.HasExited);
            Assert.True(handle.KillCallCount >= 1);
            Assert.True(handle.LastKillIncludedChildren);
            Assert.Equal(1, handle.DisposeCallCount);
            Assert.False(File.Exists(tmpConfigPath!));
        }
        finally
        {
            listener?.Stop();
            try { File.Delete(binPath); } catch { }
            if (tmpConfigPath != null) try { File.Delete(tmpConfigPath); } catch { }
        }
    }

    [Fact]
    public async Task VerifyForBackgroundProbeKillsChildAndDeletesTempConfigWhenCancelledBeforeBind()
    {
        var binPath = CreateFakeSingBoxBinary();
        using var logger = new LoggerConfiguration().CreateLogger();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        string? tmpConfigPath = null;
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = new FakeProcessHandle(pid: 5102);
            var runner = new FakeProcessRunner().OnStart(_ => true, request =>
            {
                tmpConfigPath = request.Arguments[2];
                return handle;
            });
            runner.AfterObserversAttached = (_, _) => started.TrySetResult();

            var verifier = new VlessDeepVerifier(logger, binPath, runner);
            using var cancelProbe = new CancellationTokenSource();
            var verifyTask = verifier.VerifyForBackgroundProbeAsync(
                Target().ProbeServer,
                localDns: null,
                outboundInterface: "Ethernet",
                overallTimeout: TimeSpan.FromSeconds(10),
                httpTimeout: TimeSpan.FromSeconds(6),
                cancelProbe.Token);

            await started.Task.WaitAsync(timeout.Token);
            Assert.NotNull(tmpConfigPath);
            Assert.True(File.Exists(tmpConfigPath!));
            Assert.False(handle.HasExited);

            cancelProbe.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => verifyTask.WaitAsync(timeout.Token));

            Assert.True(handle.HasExited);
            Assert.True(handle.KillCallCount >= 1);
            Assert.True(handle.LastKillIncludedChildren);
            Assert.Equal(1, handle.DisposeCallCount);
            Assert.False(File.Exists(tmpConfigPath!));
        }
        finally
        {
            try { File.Delete(binPath); } catch { }
            if (tmpConfigPath != null) try { File.Delete(tmpConfigPath); } catch { }
        }
    }

    [AvaloniaFact]
    public async Task SafeModeRestartCancelsAndDrainsVerifierChildAndTempConfigBeforeLaunchAndExit()
    {
        var binPath = CreateFakeSingBoxBinary();
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        string? tmpConfigPath = null;
        try
        {
            var spawned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = new FakeProcessHandle(pid: 5201);
            var runner = new FakeProcessRunner().OnStart(_ => true, request =>
            {
                tmpConfigPath = request.Arguments[2];
                return handle;
            });
            runner.AfterObserversAttached = (_, _) => spawned.TrySetResult();

            using var probes = new BackgroundProbes(
                readConsent: () => true,
                writeConsent: _ => true,
                readEnvironment: ReadyEnvironment,
                checkControl: (_, _) => Task.FromResult(true),
                probeTarget: (target, uplink, localDns, ct) =>
                {
                    var verifier = new VlessDeepVerifier(logger, binPath, runner) { MaxConcurrency = 1 };
                    return verifier.VerifyForBackgroundProbeAsync(
                        target.ProbeServer, localDns, uplink.Name,
                        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(6), ct);
                },
                postReport: (_, _, _) => Task.FromResult(true),
                platformSupported: true,
                autoStartLoop: true,
                initialDelay: TimeSpan.Zero,
                drainTimeout: TimeSpan.FromSeconds(5));

            var store = new InMemorySettingsStore();
            using var vm = new MainWindowViewModel(store, logger, backgroundProbes: probes);

            await spawned.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.NotNull(tmpConfigPath);
            Assert.True(File.Exists(tmpConfigPath!));
            Assert.False(handle.HasExited);

            var launches = 0;
            var exits = 0;
            vm.LaunchRestart = info =>
            {
                Assert.Contains("--safe", info.ArgumentList);
                Assert.True(handle.HasExited);
                Assert.True(handle.KillCallCount >= 1);
                Assert.Equal(1, handle.DisposeCallCount);
                Assert.False(File.Exists(tmpConfigPath!));
                launches++;
            };
            vm.ExitAfterMenuRestart = _ =>
            {
                Assert.True(handle.HasExited);
                Assert.False(File.Exists(tmpConfigPath!));
                exits++;
            };

            vm.RestartInSafeModeCommand.Execute(null);

            Assert.Equal((1, 1), (launches, exits));
            Assert.False(vm.IsRestartReserved);
        }
        finally
        {
            try { File.Delete(binPath); } catch { }
            if (tmpConfigPath != null) try { File.Delete(tmpConfigPath); } catch { }
        }
    }

    [AvaloniaFact]
    public async Task ResetConfigDrainsJustCancelledSessionBeforeResetLaunchAndExit()
    {
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanedUp = false;
        var consentWrites = new List<bool>();

        using var probes = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: value => { consentWrites.Add(value); return true; },
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (_, _, _, ct) =>
            {
                entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    return BackgroundProbeOutcome.Verified;
                }
                finally
                {
                    await Task.Delay(60);
                    Volatile.Write(ref cleanedUp, true);
                }
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: true,
            initialDelay: TimeSpan.Zero,
            drainTimeout: TimeSpan.FromSeconds(5));

        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store, logger, backgroundProbes: probes);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(Volatile.Read(ref cleanedUp));

        var launches = 0;
        var exits = 0;
        vm.LaunchRestart = info =>
        {
            Assert.DoesNotContain("--safe", info.ArgumentList);
            Assert.True(Volatile.Read(ref cleanedUp));
            launches++;
        };
        vm.ExitAfterMenuRestart = _ =>
        {
            Assert.True(Volatile.Read(ref cleanedUp));
            exits++;
        };

        vm.ResetConfigCommand.Execute(null);
        vm.ResetConfigCommand.Execute(null);

        Assert.Equal((1, 1), (launches, exits));
        Assert.True(Volatile.Read(ref cleanedUp));
        Assert.False(vm.ProbesEnabled);
        Assert.Equal(new[] { false }, consentWrites);
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task QuitAndDisposeDrainActiveAndRecentlyDisabledSessionsBeforeReturning(
        bool quitViaCommand, bool disableBeforeExit)
    {
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanedUp = false;

        using var probes = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (_, _, _, ct) =>
            {
                entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    return BackgroundProbeOutcome.Verified;
                }
                finally
                {
                    await Task.Delay(60);
                    Volatile.Write(ref cleanedUp, true);
                }
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: false,
            drainTimeout: TimeSpan.FromSeconds(5));

        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store, logger, backgroundProbes: probes);

        // Start directly from the Avalonia UI thread to ensure no UI dispatcher deadlock.
        var round = probes.RunSingleRoundAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        if (disableBeforeExit)
            vm.DisableBackgroundProbesCommand.Execute(null);

        var shutdowns = 0;
        vm.RequestDesktopShutdown = () =>
        {
            Assert.True(Volatile.Read(ref cleanedUp));
            shutdowns++;
        };

        if (quitViaCommand)
        {
            vm.QuitCommand.Execute(null);
            Assert.Equal(1, shutdowns);
        }
        else
        {
            vm.Dispose();
        }

        Assert.True(Volatile.Read(ref cleanedUp));
        Assert.True(vm.IsShutdownPrepared);
        await round.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestartTimeoutRefusesRiskyRestartAndRecoversForRetry(bool reset)
    {
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unblock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probeCalls = 0;

        using var probes = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (_, _, _, _) =>
            {
                var call = Interlocked.Increment(ref probeCalls);
                if (call == 1)
                {
                    entered.TrySetResult();
                    await unblock.Task;
                }
                return BackgroundProbeOutcome.Verified;
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: false,
            drainTimeout: TimeSpan.FromMilliseconds(100));

        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store, logger, backgroundProbes: probes);

        // First-run language selection can write the default store during construction.
        var settings = store.Load();
        settings.App.ZapretStrategy = "keep-until-reset";
        store.Save(settings);
        Assert.Equal("keep-until-reset", store.Load().App.ZapretStrategy);

        var launches = 0;
        var exits = 0;
        vm.LaunchRestart = _ => launches++;
        vm.ExitAfterMenuRestart = _ => exits++;

        void ExecuteRestart()
        {
            if (!reset)
            {
                vm.RestartInSafeModeCommand.Execute(null);
            }
            else
            {
                vm.ResetConfigCommand.Execute(null);
                vm.ResetConfigCommand.Execute(null);
            }
        }

        var stuckRound = probes.RunSingleRoundAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        try
        {
            ExecuteRestart();

            Assert.Equal((0, 0), (launches, exits));
            Assert.Equal("keep-until-reset", store.Load().App.ZapretStrategy);
            Assert.Equal(CoreStrings.ZapretRestartPending, vm.StatusText);
            Assert.False(vm.IsRestartReserved);
            Assert.Equal(!reset, vm.ProbesEnabled);
        }
        finally
        {
            unblock.TrySetResult();
        }

        await stuckRound.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // After rollback, normal operation follows the current consent state.
        await probes.RunSingleRoundAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(reset ? 1 : 2, Volatile.Read(ref probeCalls));

        ExecuteRestart();
        Assert.Equal((1, 1), (launches, exits));
        Assert.Equal(!reset, store.Load().App.ZapretStrategy == "keep-until-reset");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedRestartRestoresProbesWhenEnabledAndRespectsRevocation(bool reset)
    {
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanedUp = false;
        var probeCalls = 0;

        using var probes = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (_, _, _, ct) =>
            {
                var call = Interlocked.Increment(ref probeCalls);
                if (call == 1)
                {
                    entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    }
                    finally
                    {
                        Volatile.Write(ref cleanedUp, true);
                    }
                }
                return BackgroundProbeOutcome.Verified;
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: false,
            drainTimeout: TimeSpan.FromSeconds(5));

        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store, logger, backgroundProbes: probes);

        var exits = 0;
        vm.LaunchRestart = _ => throw new InvalidOperationException("simulated launch failure");
        vm.ExitAfterMenuRestart = _ => exits++;

        var round = probes.RunSingleRoundAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        if (!reset)
        {
            vm.RestartInSafeModeCommand.Execute(null);
        }
        else
        {
            vm.ResetConfigCommand.Execute(null);
            vm.ResetConfigCommand.Execute(null);
        }

        await round.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(Volatile.Read(ref cleanedUp));
        Assert.Equal(0, exits);
        Assert.False(vm.IsRestartReserved);
        Assert.Equal(!reset, vm.ProbesEnabled);

        await probes.RunSingleRoundAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(reset ? 1 : 2, Volatile.Read(ref probeCalls));
    }

    [AvaloniaFact]
    public async Task UpdaterRefusesApplyOnDrainTimeoutAndResumesProbesWhenApplyFails()
    {
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unblock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probeCalls = 0;
        var secondCleanedUp = false;
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var probes = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (_, _, _, ct) =>
            {
                var call = Interlocked.Increment(ref probeCalls);
                if (call == 1)
                {
                    entered.TrySetResult();
                    await unblock.Task;
                    return BackgroundProbeOutcome.Skipped;
                }
                if (call == 2)
                {
                    secondEntered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    }
                    finally
                    {
                        Volatile.Write(ref secondCleanedUp, true);
                    }
                }
                return BackgroundProbeOutcome.Verified;
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: false,
            drainTimeout: TimeSpan.FromMilliseconds(100));

        var source = new FakeUpdateSource
        {
            CheckResult = FakeRelease(),
            ApplyReturnValue = false,
        };
        var exits = 0;
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(
            store, logger, updateSource: source, exitApplication: _ => exits++, backgroundProbes: probes);

        await vm.UpdateVm.CheckManuallyCommand.ExecuteAsync(null);

        var stuckRound = probes.RunSingleRoundAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        try
        {
            await vm.UpdateVm.DownloadAndApplyCommand.ExecuteAsync(null);

            Assert.Equal(0, source.ApplyCallCount);
            Assert.Equal(0, exits);
            Assert.False(vm.IsRestartReserved);
            Assert.False(vm.UpdateVm.IsDownloading);
            Assert.True(vm.ProbesEnabled);
        }
        finally
        {
            unblock.TrySetResult();
        }

        await stuckRound.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // Next update attempt drains the active probe before ApplyAsync and restores probes when ApplyAsync returns false.
        var cancellableRound = probes.RunSingleRoundAsync();
        await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await vm.UpdateVm.DownloadAndApplyCommand.ExecuteAsync(null);
        await cancellableRound.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(Volatile.Read(ref secondCleanedUp));
        Assert.Equal(1, source.ApplyCallCount);
        Assert.Equal(0, exits);
        Assert.False(vm.IsRestartReserved);
        Assert.True(vm.ProbesEnabled);

        await probes.RunSingleRoundAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(3, Volatile.Read(ref probeCalls));
    }

    [AvaloniaFact]
    public async Task UpdaterRollbackRespectsConsentRevokedWhileRestartIsReserved()
    {
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        var probeCalls = 0;

        using var probes = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: (_, _, _, _) =>
            {
                Interlocked.Increment(ref probeCalls);
                return Task.FromResult(BackgroundProbeOutcome.Verified);
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: false,
            drainTimeout: TimeSpan.FromSeconds(5));

        var source = new RevokingApplyUpdateSource(FakeRelease(), () => probes.SetEnabled(false));
        var exits = 0;
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(
            store, logger, updateSource: source, exitApplication: _ => exits++, backgroundProbes: probes);

        await vm.UpdateVm.CheckManuallyCommand.ExecuteAsync(null);
        await vm.UpdateVm.DownloadAndApplyCommand.ExecuteAsync(null);

        Assert.Equal(0, exits);
        Assert.False(vm.IsRestartReserved);
        Assert.False(vm.ProbesEnabled);

        await probes.RunSingleRoundAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref probeCalls));
    }

    [Fact]
    public async Task RapidDisableAndReenableStillDrainsPriorSessionOnSuspend()
    {
        var session1Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session1CleanedUp = false;
        var resumed = false;
        var resumedEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;

        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (_, _, _, ct) =>
            {
                var call = Interlocked.Increment(ref callCount);
                if (call == 1)
                {
                    session1Entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    }
                    finally
                    {
                        await Task.Delay(80);
                        Volatile.Write(ref session1CleanedUp, true);
                    }
                }
                else if (Volatile.Read(ref resumed))
                {
                    resumedEntered.TrySetResult();
                }
                return BackgroundProbeOutcome.Verified;
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: true,
            initialDelay: TimeSpan.Zero,
            roundInterval: TimeSpan.FromMinutes(15),
            drainTimeout: TimeSpan.FromSeconds(5));

        await session1Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(sut.SetEnabled(false));
        Assert.True(sut.SetEnabled(true));

        var finish = sut.SuspendForRestart();
        Assert.True(Volatile.Read(ref session1CleanedUp));

        // Rollback resumes normal periodic work since consent is still enabled.
        Volatile.Write(ref resumed, true);
        finish(false);
        await resumedEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [AvaloniaFact]
    public void DisabledProbesDoNotBlockOrDelayRestartAndQuit()
    {
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        var probeCalls = 0;
        var writes = new List<bool>();

        using var probes = new BackgroundProbes(
            readConsent: () => false,
            writeConsent: value => { writes.Add(value); return true; },
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: (_, _, _, _) =>
            {
                Interlocked.Increment(ref probeCalls);
                return Task.FromResult(BackgroundProbeOutcome.Verified);
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: true,
            initialDelay: TimeSpan.Zero);

        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store, logger, backgroundProbes: probes);

        var launches = 0;
        var exits = 0;
        vm.LaunchRestart = _ => launches++;
        vm.ExitAfterMenuRestart = _ => exits++;

        vm.RestartInSafeModeCommand.Execute(null);
        Assert.Equal((1, 1), (launches, exits));
        Assert.True(vm.TryPrepareQuit());
        Assert.Equal(0, Volatile.Read(ref probeCalls));
        Assert.Empty(writes);
    }

    [Fact]
    public async Task VerifyForBackgroundProbeKeepsOwnershipWhileKillRefusedDeletesTempConfigAndConfirmsExitWhenQueryUnavailable()
    {
        var binPath = CreateFakeSingBoxBinary();
        using var logger = new LoggerConfiguration().CreateLogger();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        string? tmpConfigPath = null;
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var waitingForExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = new FakeProcessHandle(pid: 5103)
            {
                RefuseKill = true,
                OnWaitForExit = () => waitingForExit.TrySetResult(),
            };
            var runner = new FakeProcessRunner().OnStart(_ => true, request =>
            {
                tmpConfigPath = request.Arguments[2];
                return handle;
            });
            runner.AfterObserversAttached = (_, _) => started.TrySetResult();

            var verifier = new VlessDeepVerifier(logger, binPath, runner);
            using var cancelProbe = new CancellationTokenSource();
            var verifyTask = verifier.VerifyForBackgroundProbeAsync(
                Target().ProbeServer,
                localDns: null,
                outboundInterface: "Ethernet",
                overallTimeout: TimeSpan.FromSeconds(10),
                httpTimeout: TimeSpan.FromSeconds(6),
                cancelProbe.Token);

            await started.Task.WaitAsync(timeout.Token);
            Assert.NotNull(tmpConfigPath);
            Assert.True(File.Exists(tmpConfigPath!));

            try
            {
                cancelProbe.Cancel();
                await waitingForExit.Task.WaitAsync(timeout.Token);
                handle.ExitQueryUnavailable = true;

                Assert.False(verifyTask.IsCompleted);
                Assert.False(File.Exists(tmpConfigPath!));
                Assert.Null(handle.QueryHasExited());
                Assert.Equal(0, handle.DisposeCallCount);
                Assert.True(handle.KillCallCount >= 1);
            }
            finally
            {
                handle.RefuseKill = false;
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => verifyTask.WaitAsync(timeout.Token));

            Assert.True(handle.KillCallCount >= 2);
            Assert.True(handle.LastKillIncludedChildren);
            Assert.Equal(1, handle.DisposeCallCount);
            Assert.False(File.Exists(tmpConfigPath!));
        }
        finally
        {
            try { File.Delete(binPath); } catch { }
            if (tmpConfigPath != null) try { File.Delete(tmpConfigPath); } catch { }
        }
    }

    [AvaloniaFact]
    public async Task RefuseKillBlocksRestartAndQuitUntilExitConfirmedWithoutStoppingVpn()
    {
        var binPath = CreateFakeSingBoxBinary();
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        string? tmpConfigPath = null;
        try
        {
            var spawned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var waitingForExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var verifierHandle = new FakeProcessHandle(pid: 5202)
            {
                RefuseKill = true,
                OnWaitForExit = () => waitingForExit.TrySetResult(),
            };
            var runner = new FakeProcessRunner().OnStart(_ => true, request =>
            {
                tmpConfigPath = request.Arguments[2];
                return verifierHandle;
            });
            runner.AfterObserversAttached = (_, _) => spawned.TrySetResult();

            using var probes = new BackgroundProbes(
                readConsent: () => true,
                writeConsent: _ => true,
                readEnvironment: ReadyEnvironment,
                checkControl: (_, _) => Task.FromResult(true),
                probeTarget: (target, uplink, localDns, ct) =>
                {
                    var verifier = new VlessDeepVerifier(logger, binPath, runner) { MaxConcurrency = 1 };
                    return verifier.VerifyForBackgroundProbeAsync(
                        target.ProbeServer, localDns, uplink.Name,
                        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(6), ct);
                },
                postReport: (_, _, _) => Task.FromResult(true),
                platformSupported: true,
                autoStartLoop: false,
                drainTimeout: TimeSpan.FromMilliseconds(100));

            var store = new InMemorySettingsStore();
            using var vm = new MainWindowViewModel(store, logger, backgroundProbes: probes);
            using var vpn = new ActiveVpnFixture(vm);

            var launches = 0;
            var exits = 0;
            var shutdowns = 0;
            vm.LaunchRestart = _ => launches++;
            vm.ExitAfterMenuRestart = _ => exits++;
            vm.RequestDesktopShutdown = () => shutdowns++;

            var round = probes.RunSingleRoundAsync();
            await spawned.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.NotNull(tmpConfigPath);
            Assert.True(File.Exists(tmpConfigPath!));

            try
            {
                vm.RestartInSafeModeCommand.Execute(null);
                await waitingForExit.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                Assert.Equal((0, 0), (launches, exits));
                Assert.Equal(CoreStrings.ZapretRestartPending, vm.StatusText);
                Assert.False(vm.IsRestartReserved);
                Assert.False(File.Exists(tmpConfigPath!));
                Assert.False(verifierHandle.HasExited);
                Assert.Equal(0, verifierHandle.DisposeCallCount);
                Assert.True(verifierHandle.KillCallCount >= 1);
                Assert.True(vpn.HasActiveTunnel);
                Assert.False(vpn.Handle.HasExited);
                Assert.Equal(0, vpn.Handle.KillCallCount);

                vm.QuitCommand.Execute(null);
                Assert.Equal(0, shutdowns);
                Assert.False(vm.IsShutdownPrepared);
                Assert.Equal(CoreStrings.HelpProjectQuitPending, vm.StatusText);
                Assert.False(verifierHandle.HasExited);
                Assert.Equal(0, verifierHandle.DisposeCallCount);
                Assert.True(vpn.HasActiveTunnel);
                Assert.False(vpn.Handle.HasExited);
                Assert.Equal(0, vpn.Handle.KillCallCount);
            }
            finally
            {
                verifierHandle.RefuseKill = false;
            }

            await round.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(verifierHandle.HasExited);
            Assert.True(verifierHandle.KillCallCount >= 2);
            Assert.Equal(1, verifierHandle.DisposeCallCount);
            Assert.False(File.Exists(tmpConfigPath!));

            vm.QuitCommand.Execute(null);
            Assert.Equal(1, shutdowns);
            Assert.True(vm.IsShutdownPrepared);
            Assert.False(vpn.HasActiveTunnel);
            Assert.True(vpn.Handle.HasExited);
        }
        finally
        {
            try { File.Delete(binPath); } catch { }
            if (tmpConfigPath != null) try { File.Delete(tmpConfigPath); } catch { }
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedQuitRollsBackProbeSuspensionAndRespectsConsent(bool revoked)
    {
        using var scope = new IsolatedDataDir();
        using var logger = new LoggerConfiguration().CreateLogger();
        var probeCalls = 0;

        using var probes = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: ReadyEnvironment,
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: (_, _, _, _) =>
            {
                Interlocked.Increment(ref probeCalls);
                return Task.FromResult(BackgroundProbeOutcome.Verified);
            },
            postReport: (_, _, _) => Task.FromResult(true),
            platformSupported: true,
            autoStartLoop: false,
            drainTimeout: TimeSpan.FromSeconds(5));

        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store, logger, backgroundProbes: probes);
        using var vpn = new ActiveVpnFixture(vm, unconfirmedStop: true);

        if (revoked)
            vm.DisableBackgroundProbesCommand.Execute(null);

        Assert.False(vm.TryPrepareQuit());
        Assert.False(vm.IsShutdownPrepared);
        Assert.True(vm.SmpStopUnconfirmed);
        Assert.Equal(!revoked, vm.ProbesEnabled);

        await probes.RunSingleRoundAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(revoked ? 0 : 1, Volatile.Read(ref probeCalls));
    }

    private static FieldInfo FindField(object target, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var type = target.GetType();
        return type.GetField(name, flags)
            ?? type.GetField($"<{name}>k__BackingField", flags)
            ?? throw new InvalidOperationException($"Field '{name}' not found on {type.FullName}.");
    }

    private static object? GetField(object target, string name) => FindField(target, name).GetValue(target);

    private static void SetField(object target, string name, object? value) =>
        FindField(target, name).SetValue(target, value);

    private sealed class ActiveVpnFixture : IDisposable
    {
        private readonly CancellationTokenSource _session = new();
        private readonly TunOwnershipLock _tunLease = new();
        private readonly VpnEngine _engine;

        public SingBoxManager Manager { get; }
        public FakeProcessHandle Handle { get; }

        public ActiveVpnFixture(MainWindowViewModel vm, bool unconfirmedStop = false)
        {
            _engine = (VpnEngine)GetField(vm, "_engine")!;
            Handle = new FakeProcessHandle(pid: 5299) { ExitQueryUnavailable = unconfirmedStop };
            if (!unconfirmedStop)
                _session.Token.Register(() => Handle.SignalExit(0));
            Manager = new SingBoxManager(
                new SingBoxSettings(),
                logger: null,
                http: new FakeHttpClient(),
                runner: new FakeProcessRunner());
            SetField(Manager, "_tunLock", _tunLease);
            SetField(Manager, "_ownsTunLock", !unconfirmedStop);
            SetField(Manager, "_handle", Handle);
            if (unconfirmedStop) SetField(Manager, "_exactStopUnconfirmed", true);
            SetField(Manager, "State", SingBoxState.Running);
            SetField(_engine, "_singBox", Manager);
            SetField(_engine, "_sessionCts", _session);
        }

        public bool HasActiveTunnel => _engine.HasActiveTunnel;

        public void Dispose()
        {
            if (ReferenceEquals(GetField(_engine, "_singBox"), Manager))
                SetField(_engine, "_singBox", null);
            if (ReferenceEquals(GetField(_engine, "_sessionCts"), _session))
                SetField(_engine, "_sessionCts", null);
            Handle.ExitQueryUnavailable = false;
            Handle.SignalExit(0);
            SetField(Manager, "_exactStopUnconfirmed", false);
            Manager.Dispose();
            Handle.Dispose();
            _session.Dispose();
            _tunLease.Dispose();
        }
    }

    private sealed class IsolatedDataDir : IDisposable
    {
        private readonly string _previous = AppPaths.DataDir;
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

        public IsolatedDataDir()
        {
            AppPaths.OverrideDataDir(_directory.FullName);
        }

        public void Dispose()
        {
            AppPaths.OverrideDataDir(_previous);
            try { _directory.Delete(recursive: true); } catch { }
        }
    }

    private sealed class RevokingApplyUpdateSource(UpdateSourceInfo release, Action onApply) : IUpdateSource
    {
        public string SourceId => "fake-revoking";

        public Task<UpdateSourceInfo?> CheckAsync(CancellationToken ct = default) =>
            Task.FromResult<UpdateSourceInfo?>(release);

        public Task<IReadOnlyList<UpdateSourceInfo>> ListStableAsync(int maxCount, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<UpdateSourceInfo>>(Array.Empty<UpdateSourceInfo>());

        public Task<IReadOnlyList<UpdateSourceInfo>> ListOlderAsync(
            int maxCount, bool includePrereleases, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<UpdateSourceInfo>>(Array.Empty<UpdateSourceInfo>());

        public Task<string> DownloadAsync(
            UpdateSourceInfo info, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default) =>
            Task.FromResult(Path.Combine(Path.GetTempPath(), "fake-update-staging"));

        public Task<bool> ApplyAsync(UpdateSourceInfo info, string stagedPath, CancellationToken ct = default)
        {
            onApply();
            return Task.FromResult(false);
        }
    }
}
