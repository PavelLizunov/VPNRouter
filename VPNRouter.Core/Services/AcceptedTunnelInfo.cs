using System.Text.Json;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

internal sealed record TunnelServerLabel(string Name, string Address, int Port, string? RowKey = null, string? FeedId = null);

internal sealed partial class AcceptedTunnelInfo
{
    internal string ConfigMode { get; }
    internal bool StartedInSubscriptionMode { get; }
    internal string RoutingMode { get; }
    internal bool AllowsDirectBackgroundProbes { get; }
    internal TunnelServerLabel Server { get; }
    internal AutomaticExitRoutes.Route? AutomaticRoute { get; }
    internal int SubscriptionServerCount { get; }
    private int _exactProxyHttpsWarmup;
    internal bool? ExactProxyHttpsWarmupSucceeded => Volatile.Read(ref _exactProxyHttpsWarmup) switch
    {
        1 => true,
        2 => false,
        _ => null,
    };
    internal void RecordExactProxyHttpsWarmup(bool succeeded) =>
        Volatile.Write(ref _exactProxyHttpsWarmup, succeeded ? 1 : 2);
    private readonly Dictionary<string, TunnelServerLabel> _members = new(StringComparer.Ordinal);
    private readonly (Uri Endpoint, string? Secret)? _controller;
    private readonly AppRoutePolicy? _appRoutePolicy;
    private readonly JsonElement _acceptedRoute;
    private readonly string _tunAddress;
    private readonly bool _usesDnstt;
    private readonly bool _requireHttps;
    internal ClashSingBoxApi? OpenController(Serilog.ILogger logger) =>
        _controller is { } local ? ClashSingBoxApi.ForController(local.Endpoint, local.Secret, logger) : null;

    internal Task<ProbeResult> ProbeProxyAsync(ConfigSanityCheck sanity, CancellationToken ct, bool preferHttps) =>
        _controller is { } local
            ? sanity.ProbeAsync(local.Endpoint, local.Secret, ct, _usesDnstt, preferHttps, onlyHttps: _requireHttps)
            : Task.FromResult(new ProbeResult(true, "No accepted proxy controller", 0));

    internal bool UsesAutoGroup { get; }

    // The desktop may decline to publish a removed row after the runtime committed it.
    // The old choice is a guard for this tunnel only. It never selects a route.
    internal volatile SubscriptionServerPreference? UnpublishedAutomaticPreference;

    internal SubscriptionServerPreference? AutomaticExitIntent(AppSettings settings) =>
        MatchesSubscription(settings) && SubscriptionServerPreference.For(settings.App) is { } active && active.IsAutomatic()
            ? UnpublishedAutomaticPreference ?? active : null;

    internal bool MatchesSubscription(AppSettings settings) =>
        !UsesAutoGroup && ConfigMode == "subscribe" &&
        settings.App.ActiveSubscriptionId is { Length: > 0 } feed && Server.FeedId == feed &&
        settings.App.ActiveSubscriptionRow is { Length: > 0 } row && Server.RowKey == row;

    internal TunnelServerLabel? FindMember(string? tag) =>
        tag != null && _members.TryGetValue(tag, out var member) ? member : null;

    internal AcceptedTunnelInfo(AppSettings settings, string configJson, string serverAddress,
        (Uri Endpoint, string? Secret)? controller, IReadOnlyDictionary<string, VlessServerEntry> proxySources)
    {
        _controller = controller;
        _tunAddress = settings.Tun.Ipv4Address;
        ConfigMode = (settings.App.ConfigMode ?? "generated").Trim().ToLowerInvariant();
        StartedInSubscriptionMode = ConfigMode == "subscribe";
        RoutingMode = string.Equals(SuperStrictPolicy.EffectiveRoutingMode(settings), "full", StringComparison.OrdinalIgnoreCase) ? "full" : "split";
        if (ConfigMode == "custom")
        {
            var name = settings.App.ActiveCustomConfig;
            if (string.IsNullOrEmpty(name)) name = settings.App.CustomConfigs.FirstOrDefault()?.Name;
            Server = new(name ?? "", serverAddress, 0);
            return;
        }

        // Tag assignment and health/protocol filtering belong to the generator. Two different
        // source rows can produce the same host and port, or even identical wire outbounds.
        var feeds = new Dictionary<VlessServerEntry, string>();
        foreach (var feed in settings.App.Subscriptions ?? [])
        {
            if (feed?.Enabled != true || feed.Servers == null) continue;
            foreach (var row in feed.Servers)
                if (row != null) feeds.TryAdd(row, feed.Id);
        }

        TunnelServerLabel Label(VlessServerEntry row) =>
            new(row.Name, row.Server, row.Port, SubscriptionEntry.RowKey(row), feeds.GetValueOrDefault(row));

        if (proxySources.Count > 0)
            ConfigMode = proxySources.Values.Any(feeds.ContainsKey) ? "subscribe" : "generated";
        _requireHttps = ConfigMode == "subscribe" || VlessServersResolver.UsesSubscription(settings) ||
            proxySources.Values.Any(row => row.DirectIpv6 != null);
        SubscriptionServerCount = ConfigMode == "subscribe" ? settings.Vless.GetEffectiveServers().Count : 0;
        Server = proxySources.TryGetValue("proxy", out var direct) ? Label(direct) : new("", serverAddress, 0);
        if (direct != null && SubscriptionServerPreference.For(settings.App)?.IsAutomatic() == true)
            AutomaticRoute = new AutomaticExitRoutes(settings.App.Subscriptions, direct.Name).Find(Server.FeedId, Server.RowKey);

        using var document = JsonDocument.Parse(configJson);
        if (document.RootElement.TryGetProperty("route", out var route))
            _acceptedRoute = route.Clone();
        _appRoutePolicy = AppRoutePolicy.Read(document.RootElement);
        AllowsDirectBackgroundProbes = EvaluateDirectBackgroundProbes(settings, document.RootElement);
        if (!document.RootElement.TryGetProperty("outbounds", out var outbounds)) return;
        _usesDnstt = outbounds.EnumerateArray().Any(outbound =>
            outbound.TryGetProperty("tag", out var tag) && tag.GetString() == "dnstt-transport");
        if (_usesDnstt) _requireHttps = false;
        foreach (var outbound in outbounds.EnumerateArray())
        {
            if (!outbound.TryGetProperty("tag", out var tag) || tag.GetString() != "proxy" ||
                !outbound.TryGetProperty("type", out var type) || type.GetString() != "urltest") continue;
            UsesAutoGroup = true;
            foreach (var child in outbound.GetProperty("outbounds").EnumerateArray())
                if (child.GetString() is { } member && proxySources.TryGetValue(member, out var source))
                    _members.Add(member, Label(source));
            break;
        }
    }

    internal bool RoutesOnlyApp(string processName)
    {
        if (_appRoutePolicy is not { } route || !route.PrimaryProcesses.Contains(processName))
            return false;

        IEnumerable<string> expected = OperatingSystem.IsMacOS()
            ? ConfigGenerator.ExpandMacHelperNames([processName])
            : [processName];
        return route.ProxiedProcesses.IsSubsetOf(expected);
    }

    internal bool RoutesAppDirect(string processName)
    {
        IEnumerable<string> targets = OperatingSystem.IsMacOS()
            ? ConfigGenerator.ExpandMacHelperNames([processName]) : [processName];
        return targets.All(HasDirectOutbound);
    }

    internal bool RoutesGamesDirect(IReadOnlyList<string> games) =>
        games.Count > 0 && _acceptedRoute.ValueKind == JsonValueKind.Object
        && _acceptedRoute.TryGetProperty("final", out var final) && final.ValueKind == JsonValueKind.String
        && final.ValueEquals("proxy") && games.All(RoutesAppDirect);

    internal bool RoutesRussianTrafficDirect()
    {
        if (_acceptedRoute.ValueKind != JsonValueKind.Object ||
            !_acceptedRoute.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.ValueKind != JsonValueKind.Object) return false;
            var action = rule.TryGetProperty("action", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            if (action == "sniff" || IsGeneratedInfrastructureAction(rule, action)) continue;
            if (action is not (null or "route") || !rule.TryGetProperty("outbound", out var outbound)
                || outbound.ValueKind != JsonValueKind.String || !outbound.ValueEquals("direct"))
                return false;
            if (!rule.TryGetProperty("rule_set", out var sets)) continue;
            if (sets.ValueKind != JsonValueKind.Array || sets.GetArrayLength() != 2 ||
                !rule.EnumerateObject().All(field => field.Name is "action" or "outbound" or "rule_set"))
                return false;
            var tags = sets.EnumerateArray().Where(tag => tag.ValueKind == JsonValueKind.String)
                .Select(tag => tag.GetString()).ToHashSet(StringComparer.Ordinal);
            return tags.SetEquals([ConfigGenerator.GeoIpRuleSetTag, ConfigGenerator.GeoSiteRuleSetTag]);
        }
        return false;
    }

    private bool HasDirectOutbound(string process)
    {
        if (_acceptedRoute.ValueKind != JsonValueKind.Object ||
            !_acceptedRoute.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.ValueKind != JsonValueKind.Object) return false;
            if (rule.TryGetProperty("process_name", out var names))
            {
                if (names.ValueKind != JsonValueKind.Array || rule.TryGetProperty("invert", out _)) return false;
                if (!names.EnumerateArray().Any(name => name.ValueKind == JsonValueKind.String &&
                    name.GetString() == process)) continue;
            }

            string? action = null;
            if (rule.TryGetProperty("action", out var actionValue))
            {
                if (actionValue.ValueKind != JsonValueKind.String) return false;
                action = actionValue.GetString();
            }
            if (!rule.TryGetProperty("outbound", out var outbound))
            {
                if (action == "sniff" || IsGeneratedInfrastructureAction(rule, action)) continue;
                return false;
            }
            if (action is not (null or "route") || outbound.ValueKind != JsonValueKind.String
                || !outbound.ValueEquals("direct")) return false;
            if (rule.EnumerateObject().All(field => field.Name is "outbound" or "action" or "process_name"))
                return true;
        }
        return _acceptedRoute.TryGetProperty("final", out var final) && final.ValueKind == JsonValueKind.String && final.ValueEquals("direct");
    }

    private bool IsGeneratedInfrastructureAction(JsonElement rule, string? action)
    {
        if (action == "hijack-dns" && rule.TryGetProperty("protocol", out var protocol)
            && protocol.ValueKind == JsonValueKind.String && protocol.ValueEquals("dns"))
            return rule.EnumerateObject().All(field => field.Name is "action" or "protocol");

        if (action != "reject") return false;
        if (ContainsOnlyString(rule, "rule_set", ConfigGenerator.AdBlockRuleSetTag))
            return rule.EnumerateObject().All(field => field.Name is "action" or "rule_set");

        return rule.TryGetProperty("network", out var network)
            && network.ValueKind == JsonValueKind.String && network.ValueEquals("icmp")
            && ContainsOnlyString(rule, "ip_cidr", _tunAddress)
            && rule.EnumerateObject().All(field => field.Name is "action" or "network" or "ip_cidr");
    }

    private static bool ContainsOnlyString(JsonElement rule, string key, string value)
        => rule.TryGetProperty(key, out var values) && values.ValueKind == JsonValueKind.Array
            && values.GetArrayLength() == 1 && values[0].ValueKind == JsonValueKind.String && values[0].ValueEquals(value);

    private sealed record AppRoutePolicy(HashSet<string> PrimaryProcesses, HashSet<string> ProxiedProcesses)
    {
        internal static AppRoutePolicy? Read(JsonElement config)
        {
            if (!config.TryGetProperty("route", out var route) || route.ValueKind != JsonValueKind.Object ||
                !route.TryGetProperty("final", out var final) || final.ValueKind != JsonValueKind.String ||
                final.GetString() != "direct" ||
                !route.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array)
                return null;

            var primary = new HashSet<string>(StringComparer.Ordinal);
            var proxied = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in rules.EnumerateArray())
            {
                if (rule.ValueKind != JsonValueKind.Object || !rule.TryGetProperty("outbound", out var outbound))
                    continue;
                if (outbound.ValueKind != JsonValueKind.String) return null;
                var tag = outbound.GetString();
                if (tag == "direct")
                {
                    if (primary.Count == 0 && rule.TryGetProperty("rule_set", out _)) return null;
                    continue;
                }
                if (tag is not ("proxy" or "proxy-udp") ||
                    !rule.TryGetProperty("process_name", out var names) || names.ValueKind != JsonValueKind.Array ||
                    names.GetArrayLength() == 0)
                    return null;

                foreach (var name in names.EnumerateArray())
                {
                    if (name.ValueKind != JsonValueKind.String || name.GetString() is not { Length: > 0 } text)
                        return null;
                    proxied.Add(text);
                    if (tag == "proxy") primary.Add(text);
                }
            }
            return new(primary, proxied);
        }
    }
}
