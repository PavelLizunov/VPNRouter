using System.Net;
using System.Security.Cryptography;
using System.Text;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

// A short-lived ordering hint, never a connectivity verdict. Only a published
// feed carries the exact refresh generation back from a detached fetch.
internal sealed class ProviderAutoHints(TimeProvider clock)
{
    internal const string Header = "X-VPNRouter-Auto-Hints";
    internal const string Capability = "auto-hints-v1";
    private const int MaxEntries = 48;
    private const int MaxSnapshots = 64;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private readonly Lock _gate = new();
    private readonly Dictionary<DateTimeOffset, Snapshot> _snapshots = [];
    private long _network;
    private DateTimeOffset _lastGeneration;

    internal sealed record Snapshot(string FeedHash, long Network, DateTimeOffset Generation, long Received,
        IReadOnlyDictionary<(string Node, string Protocol), int> Priorities);

    internal static ProviderAutoHints Shared { get; } = new(TimeProvider.System);

    // The active host owns network observation. Its observer ignores our own TUN.
    // Without an observer the HTTP client declines hints.
    internal Func<IPAddress, bool>? MatchesUplink { get; set; }

    internal long Network => Interlocked.Read(ref _network);

    internal void NetworkChanged()
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _network);
            _snapshots.Clear();
        }
    }

    private static string FeedHash(string url) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));

    internal void Retire(string url, DateTimeOffset? previous)
    {
        if (previous == null) return;
        lock (_gate)
        {
            if (_snapshots.TryGetValue(previous.Value, out var old) && old.FeedHash == FeedHash(url))
                _snapshots.Remove(previous.Value);
        }
    }

    internal DateTimeOffset Refreshed(string url, long startedOn, string? header, Action<Snapshot>? defer = null)
    {
        var priorities = Parse(header);
        lock (_gate)
        {
            var generation = clock.GetUtcNow();
            // Some system clocks return the same timestamp to parallel requests.
            // A response without a hint must not inherit one from a sibling.
            if (generation <= _lastGeneration)
            {
                // Do not push a saved refresh time into the future if the clock moved back.
                if (_lastGeneration - generation > TimeSpan.FromSeconds(1))
                {
                    _snapshots.Clear();
                    _lastGeneration = generation;
                    return generation;
                }
                generation = _lastGeneration.AddTicks(1);
            }
            _lastGeneration = generation;
            if (priorities != null && startedOn == _network)
            {
                var pending = new Snapshot(FeedHash(url), startedOn, generation, clock.GetTimestamp(), priorities);
                if (defer == null) Publish(pending);
                else defer(pending);
            }
            return generation;
        }
    }

    internal void Publish(Snapshot? pending)
    {
        if (pending == null) return;
        lock (_gate)
        {
            if (pending.Network != _network || clock.GetElapsedTime(pending.Received) >= Lifetime ||
                clock.GetUtcNow() - pending.Generation >= Lifetime) return;
            if (_snapshots.Count >= MaxSnapshots)
                _snapshots.Remove(_snapshots.MinBy(item => item.Value.Received).Key);
            _snapshots[pending.Generation] = pending;
        }
    }

    internal Dictionary<VlessServerEntry, int> Priorities(IEnumerable<SubscriptionEntry> feeds)
    {
        var result = new Dictionary<VlessServerEntry, int>(ReferenceEqualityComparer.Instance);
        foreach (var feed in feeds.Where(feed => feed.Enabled && !feed.CacheRejected))
            foreach (var row in feed.Servers)
            {
                var priority = Priority(feed, row);
                if (priority != 0) result.TryAdd(row, priority);
            }
        return result;
    }

    internal int Priority(SubscriptionEntry feed, VlessServerEntry row) =>
        feed.Enabled && !feed.CacheRejected ? Priority((feed.Url, feed.LastRefreshedAt), row) : 0;

    internal int Priority((string Url, DateTimeOffset? Generation) cache, VlessServerEntry row)
    {
        if (cache.Generation is not { } generation || string.IsNullOrEmpty(cache.Url) ||
            !string.IsNullOrEmpty(row.DetourVia) || row.PairHop != null || row.DirectIpv6 != null) return 0;
        Snapshot snapshot;
        lock (_gate)
        {
            if (!_snapshots.TryGetValue(generation, out var stored)) return 0;
            if (clock.GetElapsedTime(stored.Received) >= Lifetime || clock.GetUtcNow() - generation >= Lifetime)
            {
                _snapshots.Remove(generation);
                return 0;
            }
            snapshot = stored;
        }
        if (snapshot.FeedHash != FeedHash(cache.Url) ||
            ConnectionReportTarget.TryCreate(cache.Url, row, viaIpv6: false) is not { Route: "direct" } target ||
            target.Protocol == "vless" && (!string.Equals(row.Security, "reality", StringComparison.OrdinalIgnoreCase) ||
                                           row.Reality is not { Enabled: true })) return 0;
        return snapshot.Priorities.GetValueOrDefault((target.Node, target.Protocol));
    }

    private static Dictionary<(string, string), int>? Parse(string? value)
    {
        if (value is not { Length: > 3 and <= 4096 } || !value.StartsWith("v1;", StringComparison.Ordinal)) return null;
        var entries = value[3..].Split(';', MaxEntries + 1);
        if (entries.Length > MaxEntries) return null;
        var result = new Dictionary<(string, string), int>();
        foreach (var entry in entries)
        {
            if (entry.Split(':', 4) is not [var node, var protocol, var sign] ||
                node.Length != 64 || node.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f')) ||
                protocol is not ("vless" or "grpc" or "ws" or "xhttp" or "hysteria2" or "tuic") ||
                sign is not ("+" or "-") || !result.TryAdd((node, protocol), sign == "+" ? 1 : -1))
                return null;
        }
        return result;
    }
}
