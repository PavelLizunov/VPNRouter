using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

internal sealed class SubscriptionCacheProjection
{
    internal readonly record struct ScalarKeys(string Original, string? AlternateTls)
    {
        internal bool Matches(VlessServerEntry row) => string.IsNullOrEmpty(row.DetourVia) &&
            Matches(SubscriptionEntry.OutboundKey(row));

        internal bool Matches(string outbound) => outbound == Original || outbound == AlternateTls;
    }

    private readonly HashSet<string> _routes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _outbounds = new(StringComparer.Ordinal);
    private readonly record struct LegacyScalarIdentity(
        (string Host, int Port, string Uuid) Endpoint, string Security, string Flow,
        (string ServerName, string Fingerprint, string PublicKey, string ShortId)? Reality);

    private readonly HashSet<LegacyScalarIdentity> _legacyVless = [];

    internal SubscriptionCacheProjection(IEnumerable<IReadOnlyList<VlessServerEntry>> pools)
    {
        foreach (var pool in pools)
        foreach (var row in pool)
        {
            var outbound = SubscriptionEntry.OutboundKey(row);
            _outbounds.Add(outbound);
            _routes.Add(string.IsNullOrEmpty(row.DetourVia) ? outbound : SubscriptionEntry.RouteKey(row, pool));
            if (GetLegacyScalarIdentity(row) is { } identity) _legacyVless.Add(identity);
        }
    }

    internal static SubscriptionCacheProjection FromRegistered(AppConfig app, IEnumerable<SubscriptionEntry> feeds,
        Func<SubscriptionEntry, bool> retained, bool includeLegacy = true) =>
        new(feeds.Where(retained).Select(feed => feed.Servers)
            .Concat(includeLegacy ? [app.SubscriptionServers] : Array.Empty<List<VlessServerEntry>>()));

    internal bool RemovesMirror(VlessServerEntry row, IReadOnlyList<VlessServerEntry> pool,
        SubscriptionCacheProjection retained, ScalarKeys? legacyMirror = null) =>
        !row.IsRetiredDnsTunnel() && MatchesMirror(row, pool, legacyMirror) && !retained.OwnsRoute(row, pool);

    internal void RemoveMirrors(VlessConfig config, SubscriptionCacheProjection retained)
    {
        var pool = config.Servers;
        var scalar = config.GetLegacyScalarServer();
        var legacy = LegacyMirrorKeys(config);
        var selected = config.FindConfiguredActiveServer(pool);
        var kept = pool.Where(row => !RemovesMirror(row, pool, retained, legacy)).ToList();
        var removeScalar = scalar != null && RemovesMirror(scalar, [], retained, legacy) &&
            !new SubscriptionCacheProjection([kept]).OwnsRoute(scalar, []);
        if (removeScalar) config.ClearLegacyScalarServer();
        if (kept.Count != pool.Count) config.Servers = kept;
        if (selected != null && !kept.Contains(selected) || selected == null && removeScalar)
            config.ActiveServerRow = null;
    }

    internal bool OwnsRoute(VlessServerEntry row, IReadOnlyList<VlessServerEntry> pool) =>
        _routes.Contains(SubscriptionEntry.RouteKey(row, pool));

    internal bool MatchesMirror(VlessServerEntry row, IReadOnlyList<VlessServerEntry> pool, ScalarKeys? legacyMirror = null)
    {
        if (!string.IsNullOrEmpty(row.DetourVia)) return OwnsRoute(row, pool);
        var outbound = SubscriptionEntry.OutboundKey(row);
        return _outbounds.Contains(outbound) || legacyMirror?.Matches(outbound) == true;
    }

    internal ScalarKeys? LegacyMirrorKeys(VlessConfig config)
    {
        var scalar = config.GetLegacyScalarServer();
        if (scalar == null || HasExplicitTransport(scalar) || GetLegacyScalarIdentity(scalar) is not { } identity ||
            !_legacyVless.Contains(identity)) return null;

        var selected = config.FindConfiguredActiveServer(config.Servers);
        if (selected != null && LegacyEndpoint(selected) is { } endpoint && endpoint == identity.Endpoint && HasExplicitTransport(selected) &&
            !MatchesMirror(selected, config.Servers)) return null;

        return GetScalarKeys(config);
    }

    internal static ScalarKeys? GetScalarKeys(VlessConfig config)
    {
        if (config.GetLegacyScalarServer() is not { } scalar) return null;
        var original = SubscriptionEntry.OutboundKey(scalar);
        if (!string.Equals(scalar.Security, "tls", StringComparison.OrdinalIgnoreCase) || HasTlsOptions(scalar.Tls))
            return new(original, null);
        scalar.Tls = new() { Enabled = !scalar.Tls.Enabled };
        return new(original, SubscriptionEntry.OutboundKey(scalar));
    }

    private static bool HasTlsOptions(VlessTlsConfig tls) => tls.Insecure || !string.IsNullOrEmpty(tls.ServerName) ||
        !string.IsNullOrEmpty(tls.Fingerprint) || !string.IsNullOrEmpty(tls.Alpn);

    private static bool HasExplicitTransport(VlessServerEntry row) =>
        row.Transport is { } transport &&
            ((!string.IsNullOrEmpty(transport.Type) && !transport.Type.Equals("tcp", StringComparison.OrdinalIgnoreCase)) ||
                transport.Path is not (null or "" or "/") || transport.Headers is { Count: > 0 } ||
                transport.MaxEarlyData != 0 || !string.IsNullOrEmpty(transport.EarlyDataHeaderName) ||
                !string.IsNullOrEmpty(transport.Mode) || !string.IsNullOrEmpty(transport.Host) ||
                !string.IsNullOrEmpty(transport.XPaddingBytes) || transport.NoGrpcHeader) ||
        row.Tls is { } tls && (HasTlsOptions(tls) || tls.Enabled &&
            !string.Equals(row.Security, "tls", StringComparison.OrdinalIgnoreCase)) ||
        !string.IsNullOrEmpty(row.DetourVia);

    private static LegacyScalarIdentity? GetLegacyScalarIdentity(VlessServerEntry row)
    {
        if (LegacyEndpoint(row) is not { } endpoint) return null;
        var security = (row.Security ?? "reality").ToLowerInvariant();
        var reality = row.Reality ?? new VlessRealityConfig();
        return new(endpoint, security, row.Flow ?? string.Empty, security == "reality"
            ? (reality.ServerName, reality.Fingerprint, reality.PublicKey, reality.ShortId) : null);
    }

    private static (string Host, int Port, string Uuid)? LegacyEndpoint(VlessServerEntry row) =>
        string.Equals(row.Protocol, "vless", StringComparison.OrdinalIgnoreCase) &&
        !row.IsDnsTunnel && row.Dnstt == null && !string.IsNullOrWhiteSpace(row.Server) && !string.IsNullOrWhiteSpace(row.Uuid)
            ? (row.Server.ToUpperInvariant(), row.Port, row.Uuid.ToUpperInvariant()) : null;
}
