using VPNRouter.Core.Models;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Core.Services;

/// <summary>What a server is good for, from its protocol and transport. The server lists show it as a coloured icon in
/// front of the name and as the use-case chip; desktop and Android use the same groups, icons and colour tokens.</summary>
public enum ProtocolGroup
{
    Daily,
    StealthWeb,
    WebFallback,
    GamesVoice,
    LowPing,
    WebOnly,
    Fallback,
    Emergency,
}

public static class ProtocolGroups
{
    internal const int ExpandedListLimit = 12;

    public static ProtocolGroup Of(VlessServerEntry? entry)
    {
        if (entry?.Awg != null) return ProtocolGroup.LowPing;
        // A TurnRelay row is a chain entry, not a selectable exit; it shares the
        // emergency-transport look so it never forms a category with no choices.
        if (entry is { Dnstt: not null } or { IsDnsTunnel: true } or { IsTurnRelay: true })
            return ProtocolGroup.Emergency;
        var protocol = (entry?.Protocol ?? "vless").ToLowerInvariant();
        var transport = entry?.Transport?.Type?.ToLowerInvariant();
        return protocol switch
        {
            "hysteria2" or "hy2" or "tuic" => ProtocolGroup.GamesVoice,
            "naive" => ProtocolGroup.WebOnly,
            "amneziawg" or "awg" => ProtocolGroup.LowPing,
            "dns-tunnel" or "dnstt" => ProtocolGroup.Emergency,
            "shadowsocks" or "ss" => ProtocolGroup.Fallback,
            _ when transport is "xhttp" => ProtocolGroup.StealthWeb,
            _ when transport is "ws" or "grpc" => ProtocolGroup.WebFallback,
            _ => ProtocolGroup.Daily,
        };
    }

    /// <summary>The Lucide icon name (<see cref="UiIcons"/>) of the group.</summary>
    public static string Icon(ProtocolGroup group) => group switch
    {
        ProtocolGroup.StealthWeb => UiIcons.Ghost,
        ProtocolGroup.WebFallback => UiIcons.Globe,
        ProtocolGroup.GamesVoice => UiIcons.Zap,
        ProtocolGroup.LowPing => UiIcons.Activity,
        ProtocolGroup.WebOnly => UiIcons.Compass,
        ProtocolGroup.Fallback => UiIcons.LifeBuoy,
        ProtocolGroup.Emergency => UiIcons.Siren,
        _ => UiIcons.VenetianMask,
    };

    /// <summary>The prefix of the group's colour tokens in Tokens.axaml: "{prefix}FgBrush" for the icon and
    /// "{prefix}BgBrush" for the disc behind it.</summary>
    public static string TokenPrefix(ProtocolGroup group) => "Proto" + group;

    internal static string Name(ProtocolGroup group) => group switch
    {
        ProtocolGroup.GamesVoice => Strings.ProtocolUseGamesVoice,
        ProtocolGroup.WebOnly => Strings.ProtocolUseWebOnly,
        ProtocolGroup.LowPing => Strings.ProtocolUseLowLatency,
        ProtocolGroup.Emergency => Strings.ProtocolUseEmergency,
        ProtocolGroup.Fallback => Strings.ProtocolUseFallback,
        ProtocolGroup.StealthWeb => Strings.ProtocolUseStealthWeb,
        ProtocolGroup.WebFallback => Strings.ProtocolUseWebFallback,
        _ => Strings.SmpDailyCategory,
    };

    internal static IReadOnlyList<IGrouping<ProtocolGroup, T>> Group<T>(
        IEnumerable<T> rows, Func<T, VlessServerEntry> entry) =>
        rows.GroupBy(row => Of(entry(row))).OrderBy(group => group.Key).ToArray();

    internal static string Describe(ProtocolGroup category, IEnumerable<VlessServerEntry> entries) =>
        string.Join(" · ", entries.Select(entry =>
        {
            if (entry.Awg != null) return "awg";
            if (entry.Dnstt != null) return "dnstt";
            return category is ProtocolGroup.StealthWeb or ProtocolGroup.WebFallback
                ? entry.Transport?.Type ?? "vless" : entry.Protocol ?? "vless";
        }).Select(protocol => protocol.ToLowerInvariant()).Distinct(StringComparer.Ordinal));
}
