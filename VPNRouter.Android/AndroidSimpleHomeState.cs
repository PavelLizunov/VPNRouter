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

internal static class AndroidSimpleHomeState
{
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
        _ when !hasConfig => (Strings.SmpHeroAddConfigTitle, Strings.SmpHeroAddConfigHint),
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
