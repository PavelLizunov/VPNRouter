using VPNRouter.Core.Services.UpdateSources;

namespace VPNRouter.Android;

internal sealed class AndroidUpdateSession
{
    internal sealed class Check
    {
        internal bool Manual { get; set; }
    }

    internal sealed class Offer(UpdateSourceInfo info)
    {
        internal UpdateSourceInfo Info { get; } = info;
        internal string? ApkPath { get; set; }
    }

    private string? _channel;
    private Check? _check;

    internal Offer? PendingOffer { get; private set; }

    internal bool SetChannel(string channel)
    {
        if (_channel == channel) return false;
        _channel = channel;
        _check = null;
        Dismiss();
        return true;
    }

    internal Check? BeginCheck(bool manual)
    {
        if (_check is { } active)
        {
            active.Manual |= manual;
            return null;
        }
        return _check = new Check { Manual = manual };
    }

    internal bool TryCompleteCheck(Check check)
    {
        if (!ReferenceEquals(_check, check)) return false;
        _check = null;
        return true;
    }

    internal bool SetOffer(UpdateSourceInfo info)
    {
        if (PendingOffer?.Info == info) return false;
        PendingOffer = new Offer(info);
        return true;
    }

    internal bool IsCurrent(Offer offer) => ReferenceEquals(PendingOffer, offer);

    internal bool TryStage(Offer offer, string apkPath)
    {
        if (!IsCurrent(offer)) return false;
        offer.ApkPath = apkPath;
        return true;
    }

    internal void Dismiss() => PendingOffer = null;
}
