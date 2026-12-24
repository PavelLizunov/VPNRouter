#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;

namespace VPNRouter.Tests;

public sealed class MvmTwoPhaseStartTimerTests
{
    private sealed class FakeEngineEvents
    {
        public int StartedSubscriptions { get; private set; }
        public int StartedUnsubscriptions { get; private set; }
        public int ConnectedSubscriptions { get; private set; }
        public int ConnectedUnsubscriptions { get; private set; }

        private Action<int>? _startedHandler;
        private Action<int>? _connectedHandler;

        public Action SubscribeStarted(Action<int> handler)
        {
            StartedSubscriptions++;
            _startedHandler = handler;
            return () =>
            {
                StartedUnsubscriptions++;
                _startedHandler = null;
            };
        }

        public Action SubscribeConnected(Action<int> handler)
        {
            ConnectedSubscriptions++;
            _connectedHandler = handler;
            return () =>
            {
                ConnectedUnsubscriptions++;
                _connectedHandler = null;
            };
        }

        public void FireStarted(int pid) => _startedHandler?.Invoke(pid);
        public void FireConnected(int pid) => _connectedHandler?.Invoke(pid);
    }

    private static (Task task, TaskCompletionSource<bool> control) ControlledTask()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return (tcs.Task, tcs);
    }

    [Fact]
    public async Task PhaseA_NoSingBoxIn60s_PhaseATimeout()
    {
        var fake = new FakeEngineEvents();
        var (startTask, _) = ControlledTask();

        var phaseA = TimeSpan.FromMilliseconds(200);
        var phaseB = TimeSpan.FromMilliseconds(2000);

        var start = DateTime.UtcNow;
        var outcome = await TwoPhaseStartCoordinator.RunAsync(
            startTask: startTask,
            subscribeStarted: fake.SubscribeStarted,
            subscribeConnected: fake.SubscribeConnected,
            phaseABudget: phaseA,
            phaseBBudget: phaseB,
            cancellationToken: TestContext.Current.CancellationToken);
        var elapsed = DateTime.UtcNow - start;

        Assert.Equal(TwoPhaseStartOutcome.PhaseATimeout, outcome);
        var lowerBound = phaseA - TimeSpan.FromMilliseconds(20);
        Assert.True(elapsed >= lowerBound,
            $"Expected at least {lowerBound} elapsed (= phaseA {phaseA} - 20ms grace), got {elapsed}");
        Assert.True(elapsed < phaseA + TimeSpan.FromSeconds(2),
            $"Expected at most {phaseA + TimeSpan.FromSeconds(2)} elapsed, got {elapsed}");
    }

    [Fact]
    public async Task PhaseB_ConnectedFiresBefore20s_ReturnsConnected()
    {
        var fake = new FakeEngineEvents();
        var (startTask, _) = ControlledTask();

        var phaseA = TimeSpan.FromMilliseconds(400);
        var phaseB = TimeSpan.FromMilliseconds(400);
        var ct = TestContext.Current.CancellationToken;

        var coordinatorTask = TwoPhaseStartCoordinator.RunAsync(
            startTask: startTask,
            subscribeStarted: fake.SubscribeStarted,
            subscribeConnected: fake.SubscribeConnected,
            phaseABudget: phaseA,
            phaseBBudget: phaseB,
            cancellationToken: ct);

        await Task.Delay(100, ct);
        fake.FireStarted(54321);

        await Task.Delay(100, ct);
        fake.FireConnected(54321);

        var outcome = await coordinatorTask;
        Assert.Equal(TwoPhaseStartOutcome.Connected, outcome);
    }
}
