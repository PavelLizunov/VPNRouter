namespace VPNRouter.Android;

// UI thread only. Replacing a button under a finger must not turn a burst
// into the opposite action. Even a suppressed tap extends the quiet period.
internal sealed class AndroidTapGuard
{
    private long? _lastTap;

    internal bool TryAccept(long nowMs, int doubleTapMs)
    {
        var previous = _lastTap;
        _lastTap = nowMs;
        return !previous.HasValue || nowMs - previous.Value >= doubleTapMs;
    }
}
