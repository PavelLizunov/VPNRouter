using VPNRouter.Android;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidExternalControlTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void FailedEditAndReadCannotInventASavedChoice(bool? previous, bool requested)
    {
        bool? readable = previous;
        var accept = false;
        var control = new AndroidExternalControl(() => readable, _ => accept);
        Assert.Equal(previous, control.Refresh());
        readable = null;
        Assert.False(control.TrySave(requested));
        Assert.Equal(previous, control.Confirmed);
        readable = previous ?? true;
        Assert.Equal(readable, control.Refresh());
        accept = true;
        Assert.True(control.TrySave(false));
        readable = null;
        Assert.False(control.Refresh());
    }
}
