using VPNRouter.Android;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidSettingsApplyTests
{
    [Theory]
    [InlineData("connected", "active", null, true)]
    [InlineData("connected", "scanner", "scanner", true)]
    [InlineData("connected", "stop", "scanner", false)]
    [InlineData("connected", "start", null, false)]
    [InlineData("disconnecting", "active", null, false)]
    [InlineData("disconnected", "active", null, false)]
    public void ApplyCannotOvertakeAnotherCommand(string state, string command, string? idleInput, bool allowed)
    {
        string? Read(string key) => key switch
        {
            "vpn_state" => state,
            "vpn_state_command" => "active",
            AndroidSubscriptionRefresh.UiCommand => command,
            _ => null
        };
        Assert.Equal(allowed, AndroidSettingsApply.CanReplaceConnection(Read, idleInput));
    }

    [Theory]
    [InlineData("apply", "new", false, true)]
    [InlineData("apply", "old", false, false)]
    [InlineData("apply", null, false, false)]
    [InlineData("apply", "new", true, false)]
    [InlineData("other", "new", false, false)]
    public void OnlyANewSessionForThisEditCompletesApply(string command, string? session, bool editAgain, bool saved)
    {
        var state = new AndroidSettingsApply();
        state.MarkDirty();
        Assert.True(state.CanApply);
        state.Begin("apply", "old");
        if (editAgain) state.MarkDirty();
        Assert.False(state.CanApply);
        Assert.False(state.Saved);
        Assert.True(state.Complete(new AndroidTunnelEvent(command, "event", session), session != null));
        Assert.Equal(saved, state.Saved);
        Assert.Equal(!saved, state.CanApply);
        Assert.False(state.Complete(new AndroidTunnelEvent("apply", "late", "new"), true));
        Assert.Equal(saved, state.Saved);
    }
}
