using System;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

// Settings are saved on edit. Applying them to a live tunnel is a separate
// operation, and a rejected replacement may leave that same tunnel running.
internal sealed class AndroidSettingsApply
{
    private bool _dirty;
    private (string Command, string? Session)? _pending;

    internal bool CanApply => _dirty && _pending == null;
    internal bool Saved => !_dirty && _pending == null;

    internal static bool CanReplaceConnection(Func<string, string?> read, string? localInput)
    {
        var command = read(AndroidSubscriptionRefresh.UiCommand);
        return read("vpn_state") == "connected" && (read("vpn_state_command") == command ||
            localInput != null && localInput == command);
    }

    internal void MarkDirty() => _dirty = true;
    internal void SavedForNextStart() => _dirty = false;

    internal void Begin(string command, string? previousSession)
    {
        _pending = (command, previousSession);
        _dirty = false;
    }

    internal bool Complete(AndroidTunnelEvent owner, bool connected)
    {
        if (_pending is not { } pending) return false;
        _pending = null;
        if (!owner.OwnsCommand(pending.Command) || !connected || owner.Session == null || owner.Session == pending.Session)
            _dirty = true;
        return true;
    }
}
