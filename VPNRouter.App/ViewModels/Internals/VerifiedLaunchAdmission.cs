#nullable enable
using System;
using System.Threading;

namespace VPNRouter.App.ViewModels.Internals;

// The network generation and feed cache behind a verified Connect pick. The guarded engine start
// re-checks this at its final launch admission, after Windows cold-start cleanup or macOS
// privilege setup may have awaited. A rejection there means the verdict went stale while the
// click was waiting, so it is an interrupted check rather than a failed server or an exhausted
// pool.
internal sealed class VerifiedLaunchAdmission(Func<bool> isCurrent)
{
    private int _rejected;

    internal bool Rejected => Volatile.Read(ref _rejected) != 0;

    internal bool IsCurrent()
    {
        if (isCurrent()) return true;
        Volatile.Write(ref _rejected, 1);
        return false;
    }
}
