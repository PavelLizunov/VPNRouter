using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Android;

internal enum AndroidAutostartStatus
{
    Unknown,
    Configured,
    NotConfigured,
    Unsupported,
}

internal enum AndroidAssistantAction
{
    Online,
    Unsupported,
    OpenPage,
    Connect,
    Disconnect,
    UseApps,
    UseAllTraffic,
    ConfigureAppRule,
}

internal enum AndroidHomeAction { Hidden, Loading, ChooseApps, Connect }
internal enum AndroidFooterAction { Hidden, Waiting, Cancel, Stop, ChooseApps, Start }

internal enum AndroidHomeTip { None, Notifications, AlwaysOn, Battery }

// A cancelled permission prompt ends an attempt without a tunnel failure.
// Both connection buttons must tell the same story, including after resume.
internal sealed record AndroidConnectionNotice(AndroidTunnelEvent Owner, string Message, bool ConsentCancelled)
{
    internal bool AppliesTo(AndroidTunnelEvent current, VpnConnectionState state) =>
        !current.SelectionSuperseded && current == Owner && state == VpnConnectionState.Disconnected;

    internal string Text => ConsentCancelled ? Strings.AndroidVpnPermissionCancelled :
        string.Format(Strings.DiagErrorOneLiner, Message);
}

// Only one non-modal suggestion per confirmed tunnel. Dismissal, resume and delayed status
// events cannot bring up another prompt over a system dialog or start another activity.
internal sealed class AndroidHomeTips
{
    private string? _session;
    internal AndroidHomeTip Current { get; private set; }

    internal void Update(string? session, bool notifications, bool alwaysOn, bool battery)
    {
        if (string.IsNullOrEmpty(session))
        {
            Current = AndroidHomeTip.None;
            return;
        }
        if (session != _session)
        {
            _session = session;
            Current = notifications ? AndroidHomeTip.Notifications :
                alwaysOn ? AndroidHomeTip.AlwaysOn : battery ? AndroidHomeTip.Battery : AndroidHomeTip.None;
        }
        if (Current == AndroidHomeTip.Notifications && !notifications ||
            Current == AndroidHomeTip.AlwaysOn && !alwaysOn ||
            Current == AndroidHomeTip.Battery && !battery) Current = AndroidHomeTip.None;
    }

    internal bool Dismiss(string? session, AndroidHomeTip expected)
    {
        if (_session != session || Current != expected || expected == AndroidHomeTip.None) return false;
        Current = AndroidHomeTip.None;
        return true;
    }
}

internal static class AndroidSimpleHomeState
{
    internal static bool NeedsApps(string mode, int packageCount, bool strict) =>
        !strict && mode == PerAppFilterMode.Include && packageCount == 0;

    // The active policy is always relevant, even when the next connection
    // will use different settings. At rest show the saved split selection
    // unless the next step already explains that no apps were selected.
    internal static bool ShowRoutingSummary(bool hasActive, string mode, int packageCount, bool strict) =>
        hasActive || (!strict && PerAppFilterMode.IsSplit(mode) && !NeedsApps(mode, packageCount, strict));

    internal static AndroidHomeAction PrimaryAction(VpnConnectionState state, bool loading,
        bool hasSource, bool needsApps) => state switch
    {
        VpnConnectionState.Connecting or VpnConnectionState.Connected or VpnConnectionState.Disconnecting
            => AndroidHomeAction.Hidden,
        _ when loading => AndroidHomeAction.Loading,
        _ when !hasSource => AndroidHomeAction.Hidden,
        _ when needsApps => AndroidHomeAction.ChooseApps,
        _ => AndroidHomeAction.Connect
    };

    internal static AndroidFooterAction FooterAction(VpnConnectionState state, bool intendedConnected,
        bool canCancel, AndroidHomeAction home, bool savedSource, bool publicPage, bool appsPage)
    {
        if (state == VpnConnectionState.Disconnecting) return AndroidFooterAction.Waiting;
        if (state == VpnConnectionState.Connecting)
            return canCancel ? AndroidFooterAction.Cancel : AndroidFooterAction.Waiting;
        if (intendedConnected) return AndroidFooterAction.Stop;
        // The public picker has a separate, reviewed connect action. An editable
        // home link is not a saved source for the advanced window.
        if (!savedSource || publicPage) return AndroidFooterAction.Hidden;
        if (home == AndroidHomeAction.ChooseApps && !appsPage) return AndroidFooterAction.ChooseApps;
        return home == AndroidHomeAction.Connect ? AndroidFooterAction.Start : AndroidFooterAction.Hidden;
    }

    internal static AndroidAutostartStatus Autostart(int sdk, Func<int> readServiceStatus, Func<bool?> readLegacySetting)
    {
        if (sdk < 24) return AndroidAutostartStatus.Unsupported;
        var serviceStatus = sdk >= 29 ? readServiceStatus() : 0;
        if (serviceStatus == 1) return AndroidAutostartStatus.Configured;
        if (serviceStatus == 2) return AndroidAutostartStatus.NotConfigured;
        if (sdk >= 31) return AndroidAutostartStatus.Unknown;
        return readLegacySetting() switch
        {
            true => AndroidAutostartStatus.Configured,
            false => AndroidAutostartStatus.NotConfigured,
            null => AndroidAutostartStatus.Unknown,
        };
    }

    internal static (string Title, string Subtitle) Hero(VpnConnectionState state, bool hasConfig, bool hasError,
        string? uptime = null, string? stats = null, int disabledSubscriptions = 0) => state switch
    {
        VpnConnectionState.Connecting => (Strings.SmpStatusConnecting, Strings.SmpStatusConnectingHint),
        VpnConnectionState.Disconnecting => (Strings.AndroidHomeDisconnecting, string.Empty),
        VpnConnectionState.Connected => (uptime ?? Strings.SimpleStatusTitleOn, stats ?? Strings.SimpleStatusDescOn),
        _ when hasError => (Strings.SmpHeroErrorTitle, string.Empty),
        _ when !hasConfig && disabledSubscriptions > 0 => (Strings.AndroidSubscriptionsOff, Strings.AndroidSubscriptionsOffHint),
        _ when !hasConfig => (Strings.SmpHeroAddConfigTitle, Strings.AndroidHomeSourceHint),
        _ => (Strings.SimpleStatusTitleOff, Strings.SmpStatusDisconnectedHint),
    };

    internal static (bool Connected, bool Busy) Observe(VpnStateSnapshot state, bool current, bool preparing,
        bool hasOwnedSession, bool serviceLive, bool transportActive)
    {
        var connected = current && hasOwnedSession && transportActive &&
            TunnelStateResync.IsConfirmedConnected(state, serviceLive);
        var busy = !current || preparing || state.State is VpnConnectionState.Connecting or VpnConnectionState.Disconnecting ||
            (state.State == VpnConnectionState.Connected && !connected);
        return (connected, busy);
    }

    internal static string RoutingHint(string mode, int packageCount) => mode switch
    {
        PerAppFilterMode.Include when packageCount == 0 => Strings.AndroidHomeChooseAppsHint,
        PerAppFilterMode.Include => Strings.SmpTipSplit,
        PerAppFilterMode.Exclude => Strings.PerAppHintExclude,
        _ => Strings.AndroidHomeAllTrafficHint,
    };

    internal static bool IsValidAssistantGoal(string goal) =>
        !string.IsNullOrWhiteSpace(goal) && goal.Length <= 384 &&
        !goal.Contains("://", StringComparison.Ordinal) && !goal.Any(char.IsControl);

    internal static string? AssistantComposerNotice(string goal)
    {
        if (!IsValidAssistantGoal(goal)) return null;
        return AssistantAction(goal).Action switch
        {
            AndroidAssistantAction.Online => Strings.AssistantDataNotice,
            AndroidAssistantAction.Unsupported => null,
            _ => Strings.AssistantLocalNotice,
        };
    }

    internal static (AndroidAssistantAction Action, string? Control) AssistantAction(string goal)
    {
        if (AssistantRouteGoalParser.Parse(goal) != null) return (AndroidAssistantAction.Unsupported, null);
        var command = AssistantCommand.Parse(goal);
        if (command != null)
        {
            return command.Control switch
            {
                "OpenServerSettings" or "OpenSubscriptions" or "OpenNetworkSettings" or "OpenApplications" or
                    "OpenFreeConfigurations" => (AndroidAssistantAction.OpenPage, command.Control),
                "SetVpnConnected" => (command.Desired == true ? AndroidAssistantAction.Connect : AndroidAssistantAction.Disconnect, null),
                "RouteOnlyApplication" or "RouteApplicationDirect" => (AndroidAssistantAction.ConfigureAppRule, null),
                _ => (AndroidAssistantAction.Unsupported, null),
            };
        }

        return goal.TrimEnd('.', '!').TrimEnd().ToLowerInvariant() switch
        {
            "apps" or "use app rules" or "приложения" or "используй правила приложений" =>
                (AndroidAssistantAction.UseApps, null),
            "all traffic" or "route all traffic" or "весь трафик" or "направь весь трафик" =>
                (AndroidAssistantAction.UseAllTraffic, null),
            _ => (AndroidAssistantAction.Online, null),
        };
    }
}
