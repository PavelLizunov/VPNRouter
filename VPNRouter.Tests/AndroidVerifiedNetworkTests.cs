using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidVerifiedNetworkTests
{
    [Theory]
    [InlineData(12, 4)]
    [InlineData(11, 5)]
    [InlineData(null, null)]
    public void Dispatch_AfterNetworkChangesDuringConfigBuild_RequiresNewVerification(int? handle, int? generation)
    {
        var verified = new AndroidVerifiedNetwork(11, 4);
        AndroidVerifiedNetwork? current = verified;
        int starts = 0;
        current = handle.HasValue ? new AndroidVerifiedNetwork(handle.Value, generation!.Value) : null;

        Assert.False(AndroidVerifiedNetwork.TryDispatch(verified, () => current, () => starts++));
        Assert.Equal(0, starts);

        var newlyVerified = current ?? new AndroidVerifiedNetwork(13, 7);
        current = newlyVerified;
        Assert.True(AndroidVerifiedNetwork.TryDispatch(newlyVerified, () => current, () => starts++));
        Assert.Equal(1, starts);
    }

    [Fact]
    public void Dispatch_ManualSelection_DoesNotRequireAVerifiedNetwork()
    {
        int starts = 0;
        Assert.True(AndroidVerifiedNetwork.TryDispatch(null, () => null, () => starts++));
        Assert.Equal(1, starts);
    }
}
