using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

internal sealed class SubscriptionRejectionJournal(string settingsPath)
{
    private static readonly ConcurrentDictionary<string, byte> Unpersisted = new(StringComparer.Ordinal);
    private readonly string _directory = Path.GetFullPath(settingsPath) + ".rejected-subscriptions";

    internal static SubscriptionRejectionJournal? ForStore(ISettingsStore store, string? path = null) =>
        ReferenceEquals(store, RealSettingsStore.Instance) ? new(path ?? AppPaths.ConfigYamlPath) : null;

    internal static IDisposable? AdmitSpawn(SubscriptionRejectionJournal? journal, Func<bool>? mayLaunch)
    {
        if (mayLaunch == null) return null;
        IDisposable? order = null;
        var admitted = false;
        try
        {
            order = journal?.EnterSpawnOrder();
            admitted = mayLaunch();
            if (admitted) return order;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { }
        finally
        {
            if (!admitted) order?.Dispose();
        }
        throw new TunnelLaunchRejectedException();
    }

    internal IDisposable EnterSpawnOrder(TimeSpan? wait = null)
    {
        const int exclusiveNonBlocking = 2 | 4;
        var unix = OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();
        if (unix) AppPaths.EnsurePrivateUnixDirectory(_directory);
        else Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, ".spawn-order");
        var timer = Stopwatch.StartNew();
        var budget = wait ?? TimeSpan.FromSeconds(5);
        var options = new FileStreamOptions
        {
            Mode = FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite,
            Share = unix ? FileShare.ReadWrite : FileShare.None,
        };
        if (unix) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        do
        {
            FileStream? stream = null;
            var acquired = false;
            try
            {
                stream = new FileStream(path, options);
                if (!unix || Flock(stream.SafeFileHandle.DangerousGetHandle().ToInt32(), exclusiveNonBlocking) == 0)
                {
                    acquired = true;
                    return stream;
                }

                if (Marshal.GetLastPInvokeError() is not (4 or 11 or 35))
                    throw new IOException("Could not acquire the subscription launch order lock.");
            }
            catch (IOException ex) when (unix
                ? ex.HResult is 4 or 11 or 35
                : (ex.HResult & 0xffff) is 32 or 33) { }
            finally
            {
                if (!acquired) stream?.Dispose();
            }

            if (timer.Elapsed >= budget) break;
            Thread.Sleep(20);
        } while (timer.Elapsed < budget);

        throw new IOException("Could not acquire the subscription launch order lock in time.");
    }

    [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    private static extern int Flock(int descriptor, int operation);

    internal void Record(SubscriptionCacheUpdate update)
    {
        if (update.RejectedOption is { } option)
            RecordEvictions(update.Candidate.Url, [update.PreviousRefreshedAt], option);
    }

    internal void RecordEvictions(string url, IEnumerable<DateTimeOffset?> generations, string rejectedOption)
    {
        var markers = generations.Select(generation => MarkerPath(url, generation)).Distinct(StringComparer.Ordinal).ToArray();
        if (markers.Length == 0) return;
        try
        {
            using var order = EnterSpawnOrder();
            foreach (var marker in markers)
            {
                if (!ContainsMarker(marker))
                {
                    using var stream = TryCreateMarker(marker);
                    stream?.Flush(flushToDisk: true);
                }
            }
            foreach (var marker in markers) Unpersisted.TryRemove(marker, out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var marker in markers) Unpersisted.TryAdd(marker, 0);
            throw new UnsupportedServerOptionException(rejectedOption);
        }
    }

    internal bool RetireRevokedCaches(AppSettings settings)
    {
        var app = settings.App;
        if (!string.Equals(app.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase)) return false;
        if (HasRevokedLegacyCache(app))
        {
            app.Subscriptions.Add(new SubscriptionEntry
            {
                Name = "Default", Url = app.SubscriptionUrl!, Servers = app.SubscriptionServers ?? []
            });
        }

        var revoked = app.Subscriptions.Where(feed => feed.Enabled && HasRevokedFeedCache(feed)).ToList();
        var legacyRevoked = !string.IsNullOrWhiteSpace(app.SubscriptionUrl) && IsCacheRevoked(app.SubscriptionUrl, null);
        var previous = new SubscriptionCacheProjection(revoked.Select(feed => feed.Servers)
            .Concat(legacyRevoked ? [app.SubscriptionServers] : Array.Empty<List<VlessServerEntry>>()));
        if (!RetireCaches(settings, app.Subscriptions, revoked.Contains, legacyRevoked)) return false;

        previous.RemoveMirrors(settings.Vless, SubscriptionCacheProjection.FromRegistered(app, app.Subscriptions,
            feed => !HasRevokedFeedCache(feed), includeLegacy: !legacyRevoked));
        return true;
    }

    internal static bool RetireCaches(AppSettings settings, IReadOnlyList<SubscriptionEntry> feeds,
        Func<SubscriptionEntry, bool> isRevoked, bool legacyRevoked)
    {
        var app = settings.App;
        var revoked = feeds.Where(feed => HasCachedPayload(feed) && isRevoked(feed)).ToList();
        var retireLegacy = legacyRevoked && app.SubscriptionServers.Any(row => !row.IsRetiredDnsTunnel());
        if (revoked.Count == 0 && !retireLegacy) return false;

        var chain = SubscriptionChainSelection.Capture(app, feeds, fallbackName: settings.Vless?.ActiveServer);
        var legacyPin = SubscriptionCacheUpdate.CaptureLegacyVlessPin(app, feeds, settings.Vless?.ActiveServer);
        foreach (var feed in revoked)
        {
            // A retired identity is still needed to refuse a saved selection after cache eviction.
            feed.Servers = feed.Servers.Where(row => row.IsRetiredDnsTunnel()).ToList();
            feed.LastServerCount = 0;
            feed.CacheRejected = true;
        }
        if (retireLegacy)
            app.SubscriptionServers = app.SubscriptionServers.Where(row => row.IsRetiredDnsTunnel()).ToList();
        if (chain != null && revoked.Any(feed => feed.Id == chain.FeedId)) chain.KeepUnavailablePin(app);
        if (app.SubscriptionPreference == null && legacyPin != null && revoked.Any(feed => feed.Id == legacyPin.FeedId))
            app.SubscriptionPreference = legacyPin;
        return true;
    }

    internal bool HasRevokedCache(AppSettings settings) => CacheMarkers(settings).Any(IsRevoked);

    internal bool HasRevokedManualFallback(AppSettings settings) => ManualFallbackMarkers(settings).Any(IsRevoked);

    internal Func<bool> CaptureAdmission(AppSettings settings)
    {
        var markers = CacheMarkers(settings).ToArray();
        return () => !markers.Any(IsRevoked);
    }

    // Background checks use enabled official feeds even when the active
    // foreground profile is manual. Retain marker paths only, never feed URLs.
    internal Func<bool> CaptureProbeAdmission(IEnumerable<SubscriptionEntry> feeds)
    {
        var markers = feeds
            .Where(feed => feed is { Enabled: true, CacheRejected: false, Servers.Count: > 0 } &&
                SubscriptionAssistantClient.IsEligible(feed.Url))
            .Select(feed => MarkerPath(feed.Url, feed.LastRefreshedAt))
            .Where(marker => !IsRevoked(marker))
            .ToArray();
        return () => markers.Length > 0 && !markers.Any(IsRevoked);
    }

    private IEnumerable<string> CacheMarkers(AppSettings settings)
    {
        var app = settings.App;
        var mode = app.ConfigMode?.Trim() ?? "generated";
        if (mode.Equals("generated", StringComparison.OrdinalIgnoreCase) && settings.ProjectedSubscriptionCaches is { } caches)
        {
            foreach (var cache in caches)
                if (!string.IsNullOrWhiteSpace(cache.Url)) yield return MarkerPath(cache.Url, cache.RefreshedAt);
            yield break;
        }
        if (!mode.Equals("subscribe", StringComparison.OrdinalIgnoreCase) && !mode.Equals("generated", StringComparison.OrdinalIgnoreCase))
            yield break;
        if (mode.Equals("generated", StringComparison.OrdinalIgnoreCase) && VlessServersResolver.HasActiveManualServer(settings))
        {
            foreach (var marker in ManualFallbackMarkers(settings)) yield return marker;
            yield break;
        }
        if (app.Subscriptions.Count == 0 && !string.IsNullOrWhiteSpace(app.SubscriptionUrl))
            yield return MarkerPath(app.SubscriptionUrl, null);
        foreach (var feed in app.Subscriptions)
            if (feed.Enabled && !string.IsNullOrWhiteSpace(feed.Url) && HasCachedPayload(feed))
                yield return MarkerPath(feed.Url, feed.LastRefreshedAt);
        foreach (var marker in ManualFallbackMarkers(settings)) yield return marker;
    }

    private IEnumerable<string> ManualFallbackMarkers(AppSettings settings)
    {
        var app = settings.App;
        var mode = app.ConfigMode?.Trim() ?? "generated";
        var generated = mode.Equals("generated", StringComparison.OrdinalIgnoreCase);
        if ((!generated && !mode.Equals("subscribe", StringComparison.OrdinalIgnoreCase)) ||
            SubscriptionServerPreference.For(app) != null ||
            ((!generated || !VlessServersResolver.HasActiveManualServer(settings)) &&
                app.Subscriptions.Any(feed => feed.Enabled && feed.Servers.Any(VlessServersResolver.IsUsableRow))))
            yield break;

        var pool = settings.Vless.GetEffectiveServers();
        var fallback = (generated ? settings.Vless.GetActiveServers() : pool).Where(VlessServersResolver.IsUsableRow).ToList();
        if (fallback.Count == 0) yield break;
        foreach (var feed in app.Subscriptions)
        {
            if ((!generated && feed.Enabled) || string.IsNullOrWhiteSpace(feed.Url)) continue;
            var source = new SubscriptionCacheProjection([feed.Servers]);
            var legacyKey = source.LegacyMirrorKeys(settings.Vless);
            if (fallback.Any(row => source.MatchesMirror(row, pool, legacyKey)))
                yield return MarkerPath(feed.Url, feed.LastRefreshedAt);
        }
        if (generated && !string.IsNullOrWhiteSpace(app.SubscriptionUrl) && app.SubscriptionServers.Count > 0)
        {
            var source = new SubscriptionCacheProjection([app.SubscriptionServers]);
            var legacyKey = source.LegacyMirrorKeys(settings.Vless);
            if (fallback.Any(row => source.MatchesMirror(row, pool, legacyKey)))
                yield return MarkerPath(app.SubscriptionUrl, null);
        }
    }

    private bool HasRevokedLegacyCache(AppConfig app) => app.Subscriptions.Count == 0 &&
        !string.IsNullOrWhiteSpace(app.SubscriptionUrl) && IsCacheRevoked(app.SubscriptionUrl, null);

    private bool HasRevokedFeedCache(SubscriptionEntry feed) => !string.IsNullOrWhiteSpace(feed.Url) &&
        HasCachedPayload(feed) && IsCacheRevoked(feed.Url, feed.LastRefreshedAt);

    private static bool HasCachedPayload(SubscriptionEntry feed) =>
        !feed.CacheRejected || feed.Servers.Any(row => !row.IsRetiredDnsTunnel());

    internal bool IsCacheRevoked(string url, DateTimeOffset? lastRefreshedAt) =>
        IsRevoked(MarkerPath(url, lastRefreshedAt));

    internal string CaptureRevision()
    {
        string[] persisted;
        try { persisted = Directory.GetFiles(_directory); }
        catch (DirectoryNotFoundException) { persisted = []; }
        var markers = persisted.Concat(Unpersisted.Keys.Where(path => Path.GetDirectoryName(path) == _directory))
            .Select(Path.GetFileName)
            .Where(name => name is { Length: 64 } && name.All(Uri.IsHexDigit))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', markers))));
    }

    private static bool IsRevoked(string marker) => Unpersisted.ContainsKey(marker) || ContainsMarker(marker);

    private static FileStream? TryCreateMarker(string marker)
    {
        try { return AppPaths.CreatePrivateFile(marker, FileMode.CreateNew); }
        catch (IOException) when (ContainsMarker(marker)) { return null; }
    }

    private string MarkerPath(string url, DateTimeOffset? lastRefreshedAt)
    {
        var generation = lastRefreshedAt?.UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture) ?? "unversioned";
        var bytes = Encoding.UTF8.GetBytes(generation + "\n" + url.Trim());
        try { return Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(bytes))); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static bool ContainsMarker(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
}
