using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Headless.Storage;

namespace VPNRouter.Headless.Features;

public sealed class SubscriptionFeature
{
    private readonly ConfigStorage _storage;
    private readonly ILogger _logger;
    private SingBoxRuntimePolicy? _policy;

    private SingBoxRuntimePolicy? EffectivePolicy => SingBoxRuntimePolicy.Capture(ref _policy);

    public SubscriptionFeature(ConfigStorage storage, ILogger? logger = null)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _logger = logger ?? Log.Logger;
        _policy = SingBoxRuntimePolicy.Current ?? (OperatingSystem.IsLinux() ? SingBoxRuntimePolicy.DefaultProduction : null);
    }

    public object List(JsonElement parameters)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        RouterBackend.EnsureAllowedProperties(parameters, "offset", "limit");

        int offset = 0;
        int limit = 100;

        if (parameters.ValueKind == JsonValueKind.Object)
        {
            if (parameters.TryGetProperty("offset", out var offsetProp))
            {
                if (!offsetProp.TryGetInt32(out var o) || o < 0)
                    throw new RouterException("invalid_argument", "offset must be a non-negative integer");
                offset = o;
            }

            if (parameters.TryGetProperty("limit", out var limitProp))
            {
                if (!limitProp.TryGetInt32(out var l) || l < 1 || l > 100)
                    throw new RouterException("invalid_argument", "limit must be an integer between 1 and 100");
                limit = l;
            }
        }

        var settings = _storage.GetSettings();
        var subs = settings.App?.Subscriptions ?? new List<SubscriptionEntry>();
        var total = subs.Count;

        // Invariant: URLs are strictly write-only and excluded from list snapshots
        var items = subs
            .Skip(offset)
            .Take(limit)
            .Select(s => new
            {
                id = s.Id,
                name = s.Name,
                enabled = s.Enabled,
                serverCount = s.Servers?.Count(row => !row.IsRetiredDnsTunnel()) ?? s.LastServerCount
            })
            .ToList();

        return new { items, total };
    }

    public void Add(JsonElement parameters)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        RouterBackend.EnsureAllowedProperties(parameters, "revision", "name", "url");

        if (!parameters.TryGetProperty("revision", out var revProp) || revProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing revision parameter");

        if (!parameters.TryGetProperty("name", out var nameProp) || nameProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing name parameter");

        if (!parameters.TryGetProperty("url", out var urlProp) || urlProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing url parameter");

        var revision = revProp.GetString()!;
        var name = nameProp.GetString()!.Trim();
        var url = urlProp.GetString()!.Trim();

        if (string.IsNullOrWhiteSpace(name))
            throw new RouterException("invalid_argument", "Subscription name must not be empty");

        if (name.Length > 256)
            throw new RouterException("invalid_argument", "Subscription name exceeds 256 characters");

        if (string.IsNullOrWhiteSpace(url))
            throw new RouterException("invalid_argument", "Subscription URL must not be empty");

        if (url.Length > 2048)
            throw new RouterException("invalid_argument", "Subscription URL exceeds 2048 characters");

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new RouterException("invalid_argument", "Subscription URL must be a valid http or https URL");
        }

        _storage.ValidateRevision(revision);

        var settings = _storage.GetSettings();
        settings.App.Subscriptions ??= new List<SubscriptionEntry>();

        var entry = new SubscriptionEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            Url = url,
            Enabled = true,
            Servers = new List<VlessServerEntry>()
        };

        settings.App.Subscriptions.Add(entry);
        _storage.SaveSettings(settings, revision);
        _logger.Information("[SubscriptionFeature] Added subscription {Name}", name);
    }

    public void Remove(JsonElement parameters)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        RouterBackend.EnsureAllowedProperties(parameters, "revision", "id");

        if (!parameters.TryGetProperty("revision", out var revProp) || revProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing revision parameter");

        if (!parameters.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing id parameter");

        var revision = revProp.GetString()!;
        var id = idProp.GetString()!;

        _storage.ValidateRevision(revision);

        var settings = _storage.GetSettings();
        var subs = settings.App?.Subscriptions ?? new List<SubscriptionEntry>();
        var sub = subs.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
        if (sub == null)
            throw new RouterException("not_found", "Subscription not found");

        subs.Remove(sub);
        ReconcileActiveSubscriptionServer(settings);

        _storage.SaveSettings(settings, revision);
        _logger.Information("[SubscriptionFeature] Removed subscription {Id}", id);
    }

    public void Enable(JsonElement parameters)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        RouterBackend.EnsureAllowedProperties(parameters, "revision", "id", "enabled");

        if (!parameters.TryGetProperty("revision", out var revProp) || revProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing revision parameter");

        if (!parameters.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing id parameter");

        if (!parameters.TryGetProperty("enabled", out var enabledProp) ||
            (enabledProp.ValueKind != JsonValueKind.True && enabledProp.ValueKind != JsonValueKind.False))
        {
            throw new RouterException("invalid_argument", "Missing or invalid enabled parameter");
        }

        var revision = revProp.GetString()!;
        var id = idProp.GetString()!;
        var enabled = enabledProp.GetBoolean();

        _storage.ValidateRevision(revision);

        var settings = _storage.GetSettings();
        var subs = settings.App?.Subscriptions ?? new List<SubscriptionEntry>();
        var sub = subs.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
        if (sub == null)
            throw new RouterException("not_found", "Subscription not found");

        sub.Enabled = enabled;
        ReconcileActiveSubscriptionServer(settings);

        _storage.SaveSettings(settings, revision);
        _logger.Information("[SubscriptionFeature] Set subscription {Id} enabled={Enabled}", id, enabled);
    }

    public async Task RefreshAsync(JsonElement parameters, Action<object>? progress, CancellationToken ct)
    {
        using var policyScope = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        RouterBackend.EnsureAllowedProperties(parameters, "revision", "id");

        if (!parameters.TryGetProperty("revision", out var revProp) || revProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing revision parameter");

        var revision = revProp.GetString()!;

        string? targetId = null;
        if (parameters.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
        {
            targetId = idProp.GetString();
        }

        var settings = _storage.GetSettingsAtRevision(revision);
        var app = settings.App;
        var subs = app.Subscriptions;
        List<SubscriptionEntry> targets;
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            var match = subs.FirstOrDefault(s => string.Equals(s.Id, targetId, StringComparison.Ordinal));
            if (match == null)
                throw new RouterException("not_found", "Subscription not found");
            targets = new List<SubscriptionEntry> { match };
        }
        else
        {
            if (subs.Count == 0 && !string.IsNullOrWhiteSpace(app.SubscriptionUrl))
            {
                // Stage the legacy feed in the candidate; a transient failure keeps the original file.
                subs.Add(new SubscriptionEntry
                {
                    Name = "Default", Url = app.SubscriptionUrl, Servers = app.SubscriptionServers
                });
                app.SubscriptionServers = new();
            }
            targets = subs.Where(s => s.Enabled).ToList();
        }

        var chain = SubscriptionChainSelection.Capture(app, fallbackName: settings.Vless?.ActiveServer);
        var previousPools = targets.Select(feed => feed.Servers).ToList();
        var journal = new SubscriptionRejectionJournal(_storage.ConfigPath);
        var targetsByUrl = targets.ToLookup(feed => UrlKey(feed.Url), StringComparer.Ordinal);
        var fetchedUrls = new HashSet<string>(StringComparer.Ordinal);
        var rejectedUpdates = new Dictionary<string, (SubscriptionEntry Candidate, string Option)>(StringComparer.Ordinal);

        void PersistRejections()
        {
            if (rejectedUpdates.Count == 0) return;
            // Keep ordinary successes staged when the batch fails, while retiring authoritatively rejected caches.
            var persisted = _storage.GetSettingsAtRevision(revision);
            foreach (var (url, (candidate, option)) in rejectedUpdates)
            {
                var evicted = ApplyRejectedSubscription(persisted, candidate, targetsByUrl[url], option);
                RemoveRetiredCopies(persisted, evicted, UrlKey(persisted.App.SubscriptionUrl) == url, journal);
            }
            if (chain != null && rejectedUpdates.ContainsKey(UrlKey(chain.Url)) && persisted.App.SubscriptionPreference == null)
            {
                var (retained, sharedHop) = MatchSelectedChain(chain, persisted.App.Subscriptions);
                if (retained != null && sharedHop && SubscriptionEntry.RowKey(retained) == SubscriptionEntry.RowKey(chain.Target))
                    persisted.App.SubscriptionPreference = new() { FeedId = chain.FeedId, RowKey = SubscriptionEntry.RowKey(retained) };
            }
            ReconcileActiveSubscriptionServer(persisted, activateSubscription: false);
            _storage.SaveSettings(persisted, revision);
        }

        int done = 0;
        int total = targets.Count;
        foreach (var sub in targets)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(new { stage = "refresh_subscription", completed = done, total });
            var url = UrlKey(sub.Url);
            if (fetchedUrls.Add(url))
            {
                // The response belongs to the URL. Cached rows and quota belong to each registration.
                var update = await SubscriptionCacheUpdate.FetchAsync(new() { Id = sub.Id, Url = url }, _logger, ct);
                if (update.RejectedOption is { } rejectedOption)
                {
                    RecordRejectedGenerations(app, url, journal, rejectedOption);
                    rejectedUpdates.Add(url, (update.Candidate, rejectedOption));
                }
                ct.ThrowIfCancellationRequested();
                if (update.Failed)
                {
                    PersistRejections();
                    throw new RouterException(update.RejectedOption switch
                    {
                        null => "subscription_refresh_failed",
                        SubscriptionFetcher.UnsupportedChainOption => "subscription_chain_unsupported",
                        _ => "subscription_server_option_unsupported"
                    });
                }

                if (update.RejectedOption is { } option)
                    previousPools.AddRange(ApplyRejectedSubscription(settings, update.Candidate, targetsByUrl[url], option));
                else
                    foreach (var target in targetsByUrl[url])
                        PublishRefreshedCache(target, update.Candidate);
            }
            done++;
            progress?.Invoke(new { stage = "refresh_subscription", completed = done, total });
        }

        VlessServerEntry? successor = null;
        var sharedSuccessorHop = false;
        if (chain != null)
        {
            (successor, sharedSuccessorHop) = MatchSelectedChain(chain, subs);
            if (successor == null)
            {
                PersistRejections();
                throw new RouterException("subscription_refresh_failed");
            }
        }
        RemoveRetiredCopies(settings, previousPools, fetchedUrls.Contains(UrlKey(app.SubscriptionUrl)), journal);
        if (successor != null && chain is { } selection)
        {
            selection.RebindPin(app, subs, successor);
            if (SubscriptionServerPreference.For(app) is { } pin && pin.RowKey != SubscriptionEntry.RowKey(successor))
            {
                PersistRejections();
                throw new RouterException("subscription_refresh_failed");
            }
            app.ActiveSubscriptionServer = settings.Vless.ActiveServer = successor.Name;
            app.ActiveSubscriptionId = selection.FeedId;
            app.ActiveSubscriptionRow = SubscriptionEntry.RowKey(successor);
            if (sharedSuccessorHop)
                app.SubscriptionPreference ??= new() { FeedId = selection.FeedId, RowKey = app.ActiveSubscriptionRow };
        }
        else ReconcileActiveSubscriptionServer(settings);

        _storage.SaveSettings(settings, revision);
        _logger.Information("[SubscriptionFeature] Refreshed {Count} subscriptions", targets.Count);
    }

    private static string UrlKey(string? url) => url?.Trim() ?? string.Empty;

    private static (VlessServerEntry? Successor, bool SharedHop) MatchSelectedChain(SubscriptionChainSelection chain,
        List<SubscriptionEntry> subscriptions)
    {
        var enabled = subscriptions.Where(feed => feed.Enabled).ToList();
        var selected = enabled.FirstOrDefault(feed => feed.Id == chain.FeedId);
        if (selected?.LastRefreshedAt == null || string.IsNullOrEmpty(chain.Target.DetourVia))
            return (chain.Match(selected, enabled.SelectMany(feed => feed.Servers)), false);

        // Aliases from one refresh can carry the same hop ID. Keep the selected feed's copy
        // and leave conflicting rows from independent caches visible to chain validation.
        var url = UrlKey(selected.Url);
        var ownHops = selected.Servers.Where(row => string.IsNullOrEmpty(row.DetourVia) && !string.IsNullOrEmpty(row.OutboundId))
            .Select(SubscriptionEntry.RowKey).ToHashSet(StringComparer.Ordinal);
        var sharedHops = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<VlessServerEntry>();
        foreach (var feed in enabled)
        {
            var alias = feed != selected && feed.LastRefreshedAt == selected.LastRefreshedAt && UrlKey(feed.Url) == url;
            foreach (var row in feed.Servers)
            {
                if (alias && string.IsNullOrEmpty(row.DetourVia) && !string.IsNullOrEmpty(row.OutboundId) &&
                    ownHops.Contains(SubscriptionEntry.RowKey(row)))
                    sharedHops.Add(row.OutboundId);
                else
                    rows.Add(row);
            }
        }
        var successor = chain.Match(selected, rows);
        return (successor, successor != null && sharedHops.Contains(successor.DetourVia));
    }

    private static void RecordRejectedGenerations(AppConfig app, string url, SubscriptionRejectionJournal journal,
        string rejectedOption)
    {
        var generations = app.Subscriptions.Where(feed => UrlKey(feed.Url) == url).Select(feed => feed.LastRefreshedAt).ToList();
        if (UrlKey(app.SubscriptionUrl) == url && app.SubscriptionServers.Count > 0) generations.Add(null);
        try
        {
            journal.RecordEvictions(url, generations, rejectedOption);
        }
        catch (UnsupportedServerOptionException)
        {
            throw new RouterException("subscription_server_option_unsupported");
        }
    }

    private static List<List<VlessServerEntry>> ApplyRejectedSubscription(AppSettings settings, SubscriptionEntry rejected,
        IEnumerable<SubscriptionEntry> targets, string rejectedOption)
    {
        var app = settings.App;
        if (app.Subscriptions.Count == 0 && UrlKey(app.SubscriptionUrl) == rejected.Url)
            app.Subscriptions.Add(new() { Id = rejected.Id, Name = "Default", Url = app.SubscriptionUrl!, Servers = app.SubscriptionServers });
        var registrations = app.Subscriptions.Where(s => UrlKey(s.Url) == rejected.Url).ToList();
        var targetIds = targets.Select(feed => feed.Id).ToHashSet(StringComparer.Ordinal);
        var legacyPin = VlessSecurityOptions.IsRejection(rejectedOption)
            ? SubscriptionCacheUpdate.CaptureLegacyVlessPin(app, app.Subscriptions, settings.Vless.ActiveServer) : null;
        var evicted = registrations.Select(feed => feed.Servers).ToList();
        foreach (var registration in registrations)
        {
            if (targetIds.Contains(registration.Id))
                PublishRefreshedCache(registration, rejected);
            else
            {
                registration.Servers = registration.Servers.Where(row => row.IsRetiredDnsTunnel()).ToList();
                registration.LastServerCount = 0;
                registration.CacheRejected = true;
            }
        }

        if (legacyPin != null && registrations.Any(feed => feed.Id == legacyPin.FeedId) && legacyPin.Preferred(app) == null)
            app.SubscriptionPreference = legacyPin;
        if (app.SubscriptionPreference == null && ScopedPreference(app) is { } legacy && legacy.Preferred(app) == null)
            app.SubscriptionPreference = legacy;
        return evicted;
    }

    private static void PublishRefreshedCache(SubscriptionEntry registration, SubscriptionEntry candidate)
    {
        registration.Servers = [.. registration.Servers.Where(row => row.IsRetiredDnsTunnel()), .. candidate.Servers];
        registration.LastServerCount = candidate.LastServerCount;
        registration.LastRefreshedAt = candidate.LastRefreshedAt;
        registration.UserInfo = candidate.UserInfo ?? registration.UserInfo;
        registration.CacheRejected = candidate.CacheRejected;
    }

    private static void RemoveRetiredCopies(AppSettings settings, List<List<VlessServerEntry>> previousPools,
        bool refreshedLegacyUrl, SubscriptionRejectionJournal journal)
    {
        var app = settings.App;
        var legacyRows = app.SubscriptionServers;
        var retainedFeeds = app.Subscriptions.Where(feed => feed.Servers.Count > 0 &&
            !journal.IsCacheRevoked(feed.Url, feed.LastRefreshedAt)).ToList();
        var retainedPools = retainedFeeds.Select(feed => feed.Servers).ToList();
        if (refreshedLegacyUrl && legacyRows.Count > 0)
        {
            previousPools.Add(legacyRows);
            var owner = new SubscriptionCacheProjection(retainedFeeds.Where(feed => UrlKey(feed.Url) == UrlKey(app.SubscriptionUrl))
                .Select(feed => feed.Servers));
            app.SubscriptionServers = legacyRows.Where(row => row.IsRetiredDnsTunnel() || owner.OwnsRoute(row, legacyRows)).ToList();
        }
        if (previousPools.All(pool => pool.Count == 0)) return;

        if (!string.IsNullOrEmpty(app.SubscriptionUrl) && !journal.IsCacheRevoked(app.SubscriptionUrl, null))
            retainedPools.Add(app.SubscriptionServers);
        var retained = new SubscriptionCacheProjection(retainedPools);
        var evicted = new SubscriptionCacheProjection(previousPools);
        if (string.IsNullOrEmpty(app.SubscriptionUrl))
            app.SubscriptionServers = legacyRows.Where(row => row.IsRetiredDnsTunnel() || !evicted.MatchesMirror(row, legacyRows) ||
                retained.OwnsRoute(row, legacyRows)).ToList();

        var vless = settings.Vless;
        var scalar = vless.GetLegacyScalarServer();
        var legacyKey = evicted.LegacyMirrorKeys(vless);
        var manualRows = vless.Servers;
        var selected = vless.FindConfiguredActiveServer(manualRows);
        vless.Servers = manualRows.Where(row => row.IsRetiredDnsTunnel() || !evicted.MatchesMirror(row, manualRows, legacyKey) ||
            retained.OwnsRoute(row, manualRows)).ToList();
        var removeScalar = scalar != null && evicted.MatchesMirror(scalar, [], legacyKey) &&
            !retained.OwnsRoute(scalar, []) && !new SubscriptionCacheProjection([vless.Servers]).OwnsRoute(scalar, []);
        if (removeScalar) vless.ClearLegacyScalarServer();
        if (selected != null ? !vless.Servers.Contains(selected) : removeScalar)
        {
            // Legacy subscription selection can still read ActiveServer by name.
            // Reconcile it against the original selection before publishing a manual fallback.
            if (string.Equals(app.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase))
                vless.ActiveServerRow = null;
            else
                ServerFeature.SelectManualFallback(vless);
        }
    }

    private static SubscriptionServerPreference? ScopedPreference(AppConfig app)
    {
        if (!string.Equals(app.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase)) return null;
        if (app.SubscriptionPreference != null) return app.SubscriptionPreference;
        if (string.IsNullOrEmpty(app.ActiveSubscriptionId) || string.IsNullOrEmpty(app.ActiveSubscriptionRow)) return null;
        return new() { FeedId = app.ActiveSubscriptionId, RowKey = app.ActiveSubscriptionRow };
    }

    private static void ReconcileActiveSubscriptionServer(AppSettings settings, bool activateSubscription = true)
    {
        if (VlessServersResolver.HasRetiredSelection(settings)) return;

        if (ScopedPreference(settings.App) is { } preference)
        {
            if (preference.Preferred(settings.App) is { } chosen)
            {
                settings.App.ActiveSubscriptionId = chosen.Feed.Id;
                settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(chosen.Server);
                settings.App.ActiveSubscriptionServer = settings.Vless.ActiveServer = chosen.Server.Name;
            }
            return;
        }

        var subs = settings.App?.Subscriptions ?? new List<SubscriptionEntry>();
        var remainingServers = subs
            .Where(s => s != null && s.Enabled && s.Servers != null)
            .SelectMany(s => s.Servers)
            .Where(VlessServersResolver.IsUsableRow)
            .ToList();

        if (string.Equals(settings.App?.ConfigMode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase))
        {
            if (remainingServers.Count == 0)
            {
                settings.App.ConfigMode = "generated";
                settings.App.ActiveSubscriptionServer = string.Empty;
                settings.Vless ??= new VlessConfig();
                ServerFeature.SelectManualFallback(settings.Vless);
            }
            else
            {
                var match = remainingServers.FirstOrDefault(s =>
                    !string.IsNullOrEmpty(s.Name) &&
                    string.Equals(s.Name, settings.App.ActiveSubscriptionServer, StringComparison.OrdinalIgnoreCase));

                if (match == null)
                {
                    var newActive = remainingServers[0].Name;
                    settings.App.ActiveSubscriptionServer = newActive;
                    settings.Vless ??= new VlessConfig();
                    settings.Vless.ActiveServer = newActive;
                }
                else
                {
                    settings.Vless ??= new VlessConfig();
                    settings.Vless.ActiveServer = match.Name;
                }
            }
        }
        else if (activateSubscription && remainingServers.Count > 0 && !VlessServersResolver.HasActiveManualServer(settings)
                 && !string.Equals(settings.App?.ConfigMode, "custom", StringComparison.OrdinalIgnoreCase))
        {
            // Nothing else to connect with: start using the
            // subscription that just brought servers instead of leaving none selected.
            settings.App!.ConfigMode = "subscribe";
            settings.App.ActiveSubscriptionServer = remainingServers[0].Name;
            settings.Vless ??= new VlessConfig();
            settings.Vless.ActiveServer = remainingServers[0].Name;
        }
        else
        {
            if (!string.IsNullOrEmpty(settings.App?.ActiveSubscriptionServer))
            {
                var match = remainingServers.FirstOrDefault(s =>
                    !string.IsNullOrEmpty(s.Name) &&
                    string.Equals(s.Name, settings.App.ActiveSubscriptionServer, StringComparison.OrdinalIgnoreCase));

                if (match == null)
                {
                    settings.App.ActiveSubscriptionServer = remainingServers.FirstOrDefault()?.Name ?? string.Empty;
                }
            }
        }
    }
}
