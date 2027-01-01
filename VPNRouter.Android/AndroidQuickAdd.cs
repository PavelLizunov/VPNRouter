using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

// Quick Add edits registrations only. It never reserves a tunnel command or
// replaces an existing selection. The first usable source is bound by the store.
internal sealed record AndroidQuickAdd(string? Url, VlessServerEntry[] Rows)
{
    internal enum Error { Invalid, Retired, Unsupported, Placeholder, MissingHop, Duplicate, Disabled, ConflictingHop }

    internal static AndroidQuickAdd? Parse(string? input, out Error error)
    {
        error = Error.Invalid;
        var text = input?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (AndroidSubscriptionRefresh.IsSubscriptionUrl(text)) return new(text, []);
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Any(AndroidSubscriptionRefresh.IsRetiredUri))
        {
            error = Error.Retired;
            return null;
        }
        if (lines.Any(line => line.StartsWith("naive://", StringComparison.OrdinalIgnoreCase) ||
                              line.StartsWith("naive+https://", StringComparison.OrdinalIgnoreCase) ||
                              line.StartsWith("naive+quic://", StringComparison.OrdinalIgnoreCase)))
        {
            error = Error.Unsupported;
            return null;
        }
        try
        {
            if (lines.Length > 1 && !ServerUriParser.IsWireGuardConf(text))
            {
                error = Error.MissingHop;
                var pair = ServerUriParser.ParseTurnRelayPair(text, out _);
                return pair == null ? null : new(null, pair);
            }
            var row = ServerUriParser.Parse(text);
            if (row.IsTurnRelay || !string.IsNullOrEmpty(row.DetourVia))
            {
                error = Error.MissingHop;
                return null;
            }
            return string.IsNullOrWhiteSpace(row.Server) || row.Port is <= 0 or > 65535
                ? null : new(null, [row]);
        }
        catch (PlaceholderConfigException) { error = Error.Placeholder; return null; }
        catch (Exception) { return null; } // A parser exception can contain the pasted credentials.
    }

    // Called inside EditRegistrations so a concurrent add or refresh cannot
    // leave two copies of a row or overwrite a more recent registration.
    internal Error? AddTo(List<SubscriptionEntry> feeds, out SubscriptionEntry? added)
    {
        added = null;
        if (Url != null)
        {
            if (feeds.Find(feed => feed.Url == Url) is { } existing)
                return existing.Enabled ? Error.Duplicate : Error.Disabled;
            if (AndroidSubscriptionRefresh.SubscriptionHost(Url) is not { } host) return Error.Invalid;
            added = new SubscriptionEntry { Name = host, Url = Url };
            feeds.Add(added);
            return null;
        }

        var manual = feeds.Find(AndroidSubscriptionRefresh.IsManualServerList);
        var target = manual ?? new SubscriptionEntry { Name = "Manual", Url = string.Empty };
        if (Append(feeds, target, Rows) is { } problem) return problem;
        if (manual == null) feeds.Add(target);
        added = target;
        return null;
    }

    // Validate the entire paste before changing any registration. In particular a lone target
    // cannot silently acquire a hop from a different paste with the same outbound ID.
    internal static Error? Append(List<SubscriptionEntry> feeds, SubscriptionEntry target,
        IReadOnlyList<VlessServerEntry> rows)
    {
        if (!target.Enabled) return Error.Disabled;
        if (rows.Count == 0) return Error.Invalid;
        var saved = target.Servers ?? [];
        var routes = saved.Where(row => row is { IsTurnRelay: false })
            .Select(row => SubscriptionEntry.RouteKey(row, saved)).ToHashSet(StringComparer.Ordinal);
        var additions = new List<VlessServerEntry>();
        foreach (var row in rows)
        {
            if (row.IsTurnRelay)
            {
                if (!SubscriptionChainSelection.IsUsableTurnRelayUpstream(row) ||
                    !rows.Any(exit => SubscriptionChainSelection.IsUsableChainTarget(exit) &&
                        string.Equals(exit.DetourVia, row.OutboundId, StringComparison.OrdinalIgnoreCase)))
                    return Error.MissingHop;
            }
            else
            {
                if (!string.IsNullOrEmpty(row.DetourVia) && (!SubscriptionChainSelection.IsUsableChainTarget(row) ||
                    rows.Count(hop => hop.IsTurnRelay &&
                        string.Equals(hop.OutboundId, row.DetourVia, StringComparison.OrdinalIgnoreCase)) != 1))
                    return Error.MissingHop;
                if (!routes.Add(SubscriptionEntry.RouteKey(row, rows))) return Error.Duplicate;
            }
            if (!string.IsNullOrEmpty(row.OutboundId))
            {
                var owners = feeds.Where(feed => feed.Enabled).SelectMany(feed => feed.Servers ?? [])
                    .Where(s => s != null && string.Equals(s.OutboundId, row.OutboundId, StringComparison.OrdinalIgnoreCase))
                    .Take(2).ToList();
                if (owners.Count == 1 && row.IsTurnRelay && saved.Contains(owners[0]) &&
                    SubscriptionEntry.OutboundKey(owners[0]) == SubscriptionEntry.OutboundKey(row)) continue;
                if (owners.Count > 0 || additions.Any(s =>
                    string.Equals(s.OutboundId, row.OutboundId, StringComparison.OrdinalIgnoreCase)))
                    return Error.ConflictingHop;
            }
            additions.Add(row);
        }
        target.Servers = saved;
        target.Servers.AddRange(additions);
        target.LastServerCount = target.Servers.Count;
        return null;
    }
}
