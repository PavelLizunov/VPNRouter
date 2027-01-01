using VPNRouter.Android;
using VPNRouter.Core.Services.UpdateSources;
using Offer = VPNRouter.Android.AndroidUpdateSession.Offer;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidUpdateSessionTests
{
    private static readonly UpdateSourceInfo Experimental = new("2.51.4-r1", string.Empty,
        "candidate.apk", "https://example.invalid/candidate.apk", 1000, null, true, string.Empty);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpeningSettingsDoesNotGrantAccessOrDispatchInstallation(bool settingsOpened)
    {
        var session = new AndroidUpdateSession();
        session.SetOffer(Experimental);
        var offer = session.PendingOffer!;
        offer.Downloading(null);
        Assert.Null(offer.Percent);
        Assert.Equal(Offer.Next.None, offer.Action);
        Assert.False(session.TryStage(offer, ""));
        Assert.True(session.TryStage(offer, "safe.apk"));
        offer.UpdateAccess(true, false);
        offer.RequestedAccess(settingsOpened);
        Assert.Equal(settingsOpened ? Offer.Step.SettingsOpened : Offer.Step.SettingsUnavailable, offer.State);
        Assert.Equal(Offer.Next.OpenSettings, offer.Action);
        Assert.False(offer.StartInstall());
        offer.UpdateAccess(true, false);
        Assert.Equal(Offer.Step.NeedsPermission, offer.State);
        offer.UpdateAccess(true, true);
        Assert.Equal(Offer.Step.Ready, offer.State);
        Assert.True(offer.StartInstall());
        Assert.False(offer.StartInstall());
        offer.FinishDispatch(false);
        Assert.Equal(Offer.Step.LaunchFailed, offer.State);
        Assert.Equal(Offer.Next.Install, offer.Action);
        Assert.True(offer.StartInstall());
        offer.FinishDispatch(true);
        Assert.Equal(Offer.Step.SentToInstaller, offer.State);
        offer.UpdateAccess(false, true);
        Assert.Null(offer.ApkPath);
        Assert.Equal(Offer.Next.Download, offer.Action);
        Assert.False(offer.StartInstall());
    }

    [Fact]
    public void FailedRecheckInvalidatesTheStagedFile()
    {
        var offer = new Offer(Experimental);
        offer.Stage("safe.apk");
        Assert.True(offer.StartInstall());
        offer.Failed(AndroidUpdatePackageStatus.SignerMismatch);
        offer.FinishDispatch(true);
        Assert.Null(offer.ApkPath);
        Assert.Equal(Offer.Step.SignerMismatch, offer.State);
        Assert.Equal(Offer.Next.Download, offer.Action);
    }

    [Fact]
    public void FeedbackIsScopedToTheChannelAndOnlyCompletedChecksHaveATime()
    {
        var session = new AndroidUpdateSession();
        session.SetChannel("stable");
        var old = session.BeginCheck(true)!;
        Assert.True(session.Checking);
        Assert.Null(session.LastCheck);
        session.SetChannel("experimental");
        Assert.False(session.TryCompleteCheck(old, version: "stale"));
        Assert.Null(session.LastCheck);
        Assert.False(session.Checking);
        var started = DateTimeOffset.Now;
        Assert.True(session.TryCompleteCheck(session.BeginCheck(false)!, failed: true, version: "not verified"));
        Assert.True(session.LastCheck!.Failed);
        Assert.Null(session.LastCheck.Version);
        Assert.InRange(session.LastCheck.At, started, DateTimeOffset.Now);
        Assert.True(session.TryCompleteCheck(session.BeginCheck(true)!, version: "2.5.0-r1"));
        Assert.False(session.LastCheck.Failed);
        Assert.Equal("2.5.0-r1", session.LastCheck.Version);
        Assert.True(session.TryCompleteCheck(session.BeginCheck(true)!));
        Assert.False(session.LastCheck.Failed);
        Assert.Null(session.LastCheck.Version);
        session.SetChannel("stable");
        Assert.Null(session.LastCheck);
    }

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
