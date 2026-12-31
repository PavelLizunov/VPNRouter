using VPNRouter.Android;
using VPNRouter.Core.Services.UpdateSources;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidUpdateSessionTests
{
    private static readonly UpdateSourceInfo Experimental = new("2.51.4-r1", string.Empty,
        "candidate.apk", "https://example.invalid/candidate.apk", 1000, null, true, string.Empty);

    [Fact]
    public void BeginCheck_ManualPressJoinsBackgroundCheckAndGetsOneCompletion()
    {
        var session = new AndroidUpdateSession();
        session.SetChannel("stable");
        var background = Assert.IsType<AndroidUpdateSession.Check>(session.BeginCheck(manual: false));
        Assert.False(background.Manual);
        Assert.Null(session.BeginCheck(manual: true));
        Assert.Null(session.BeginCheck(manual: true));

        Assert.True(session.TryCompleteCheck(background));
        Assert.True(background.Manual);
        Assert.False(session.TryCompleteCheck(background));
        Assert.NotNull(session.BeginCheck(manual: true));
    }

    [Fact]
    public void SetChannel_InvalidatesBannerStagedApkAndLateDownload()
    {
        var session = new AndroidUpdateSession();
        session.SetChannel("experimental");
        session.SetOffer(Experimental);
        var candidate = Assert.IsType<AndroidUpdateSession.Offer>(session.PendingOffer);
        Assert.True(session.TryStage(candidate, "candidate.apk"));
        Assert.Equal("candidate.apk", candidate.ApkPath);

        Assert.True(session.SetChannel("stable"));
        Assert.Null(session.PendingOffer);
        Assert.False(session.IsCurrent(candidate));
        Assert.False(session.TryStage(candidate, "late.apk"));

        session.SetChannel("experimental");
        session.SetOffer(Experimental);
        Assert.NotSame(candidate, session.PendingOffer);
        Assert.False(session.TryStage(candidate, "late.apk"));
        Assert.Null(session.PendingOffer!.ApkPath);
    }

    [Fact]
    public void SetChannel_RejectsOldCheckEvenAfterSwitchingBack()
    {
        var session = new AndroidUpdateSession();
        session.SetChannel("experimental");
        var old = Assert.IsType<AndroidUpdateSession.Check>(session.BeginCheck(manual: true));
        session.SetChannel("stable");
        var stable = Assert.IsType<AndroidUpdateSession.Check>(session.BeginCheck(manual: false));
        Assert.False(session.TryCompleteCheck(old));
        Assert.True(session.TryCompleteCheck(stable));

        session.SetChannel("experimental");
        var current = Assert.IsType<AndroidUpdateSession.Check>(session.BeginCheck(manual: true));
        Assert.False(session.TryCompleteCheck(old));
        Assert.True(session.TryCompleteCheck(current));
    }
}
