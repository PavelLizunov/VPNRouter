using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

// A refresh may update a selected profile only within its registration.
// Detour targets must retain a usable hop. Credential rotation preserves the name and route options.
internal sealed record SubscriptionChainSelection(string FeedId, string Url, VlessServerEntry Target,
    SubscriptionEntry.RouteIdentity? Route, bool IsPinned = false, bool IsCategory = false)
{
    internal static bool RequiresMatchingSuccessor(VlessServerEntry? row) =>
        row != null && (row.IsNativeTransport || row.Dnstt != null || !string.IsNullOrEmpty(row.DetourVia));

    internal static bool IsDirect(VlessServerEntry? row) =>
        row != null && !RequiresMatchingSuccessor(row) &&
        (SubscriptionEntry.UsesVlessOutbound(row) || SubscriptionServerPreference.CanAutoSelect(row));

    internal static SubscriptionChainSelection? Capture(AppConfig app,
        IReadOnlyList<SubscriptionEntry>? registeredFeeds = null)
    {
        if (!string.Equals(app.ConfigMode, "subscribe", StringComparison.OrdinalIgnoreCase)) return null;
        var preference = SubscriptionServerPreference.For(app);
        var inCategory = preference?.CategoryName != null;
        var feeds = (registeredFeeds ?? app.Subscriptions).Where(s => s.Enabled).ToList();
        var scoped = inCategory ? null : preference?.Preferred(app, feeds);
        var source = scoped?.Feed ?? feeds.FirstOrDefault(s => s.Id == app.ActiveSubscriptionId);
        var row = preference == null || inCategory
            ? source?.FindExactRow(app.ActiveSubscriptionServer, app.ActiveSubscriptionRow)
            : scoped?.Server;
        if (inCategory && (row == null || preference!.GetCategory() != ProtocolGroups.Of(row) ||
            !SubscriptionServerPreference.CanAutoSelect(row))) return null;
        if (preference == null && row == null && app.ActiveSubscriptionRow == null)
        {
            // A legacy name-only setting has the same first-match semantics as GetActiveServers.
            var pool = source != null ? source.Servers.AsEnumerable() : feeds.SelectMany(s => s.Servers);
            row = pool.FirstOrDefault(s => !string.IsNullOrEmpty(app.ActiveSubscriptionServer) &&
                string.Equals(s.Name, app.ActiveSubscriptionServer, StringComparison.OrdinalIgnoreCase))
                ?? pool.FirstOrDefault(s => !s.IsTurnRelay);
            if (row != null) source ??= feeds.First(s => s.Servers.Contains(row));
        }
        return source == null || row == null ||
            (!RequiresMatchingSuccessor(row) && !IsDirect(row)) ? null :
            new(source.Id, source.Url, row, SubscriptionEntry.RouteKey(row, source.Servers),
                preference != null && !inCategory, inCategory);
    }

    internal void RebindActive(AppConfig app, List<SubscriptionEntry> feeds, VlessServerEntry successor)
    {
        RebindPin(app, feeds, successor);
        app.ActiveSubscriptionId = FeedId;
        app.ActiveSubscriptionServer = successor.Name;
        app.ActiveSubscriptionRow = SubscriptionEntry.RowKey(successor);
    }

    internal void RebindPin(AppConfig app, List<SubscriptionEntry> feeds, VlessServerEntry successor)
    {
        if (SubscriptionServerPreference.For(app) is not { CategoryName: null } pin ||
            pin.FeedId != FeedId || pin.RowKey != SubscriptionEntry.RowKey(Target)) return;

        var feed = feeds.FirstOrDefault(s => s.Enabled && s.Id == FeedId && s.Url == Url);
        if (feed != null && (Target.IsNativeTransport || MatchesRoute(successor, feed) ||
            (IsDirect(Target) && SubscriptionEntry.DirectCredentialRotationKey(Target) is { } key &&
                MatchesDirectCredentialRotation(successor, key)) ||
            (MatchesChainedVlessRotation(SubscriptionEntry.RouteKey(successor, feed.Servers)) &&
                ReferenceEquals(Match(feed, feeds.Where(s => s.Enabled).SelectMany(s => s.Servers)), successor))))
            app.SubscriptionPreference = pin with { RowKey = SubscriptionEntry.RowKey(successor) };
    }

    internal bool CanAcceptMissingMatch(SubscriptionEntry? feed, bool ambiguous) =>
        !ambiguous && !IsPinned && IsOwningFeed(feed) &&
        (IsCategory || (IsDirect(Target) && !feed!.Servers.Any(row => row.Port == Target.Port &&
            string.Equals(row.Server, Target.Server, StringComparison.OrdinalIgnoreCase))));

    private bool IsOwningFeed(SubscriptionEntry? feed) =>
        feed != null && feed.Enabled && feed.Id == FeedId && feed.Url == Url;

    private bool MatchesRoute(VlessServerEntry candidate, SubscriptionEntry feed) =>
        SubscriptionEntry.RouteKey(candidate, feed.Servers) == Route;

    private bool MatchesDirectCredentialRotation(VlessServerEntry candidate, string key) =>
        IsDirect(candidate) && candidate.Name == Target.Name &&
        SubscriptionEntry.DirectCredentialRotationKey(candidate) == key;

    private bool MatchesChainedVlessRotation(SubscriptionEntry.RouteIdentity candidate) =>
        Route?.CredentialRotationKey is { } key && candidate.CredentialRotationKey == key;

    internal VlessServerEntry? Match(SubscriptionEntry? feed, IEnumerable<VlessServerEntry> enabledRows) =>
        Match(feed, enabledRows, out _);

    internal VlessServerEntry? Match(SubscriptionEntry? feed, IEnumerable<VlessServerEntry> enabledRows, out bool ambiguous)
    {
        ambiguous = false;
        if (feed == null || !IsOwningFeed(feed)) return null;
        var direct = IsDirect(Target);
        if (direct || Target.IsNativeTransport)
        {
            var exactRow = feed.FindExactRow(Target.Name, SubscriptionEntry.RowKey(Target));
            if (exactRow != null && ConfigGenerator.IsServerRuntimeAvailable(exactRow)) return exactRow;

            var equivalent = feed.Servers.Where(row => !row.IsTurnRelay && string.IsNullOrEmpty(row.DetourVia) &&
                (!direct || IsDirect(row)) && ConfigGenerator.IsServerRuntimeAvailable(row) &&
                MatchesRoute(row, feed)).Take(2).ToList();
            if (equivalent.Count > 0) return Unique(equivalent, out ambiguous);

            if (direct && SubscriptionEntry.DirectCredentialRotationKey(Target) is { } rotationKey)
            {
                var rotated = feed.Servers.Where(row => ConfigGenerator.IsServerRuntimeAvailable(row) &&
                    MatchesDirectCredentialRotation(row, rotationKey)).Take(2).ToList();
                return Unique(rotated, out ambiguous);
            }

            if (!Target.IsNativeTransport) return null;
            var sameProfile = feed.Servers.Where(row =>
                string.IsNullOrEmpty(row.DetourVia) && row.Protocol == Target.Protocol &&
                row.Name == Target.Name && row.Server == Target.Server && row.Port == Target.Port &&
                ConfigGenerator.IsServerRuntimeAvailable(row)).Take(2).ToList();
            return Unique(sameProfile, out ambiguous);
        }
        if (Target.Dnstt is { } authority)
        {
            var matches = feed.Servers.Where(row => row.Dnstt is { } next
                && SingBoxFeatures.DnsttAvailable && row.OutboundId == Target.OutboundId
                && row.Server == Target.Server && row.Port == Target.Port
                && next.Domain == authority.Domain && next.NoiseKey == authority.NoiseKey
                && next.SshHostKey == authority.SshHostKey).ToList();
            if (matches.Count <= 1) return matches.FirstOrDefault();
            var sameGrant = matches.Where(row => row.Dnstt!.SshPrivateKey == authority.SshPrivateKey).Take(2).ToArray();
            return sameGrant.Length == 1 ? sameGrant[0] : null;
        }
        var byId = enabledRows.Where(s => !string.IsNullOrEmpty(s.OutboundId))
            .ToLookup(s => s.OutboundId, StringComparer.OrdinalIgnoreCase);
        var candidates = new List<(VlessServerEntry Exit, VlessServerEntry Hop, SubscriptionEntry.RouteIdentity Identity)>();
        foreach (var row in feed.Servers)
        {
            if (string.IsNullOrEmpty(row.DetourVia) || row.Port != Target.Port ||
                row.Server != Target.Server || !IsUsableChainTarget(row)) continue;
            var hops = byId[row.DetourVia].Take(2).ToArray();
            if (hops.Length == 1 && feed.Servers.Contains(hops[0]) &&
                string.IsNullOrEmpty(hops[0].DetourVia) && IsUsableChainUpstream(hops[0]))
                candidates.Add((row, hops[0], SubscriptionEntry.RouteKey(row, feed.Servers)));
        }

        var sameRoute = candidates.Where(candidate => candidate.Identity == Route).Select(candidate => candidate.Exit).ToList();
        if (sameRoute.Count == 1) return sameRoute[0];
        if (sameRoute.Count > 1)
        {
            var oldKey = SubscriptionEntry.RowKey(Target);
            var exact = sameRoute.Where(row => SubscriptionEntry.RowKey(row) == oldKey).Take(2).ToArray();
            return exact.Length == 1 ? exact[0] : null;
        }

        var rotations = candidates.Where(candidate => MatchesChainedVlessRotation(candidate.Identity)).Take(2).ToArray();
        if (rotations.Length > 0) return rotations.Length == 1 ? rotations[0].Exit : null;

        if (IsPinned) return null;
        var targetKey = SubscriptionEntry.OutboundRouteKey(Target);
        var replacements = candidates.Where(candidate => SubscriptionEntry.OutboundRouteKey(candidate.Exit) == targetKey)
            .Take(2).ToArray();
        if (replacements.Length != 1) return null;
        var replacement = replacements[0];
        // An unpinned hop can move when the exit is unchanged. At the old VLESS endpoint
        // the successor must have already matched by route or credential rotation.
        if (Route?.VlessUpstream is { } previous && previous.Port == replacement.Hop.Port &&
            string.Equals(previous.Server, replacement.Hop.Server, StringComparison.OrdinalIgnoreCase)) return null;
        return replacement.Exit;
    }

    private static VlessServerEntry? Unique(List<VlessServerEntry> candidates, out bool ambiguous)
    {
        ambiguous = candidates.Count > 1;
        return candidates.Count == 1 ? candidates[0] : null;
    }

    // A direct VLESS entry or a complete TurnRelay hop is a valid upstream. A
    // VMess/VLESS exit is a valid target when the app feed marks it as chained;
    // neither TurnRelay nor VMess ever becomes a standalone target.
    internal static bool IsUsableChainTarget(VlessServerEntry row) =>
        !row.IsTurnRelay && (IsUsableVlessUpstream(row) || IsUsableVmessTarget(row));

    internal static bool IsUsableChainUpstream(VlessServerEntry row) =>
        row.IsTurnRelay ? IsUsableTurnRelayUpstream(row) : IsUsableVlessUpstream(row);

    internal static bool IsUsableTurnRelayUpstream(VlessServerEntry row) =>
        SingBoxFeatures.TurnRelayAvailable && row.TurnRelay is { } profile && profile.IsComplete() &&
        TurnRelayConfig.IsLiteralIp(row.Server) && row.Port is > 0 and <= 65535 &&
        TurnRelayUriParser.IsValidId(row.OutboundId) &&
        !VlessServersResolver.IsPlaceholderEntry(row);

    private static bool IsUsableVlessUpstream(VlessServerEntry row) =>
        string.Equals(row.Protocol ?? "vless", "vless", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(row.Transport?.Type, "xhttp", StringComparison.OrdinalIgnoreCase) &&
        row.Awg == null && !row.IsDnsTunnel && !row.IsTurnRelay && !string.IsNullOrWhiteSpace(row.Server) &&
        row.Server != "your.server.com" && row.Port is > 0 and <= 65535 && !string.IsNullOrWhiteSpace(row.Uuid) &&
        !VlessServersResolver.IsPlaceholderEntry(row) &&
        (!string.Equals(row.Security, "reality", StringComparison.OrdinalIgnoreCase) ||
            VlessUriParser.IsValidRealityPublicKey(row.Reality?.PublicKey));

    private static bool IsUsableVmessTarget(VlessServerEntry row)
    {
        var transport = row.Transport?.Type;
        var tls = row.Tls;
        return string.Equals(row.Protocol ?? "vless", "vmess", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(row.Server) && row.Server != "your.server.com" &&
            row.Port is > 0 and <= 65535 && !string.IsNullOrWhiteSpace(row.Uuid) &&
            row.AlterId == 0 && VmessUriParser.TryNormalizeAeadSecurity(row.VmessSecurity, out _) &&
            tls is not null && tls.Enabled && !string.IsNullOrWhiteSpace(tls.ServerName) &&
            !VlessServersResolver.IsPlaceholderEntry(row) &&
            (string.IsNullOrEmpty(transport) ||
                transport.Equals("tcp", StringComparison.OrdinalIgnoreCase) ||
                transport.Equals("ws", StringComparison.OrdinalIgnoreCase));
    }
}
