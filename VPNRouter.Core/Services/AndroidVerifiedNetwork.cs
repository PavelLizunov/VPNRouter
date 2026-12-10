namespace VPNRouter.Core.Services;

internal readonly record struct AndroidVerifiedNetwork(long Handle, long Generation)
{
    // A manual connection has no verification to bind to a particular network.
    internal static bool TryDispatch(AndroidVerifiedNetwork? verified, Func<AndroidVerifiedNetwork?> readCurrent, Action dispatch)
    {
        if (verified != null && verified != readCurrent()) return false;
        dispatch();
        return true;
    }
}
