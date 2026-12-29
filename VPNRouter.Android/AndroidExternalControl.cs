using System;

namespace VPNRouter.Android;

// A read failure denies requests in the receiver, but does not prove that
// the user revoked permission. Keep an unknown first read indeterminate.
internal sealed class AndroidExternalControl(Func<bool?> read, Func<bool, bool> commit)
{
    internal bool? Confirmed { get; private set; }

    internal bool? Refresh() => Confirmed = read() ?? Confirmed;

    internal bool TrySave(bool requested)
    {
        if (!commit(requested))
        {
            Refresh();
            return false;
        }
        Confirmed = requested;
        return true;
    }
}
