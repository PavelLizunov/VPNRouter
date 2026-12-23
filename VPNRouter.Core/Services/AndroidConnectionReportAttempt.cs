using System;

namespace VPNRouter.Core.Services;

// Owned by the UI thread. Only the sanitized target crosses back from the
// config builder. A service error alone cannot identify a failed VPN route.
internal sealed class AndroidConnectionReportAttempt(
    Func<long?> begin,
    Action<long?, ConnectionReportTarget?, ConnectionReportResult> complete,
    Action cancel,
    Func<string?, bool> isCurrentCommand)
{
    private Active? _active;

    internal bool HasActiveAttempt => _active != null;
    internal bool Owns(string command) => _active?.Command == command;

    internal void Start(string? command)
    {
        Cancel();
        if (string.IsNullOrWhiteSpace(command) || !IsCurrent(command)) return;
        if (begin() is long id) _active = new Active(id, command);
    }

    internal void CaptureTarget(string command, ConnectionReportTarget? target)
    {
        if (Current(command) is not { } active) return;
        if (target == null || active.Target != null) Cancel();
        else active.Target = target;
    }

    internal void ObserveConnected(AndroidTunnelEvent owner, AndroidTunnelEvent? serviceEvent,
        VpnConnectionState state, bool liveTunnel)
    {
        if (Current(owner.Command) is not { } active) return;
        if (owner.SelectionSuperseded || serviceEvent != owner ||
            string.IsNullOrEmpty(owner.StateEvent) || string.IsNullOrEmpty(owner.Session) ||
            state != VpnConnectionState.Connected || !liveTunnel || active.Target is not { } target)
        {
            Cancel();
            return;
        }
        _active = null;
        complete(active.Id, target, ConnectionReportResult.Unverified);
    }

    internal void Stop(string? command)
    {
        if (Current(command) != null) Cancel();
    }

    private Active? Current(string? command)
    {
        if (_active is not { } active) return null;
        if (!IsCurrent(active.Command))
        {
            Cancel();
            return null;
        }
        return active.Command == command ? active : null;
    }

    internal void Cancel()
    {
        if (_active == null) return;
        _active = null;
        try { cancel(); }
        catch { }
    }

    private bool IsCurrent(string command)
    {
        try { return isCurrentCommand(command); }
        catch { return false; }
    }

    private sealed class Active(long id, string command)
    {
        internal long Id { get; } = id;
        internal string Command { get; } = command;
        internal ConnectionReportTarget? Target { get; set; }
    }
}
