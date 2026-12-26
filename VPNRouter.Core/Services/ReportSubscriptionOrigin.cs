using System.Security.Cryptography;
using System.Text.Json;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

// An official registration URL alone does not establish where its rows came
// from. Keep only bounded digests of confirmed first-hop responses, never a
// trust flag in editable YAML or Android preferences. Session copies and
// preference reloads can match; after a restart wait for a normal refresh.
internal sealed class ReportSubscriptionOrigin
{
    internal static ReportSubscriptionOrigin Shared { get; } = new();
    private const int Capacity = 128;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();

    internal void Remember(SubscriptionEntry feed)
    {
        if (Fingerprint(feed) is not { } key) return;
        lock (_gate)
        {
            if (!_known.Add(key)) return;
            _order.Enqueue(key);
            if (_order.Count > Capacity) _known.Remove(_order.Dequeue());
        }
    }

    internal bool IsVerified(SubscriptionEntry feed)
    {
        lock (_gate)
            if (_known.Count == 0) return false;
        if (Fingerprint(feed) is not { } key) return false;
        lock (_gate) return _known.Contains(key);
    }

    private static string? Fingerprint(SubscriptionEntry feed)
    {
        try
        {
            if (feed is not { CacheRejected: false, Servers.Count: > 0, LastRefreshedAt: { } refreshed } ||
                string.IsNullOrWhiteSpace(feed.Id) || !SubscriptionAssistantClient.IsEligible(feed.Url)) return null;

            // The full route matters, including IPv6 alternates and relay rows.
            // Serialize one row at a time, discard credentials immediately.
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var identity = new SubscriptionEntry { Id = feed.Id, Url = feed.Url, LastRefreshedAt = refreshed.ToUniversalTime() };
            Append(JsonSerializer.SerializeToUtf8Bytes(identity, AppJsonContext.Default.SubscriptionEntry));
            foreach (var row in feed.Servers)
            {
                if (row == null) return null;
                Append(JsonSerializer.SerializeToUtf8Bytes(row, AppJsonContext.Default.VlessServerEntry));
            }
            return Convert.ToHexString(hash.GetHashAndReset());

            void Append(byte[] bytes)
            {
                try { hash.AppendData(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
        }
        catch { return null; } // A reporting failure must not break a subscription.
    }
}
