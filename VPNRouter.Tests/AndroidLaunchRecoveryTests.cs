using VPNRouter.Android;
using VPNRouter.Core.Services;
using Recovery = VPNRouter.Android.AndroidLaunchRecovery.Action;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidLaunchRecoveryTests : IDisposable
{
    private readonly DirectoryInfo _files = Directory.CreateTempSubdirectory("vpnrouter-start-");
    private string Counter => Path.Combine(_files.FullName, "launch-counter.json");
    public void Dispose() => _files.Delete(recursive: true);

    [Fact]
    public void BackAndReopen_InASurvivingProcess_NeverAddsAStrike()
    {
        var launch = new AndroidLaunchRecovery();
        Assert.Equal(Recovery.None, launch.Begin(_files.FullName));
        Assert.Equal(1, LaunchFailureCounter.Read(Counter).ConsecutiveFailures);
        launch.MarkResumed();
        var stable = File.ReadAllText(Counter);

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(Recovery.None, launch.Begin(_files.FullName));
            Assert.Equal(0, LaunchFailureCounter.Read(Counter).ConsecutiveFailures);
            launch.MarkResumed();
            Assert.Equal(stable, File.ReadAllText(Counter));
        }
        var next = new AndroidLaunchRecovery();
        Assert.Equal(Recovery.None, next.Begin(_files.FullName));
        Assert.Equal(0, next.PreviousUnfinishedStarts);
    }

    [Fact]
    public void RecreationBeforeFirstResume_CountsOnceAndTheReplacementCanConfirmStartup()
    {
        var launch = new AndroidLaunchRecovery();
        for (var i = 0; i < 10; i++)
            Assert.Equal(Recovery.None, launch.Begin(_files.FullName));
        Assert.Equal(1, LaunchFailureCounter.Read(Counter).ConsecutiveFailures);
        launch.MarkResumed();
        Assert.Equal(0, LaunchFailureCounter.Read(Counter).ConsecutiveFailures);
    }

    [Theory]
    [InlineData(0, "None")]
    [InlineData(2, "None")]
    [InlineData(3, "ClearCaches")]
    [InlineData(4, "ClearCaches")]
    [InlineData(5, "ClearCaches")]
    [InlineData(6, "ClearCaches")]
    [InlineData(7, "SuggestDiagnostics")]
    [InlineData(20, "SuggestDiagnostics")]
    public void UpgradeWithAnOldCounter_CanOnlyCleanCachesOrSuggestDiagnostics(int failures, string expected)
    {
        for (var i = 0; i < failures; i++)
            LaunchFailureCounter.IncrementOnStartup(path: Counter);

        var launch = new AndroidLaunchRecovery();
        Assert.Equal(expected, launch.Begin(_files.FullName).ToString());
        Assert.Equal(failures, launch.PreviousUnfinishedStarts);
        Assert.Equal(Recovery.None, launch.Begin(_files.FullName));
        Assert.Equal(expected, launch.Recovery.ToString());
        launch.MarkResumed();
        Assert.Equal(0, LaunchFailureCounter.Read(Counter).ConsecutiveFailures);
        Assert.Equal(Recovery.None, new AndroidLaunchRecovery().Begin(_files.FullName));
    }

    [Fact]
    public void InterruptedProcessesStillTriggerRecoveryAndRespectCooldown()
    {
        Recovery[] expected =
        [
            Recovery.None, Recovery.None, Recovery.None, Recovery.ClearCaches,
            Recovery.None, Recovery.ClearCaches, Recovery.None, Recovery.SuggestDiagnostics,
            Recovery.None,
        ];
        foreach (var action in expected)
            Assert.Equal(action, new AndroidLaunchRecovery().Begin(_files.FullName));
        Assert.Equal(expected.Length, LaunchFailureCounter.Read(Counter).ConsecutiveFailures);
    }
}
