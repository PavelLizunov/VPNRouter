using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class BackgroundProbesTests
{
    private const string OfficialFeedUrl = "https://ninitux.com/sub/test-only";

    private static NicSnapshot PhysicalNic(string name = "Ethernet", int index = 7, string ip = "192.168.1.50") =>
        new(name, "Intel Ethernet", NetworkInterfaceType.Ethernet, IsUp: true, HasV4Gateway: true,
            V4: IPAddress.Parse(ip), V6: null, Index: index);

    private static BackgroundProbeTarget Target(string ip) =>
        BackgroundProbeTarget.TryCreate(OfficialFeedUrl, BackgroundProbeTargetTests.DirectReality(ip))!;

    [Fact]
    public async Task OffByDefaultDoesNothingAndControlFailureSkipsRound()
    {
        var probes = 0;
        var posts = 0;
        var controlHealthy = false;
        using var sut = new BackgroundProbes(
            readConsent: () => false,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [Target("8.8.8.8")]),
            checkControl: (_, _) => Task.FromResult(controlHealthy),
            probeTarget: (_, _, _, _) => { probes++; return Task.FromResult(BackgroundProbeOutcome.Verified); },
            postReport: (_, _, _) => { posts++; return Task.FromResult(true); },
            platformSupported: true,
            autoStartLoop: false);

        Assert.False(sut.Enabled);
        await sut.RunSingleRoundAsync();
        Assert.Equal(0, probes);
        Assert.Equal(0, posts);

        Assert.True(sut.SetEnabled(true));
        await sut.RunSingleRoundAsync();
        Assert.Equal(0, probes);
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task DisablingCancelsActiveProbeImmediatelyWithoutQueueOrRetry()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = false;
        var posts = 0;

        using var sut = new BackgroundProbes(
            readConsent: () => true,
            writeConsent: _ => true,
            readEnvironment: () => new BackgroundProbeEnvironment(true, PhysicalNic(), 1, null, [Target("8.8.8.8")]),
            checkControl: (_, _) => Task.FromResult(true),
            probeTarget: async (_, _, _, ct) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    return BackgroundProbeOutcome.Verified;
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    throw;
                }
            },
            postReport: (_, _, _) => { posts++; return Task.FromResult(true); },
            platformSupported: true,
            autoStartLoop: false);

        var round = sut.RunSingleRoundAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(sut.SetEnabled(false));
        await round.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(sut.Enabled);
        Assert.True(cancelled);
        Assert.Equal(0, posts);
    }
}
