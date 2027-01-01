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
        internal string? ApkPath { get; private set; }
        internal Step State { get; private set; } = Step.Available;
        internal int? Percent { get; private set; }

        internal enum Step
        {
            Available, Downloading, DownloadFailed, InvalidPackage, SignerMismatch,
            NeedsPermission, SettingsOpened, SettingsUnavailable, Ready,
            LaunchingInstaller, LaunchFailed, SentToInstaller,
        }

        internal enum Next { None, Download, OpenSettings, Install }

        internal Next Action => State switch
        {
            Step.Downloading or Step.LaunchingInstaller => Next.None,
            Step.NeedsPermission or Step.SettingsOpened or Step.SettingsUnavailable => Next.OpenSettings,
            Step.Ready or Step.LaunchFailed or Step.SentToInstaller => Next.Install,
            _ => Next.Download,
        };

        internal void Downloading(int? percent)
        {
            Percent = percent is int value ? Math.Clamp(value, 0, 100) : null;
            State = Step.Downloading;
        }

        internal void Failed(AndroidUpdatePackageStatus? status)
        {
            ApkPath = null;
            State = status switch
            {
                null => Step.DownloadFailed,
                AndroidUpdatePackageStatus.SignerMismatch => Step.SignerMismatch,
                _ => Step.InvalidPackage,
            };
        }

        internal void Stage(string path)
        {
            ApkPath = path;
            State = Step.Ready;
        }

        internal void UpdateAccess(bool present, bool allowed)
        {
            if (ApkPath == null || State == Step.LaunchingInstaller) return;
            if (!present) Failed(null);
            else if (!allowed) State = Step.NeedsPermission;
            else if (Action == Next.OpenSettings) State = Step.Ready;
        }

        internal void RequestedAccess(bool opened)
        {
            if (Action == Next.OpenSettings)
                State = opened ? Step.SettingsOpened : Step.SettingsUnavailable;
        }

        internal bool StartInstall()
        {
            if (Action != Next.Install || ApkPath == null) return false;
            State = Step.LaunchingInstaller;
            return true;
        }

        internal void FinishDispatch(bool opened)
        {
            if (State == Step.LaunchingInstaller)
                State = opened ? Step.SentToInstaller : Step.LaunchFailed;
        }
    }

    private string? _channel;
    private Check? _check;

    internal sealed record Result(DateTimeOffset At, bool Failed, string? Version);
    internal Result? LastCheck { get; private set; }
    internal bool Checking => _check != null;
    internal Offer? PendingOffer { get; private set; }

    internal bool SetChannel(string channel)
    {
        if (_channel == channel) return false;
        _channel = channel;
        _check = null;
        LastCheck = null;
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

    internal bool TryCompleteCheck(Check check, bool failed = false, string? version = null)
    {
        if (!ReferenceEquals(_check, check)) return false;
        _check = null;
        LastCheck = new(DateTimeOffset.Now, failed, failed ? null : version);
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
        if (!IsCurrent(offer) || string.IsNullOrWhiteSpace(apkPath)) return false;
        offer.Stage(apkPath);
        return true;
    }

    internal void Dismiss() => PendingOffer = null;
}
