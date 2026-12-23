using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Headless.Storage;

namespace VPNRouter.Headless.Features;

public sealed class ServerFeature
{
    private readonly ConfigStorage _storage;
    private readonly ILogger _logger;
    private SingBoxRuntimePolicy? _policy;

    internal Func<VlessServerEntry, string?, string?, CancellationToken, Task<DeepVerifyResult>>? SelectionProbe { get; set; }

    private SingBoxRuntimePolicy? EffectivePolicy => SingBoxRuntimePolicy.Capture(ref _policy);

    public ServerFeature(ConfigStorage storage, ILogger? logger = null)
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
        var retired = VlessServersResolver.HasRetiredSelection(settings);
        var configMode = settings.App?.ConfigMode?.Trim().ToLowerInvariant() ?? "generated";
        var activeServer = configMode == "subscribe"
            ? (settings.App?.ActiveSubscriptionServer ?? string.Empty)
            : (settings.Vless?.ActiveServer ?? string.Empty);

        if (!retired && string.IsNullOrEmpty(activeServer))
        {
            var detached = ConfigStorage.CloneSettings(settings);
            var resolved = VlessServersResolver.Resolve(detached, _logger);
            activeServer = configMode == "subscribe"
                ? (detached.App?.ActiveSubscriptionServer ?? detached.Vless?.ActiveServer ?? string.Empty)
                : (detached.Vless?.ActiveServer ?? string.Empty);
        }

        var pickedFeed = configMode == "subscribe" && settings.App.ActiveSubscriptionId != null
            ? settings.App.Subscriptions.FirstOrDefault(s => s.Enabled && s.Id == settings.App.ActiveSubscriptionId)
            : null;
        var pickedRow = pickedFeed?.FindExactRow(settings.App.ActiveSubscriptionServer, settings.App.ActiveSubscriptionRow);
        var preference = SubscriptionServerPreference.For(settings.App);
        var scoped = preference?.Preferred(settings.App);
        var mapped = BuildUnifiedServerIdMap(settings);
        var exactManual = configMode == "generated" && settings.Vless.ActiveServerRow != null
            ? mapped.FirstOrDefault(row => !row.IsSubscription && settings.Vless.IsExactActiveServer(row.Server)).Id
            : null;
        var total = mapped.Count;

        var items = mapped
            .Skip(offset)
            .Take(limit)
            .Select(tuple =>
            {
                var s = tuple.Server;
                var isSelected = !retired && (preference != null
                    ? scoped is { } choice && tuple.IsSubscription && tuple.SubscriptionId == choice.Feed.Id &&
                        ReferenceEquals(choice.Server, s)
                    : pickedRow != null
                        ? tuple.IsSubscription && tuple.SubscriptionId == pickedFeed!.Id && ReferenceEquals(pickedRow, s)
                        : exactManual != null ? tuple.Id == exactManual
                        : !string.IsNullOrEmpty(activeServer) && string.Equals(activeServer, s.Name, StringComparison.OrdinalIgnoreCase));
                var displayName = string.IsNullOrWhiteSpace(s.Name) ? $"{s.Server}:{s.Port}" : s.Name;

                return new
                {
                    id = tuple.Id,
                    name = displayName,
                    protocol = string.IsNullOrWhiteSpace(s.Protocol) ? "vless" : s.Protocol.ToLowerInvariant(),
                    selected = isSelected,
                    latencyMs = (int?)null,
                    source = tuple.IsSubscription ? "subscription" : "manual",
                    subscriptionId = tuple.SubscriptionId,
                    removable = tuple.Removable
                };
            })
            .ToList();

        return new { items, total };
    }

    public void Import(JsonElement parameters)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        RouterBackend.EnsureAllowedProperties(parameters, "revision", "text");

        if (!parameters.TryGetProperty("revision", out var revProp) || revProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing revision parameter");

        if (!parameters.TryGetProperty("text", out var textProp) || textProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing text parameter");

        var revision = revProp.GetString()!;
        var text = textProp.GetString()!;

        if (text.Length > 256 * 1024)
            throw new RouterException("invalid_argument", "Import text exceeds maximum allowed size (256 KiB)");

        _storage.ValidateRevision(revision);

        List<VlessServerEntry> parsedServers;
        if (ServerUriParser.IsWireGuardConf(text))
        {
            try
            {
                var wgServer = ServerUriParser.ParseWireGuardConf(text);
                parsedServers = new List<VlessServerEntry> { wgServer };
            }
            catch (FormatException)
            {
                throw new RouterException("invalid_argument", "Invalid WireGuard configuration");
            }
        }
        else
        {
            parsedServers = ServerUriParser.ParseMultiple(text);
        }

        if (parsedServers.Count == 0)
        {
            if (text.Split('\n').Any(line => ServerUriParser.IsRetiredDnsTunnelUri(line.TrimStart())))
                throw new RouterException("retired_transport");
            throw new RouterException("invalid_argument", "No valid server configurations found in input");
        }

        var settings = _storage.GetSettings();
        settings.Vless ??= new VlessConfig();
        settings.Vless.Servers ??= new List<VlessServerEntry>();

        foreach (var s in parsedServers)
        {
            if (string.IsNullOrWhiteSpace(s.Name))
            {
                s.Name = $"{s.Server}:{s.Port}";
            }
            settings.Vless.Servers.Add(s);
        }

        if (string.IsNullOrWhiteSpace(settings.Vless.ActiveServer) && settings.Vless.Servers.Count > 0)
        {
            settings.Vless.ActiveServer = settings.Vless.Servers[0].Name;
        }

        _storage.SaveSettings(settings, revision);
        _logger.Information("[ServerFeature] Imported {Count} servers", parsedServers.Count);
    }

    public void Select(JsonElement parameters)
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
        var mapped = BuildUnifiedServerIdMap(settings);
        var match = mapped.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));

        if (match.Server == null)
            throw new RouterException("not_found", "Server not found");

        SetSelectedServer(settings, match.Server, match.IsSubscription, match.SubscriptionId);
        _storage.SaveSettings(settings, revision);
        _logger.Information("[ServerFeature] Selected server (mode: {Mode})", settings.App.ConfigMode);
    }

    private static void SetSelectedServer(AppSettings settings, VlessServerEntry server, bool isSubscription, string? subscriptionId)
    {
        settings.Vless ??= new VlessConfig();
        settings.App.SubscriptionPreference = null;

        if (isSubscription)
        {
            settings.Vless.ActiveServerRow = null;
            settings.App.ConfigMode = "subscribe";
            settings.App.ActiveSubscriptionId = subscriptionId;
            settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(server);
            settings.App.ActiveSubscriptionServer = settings.Vless.ActiveServer = server.Name;
        }
        else
        {
            settings.App.ConfigMode = "generated";
            settings.App.ActiveSubscriptionId = null;
            settings.App.ActiveSubscriptionRow = null;
            settings.App.ActiveSubscriptionServer = string.Empty;
            settings.Vless.ActiveServer = server.Name;
            settings.Vless.ActiveServerRow = SubscriptionEntry.RowKey(server);
            settings.Vless.AutoSelectBestServer = false;
        }
    }

    private static bool IsCurrent(SubscriptionRejectionJournal journal, SubscriptionEntry feed)
    {
        if (!feed.Enabled || feed.CacheRejected || string.IsNullOrWhiteSpace(feed.Id) || string.IsNullOrWhiteSpace(feed.Url))
            return false;
        try { return !journal.IsCacheRevoked(feed.Url, feed.LastRefreshedAt); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static bool AllowsSelection(AppSettings settings) =>
        !SuperStrictPolicy.IsEnabled(settings) &&
        !string.Equals(settings.App.ConfigMode?.Trim(), "custom", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(SubscriptionEntry Feed, VlessServerEntry Row)> Eligible(
        AppSettings settings, SubscriptionRejectionJournal journal) =>
        (settings.App.Subscriptions ?? []).Where(feed => feed?.Servers != null && IsCurrent(journal, feed))
            .SelectMany(feed => feed.Servers.Where(row => VlessServersResolver.IsUsableRow(row) &&
                SubscriptionServerPreference.CanAutoSelect(row)).Select(row => (feed, row)));

    internal bool HasCandidates(AppSettings settings) =>
        AllowsSelection(settings) && Eligible(settings, new SubscriptionRejectionJournal(_storage.ConfigPath)).Any();

    internal async Task<AppSettings[]> FindVerifiedAsync(AppSettings settings, bool connected, bool quick, bool automatic, CancellationToken ct)
    {
        using var scope = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        if (!AllowsSelection(settings)) throw new RouterException("unsupported");
        var journal = new SubscriptionRejectionJournal(_storage.ConfigPath);
        var candidates = Eligible(settings, journal)
            .DistinctBy(pair => (pair.Feed.Id, SubscriptionEntry.RowKey(pair.Row)))
            .ToList();
        if (candidates.Count == 0)
            throw new RouterException("no_verified_server", "No eligible subscription servers");

        const int concurrency = 2;
        var probe = SelectionProbe;
        var uplink = connected && probe == null
            ? NetworkInterfaceDetector.GetInternetInterfaceName(settings.Tun.InterfaceName, _logger)
            : null;
        if (connected && probe == null && uplink == null)
            throw new RouterException("unavailable", "Could not identify the active network interface");
        if (probe == null)
        {
            var verifier = new VlessDeepVerifier(_logger) { MaxConcurrency = concurrency };
            if (!verifier.IsAvailable)
                throw new RouterException("unavailable", "VPN runtime is unavailable");
            probe = verifier.VerifyForSelectionAsync;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(20));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        var results = new DeepVerifyResult?[candidates.Count];
        var verified = 0;
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, candidates.Count), new ParallelOptions
            {
                MaxDegreeOfParallelism = concurrency,
                CancellationToken = deadline.Token
            }, async (index, token) =>
            {
                var (feed, row) = candidates[index];
                if (!IsCurrent(journal, feed)) return;
                var result = results[index] = await probe(row, settings.Dns.LocalDns, uplink, token);
                if (!quick || !result.Ok || result.HttpLatencyMs <= 0) return;
                // Home needs a working route quickly. Give a second candidate a short
                // window to finish, without prolonging the overall verification budget.
                if (Interlocked.Increment(ref verified) == 1)
                    deadline.CancelAfter(TimeSpan.FromMilliseconds(1500));
                else
                    deadline.Cancel();
            });
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }

        ct.ThrowIfCancellationRequested();
        if (uplink != null && uplink != NetworkInterfaceDetector.GetInternetInterfaceName(settings.Tun.InterfaceName, _logger))
            throw new RouterException("conflict", "The network changed during server verification");

        var winners = Enumerable.Range(0, candidates.Count)
            .Where(index => results[index] is { Ok: true, HttpLatencyMs: > 0 } && IsCurrent(journal, candidates[index].Feed))
            .OrderBy(index => results[index]!.HttpLatencyMs)
            .Take(quick && !connected ? 2 : 1)
            .Select(index =>
            {
                var candidate = ConfigStorage.CloneSettings(settings);
                var (feed, row) = candidates[index];
                SetSelectedServer(candidate, row, isSubscription: true, subscriptionId: feed.Id);
                candidate.App.SubscriptionPreference = new SubscriptionServerPreference
                {
                    Automatic = automatic,
                    FeedId = feed.Id,
                    RowKey = candidate.App.ActiveSubscriptionRow
                };
                candidate.Vless.AutoSelectBestServer = false;
                return candidate;
            }).ToArray();
        if (winners.Length == 0) throw new RouterException("no_verified_server");
        return winners;
    }

    internal string SaveSelection(AppSettings candidate, string revision, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var journal = new SubscriptionRejectionJournal(_storage.ConfigPath);
        using var publication = journal.EnterSpawnOrder();
        if (candidate.App.SubscriptionPreference?.Preferred(candidate.App) is not { } choice ||
            !IsCurrent(journal, choice.Feed))
            throw new RouterException("no_verified_server");
        return _storage.SaveSettingsAndGetRevision(candidate, revision, ct);
    }

    // Use the same publication lock and revision checks as an explicit selection.
    // GetSettingsAtRevision returns a detached copy. Retry unrelated concurrent edits.
    internal bool SaveAutomaticExit(AutomaticExitSelection change)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        var previous = change.Previous;
        if (previous?.IsAutomatic() != true ||
            string.IsNullOrEmpty(change.FeedId) || string.IsNullOrEmpty(change.RowKey))
            return false;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var revision = _storage.CurrentRevision;
                var current = _storage.GetSettingsAtRevision(revision);
                if (!AllowsSelection(current) || SubscriptionServerPreference.For(current.App) != previous)
                    return false;
                var next = previous with { FeedId = change.FeedId, RowKey = change.RowKey };
                if (next.Preferred(current.App) is not { } target ||
                    target.Feed.Id != change.FeedId || SubscriptionEntry.RowKey(target.Server) != change.RowKey ||
                    !VlessServersResolver.IsUsableRow(target.Server))
                    return false;
                SetSelectedServer(current, target.Server, isSubscription: true, subscriptionId: target.Feed.Id);
                current.App.SubscriptionPreference = next;
                current.Vless.AutoSelectBestServer = false;
                SaveSelection(current, revision, CancellationToken.None);
                return true;
            }
            catch (RouterException ex) when (ex.Code == "conflict") { }
            catch (RouterException ex) when (ex.Code == "no_verified_server") { return false; }
        }
        _logger.Warning("[ServerFeature] Automatic replacement persistence conflicted");
        return false;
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
        var match = BuildUnifiedServerIdMap(settings).FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));
        if (match.Server == null)
            throw new RouterException("not_found", "Server not found");
        if (!match.Removable)
            throw new RouterException("not_removable");
        var server = match.Server;

        var wasActive = ReferenceEquals(settings.Vless.FindConfiguredActiveServer(settings.Vless.Servers), server);
        settings.Vless!.Servers.Remove(server);

        if (wasActive)
            SelectManualFallback(settings.Vless);

        _storage.SaveSettings(settings, revision);
        _logger.Information("[ServerFeature] Removed server {Name}", server.Name);
    }

    public async Task<object> TestAsync(JsonElement parameters, CancellationToken ct)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        RouterBackend.EnsureAllowedProperties(parameters, "id");

        if (!parameters.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing id parameter");

        var id = idProp.GetString()!;
        var settings = _storage.GetSettings();
        var mapped = BuildUnifiedServerIdMap(settings);
        var match = mapped.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));

        if (match.Server == null)
            throw new RouterException("not_found", "Server not found");

        ct.ThrowIfCancellationRequested();
        var server = match.Server;
        if (!string.IsNullOrEmpty(server.DetourVia) || server.IsTurnRelay || server.Dnstt != null ||
            string.Equals(server.Protocol, "dnstt", StringComparison.OrdinalIgnoreCase))
            return new { id, reachable = false, latencyMs = (int?)null, requiresTunnel = true };

        var probe = await TcpTlsProbe.ProbeServerAsync(server, ct);
        var reachable = probe.Status is ServerProbeStatus.Ok
                                      or ServerProbeStatus.Slow
                                      or ServerProbeStatus.Implausible;

        return new
        {
            id,
            reachable,
            // A silent UDP port (Hysteria2, TUIC) reports the probe timeout, not a latency.
            latencyMs = reachable && probe.IsVerified ? (int?)probe.LatencyMs : null
        };
    }

    public async Task<object> VerifyAsync(JsonElement parameters, Action<object>? progress, CancellationToken ct)
    {
        using var _ = SingBoxRuntimePolicy.EnterScope(EffectivePolicy);
        RouterBackend.EnsureAllowedProperties(parameters, "id");

        if (!parameters.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.String)
            throw new RouterException("invalid_argument", "Missing id parameter");

        var id = idProp.GetString()!;
        var settings = _storage.GetSettings();
        var mapped = BuildUnifiedServerIdMap(settings);
        var match = mapped.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));

        if (match.Server == null)
            throw new RouterException("not_found", "Server not found");

        var server = match.Server;
        // This verifier has no server pool and cannot resolve an upstream detour.
        // Do not silently verify the target over a direct connection instead.
        if (!string.IsNullOrEmpty(server.DetourVia) || server.IsTurnRelay)
            return new { id, ok = false, latencyMs = (int?)null, error = "UnsupportedByVerifier" };

        progress?.Invoke(new { id, stage = "verify_start", completed = 0, total = 1 });

        var verifier = new VlessDeepVerifier(_logger);
        var result = await verifier.VerifyAsync(server, measureBandwidth: false, ct);

        progress?.Invoke(new { id, stage = "verify_complete", completed = 1, total = 1 });

        string? safeError = null;
        if (!result.Ok)
        {
            if (EffectivePolicy != null && (!EffectivePolicy.IsAvailable || result.FailurePhase == DeepVerifyFailurePhase.LocalSpawn))
            {
                safeError = "unavailable";
            }
            else
            {
                safeError = result.FailurePhase != DeepVerifyFailurePhase.None
                    ? result.FailurePhase.ToString()
                    : "Verification failed";
            }
        }

        return new
        {
            id,
            ok = result.Ok,
            latencyMs = result.Ok ? (int?)result.HttpLatencyMs : null,
            error = safeError
        };
    }

    internal static void SelectManualFallback(VlessConfig config)
    {
        var manual = config.Servers ?? [];
        var fallback = manual.FirstOrDefault(row => VlessServersResolver.IsUsableRow(row) && !row.IsTurnRelay);
        config.ActiveServer = fallback?.Name ?? string.Empty;
        config.ActiveServerRow = fallback != null && manual.Any(row => row?.IsRetiredDnsTunnel() == true &&
            string.Equals(row.Name, fallback.Name, StringComparison.OrdinalIgnoreCase))
            ? SubscriptionEntry.RowKey(fallback) : null;
    }

    private static List<(VlessServerEntry Server, bool IsSubscription, string? SubscriptionId, bool Removable)> GetUnifiedServersWithSource(AppSettings settings)
    {
        var result = new List<(VlessServerEntry Server, bool IsSubscription, string? SubscriptionId, bool Removable)>();
        if (settings.Vless?.Servers is { Count: > 0 })
        {
            foreach (var s in settings.Vless.Servers)
            {
                if (VlessServersResolver.IsUsableRow(s))
                    result.Add((s, false, null, true));
            }
        }
        else if (settings.Vless != null)
        {
            foreach (var s in settings.Vless.GetEffectiveServers())
            {
                if (VlessServersResolver.IsUsableRow(s))
                    result.Add((s, false, null, false));
            }
        }

        if (settings.App?.Subscriptions != null)
        {
            foreach (var sub in settings.App.Subscriptions.Where(s => s != null && s.Enabled && s.Servers != null))
            {
                foreach (var server in sub.Servers.Where(VlessServersResolver.IsUsableRow))
                    result.Add((server, true, sub.Id, false));
            }
        }

        return result;
    }

    private static List<(string Id, VlessServerEntry Server, bool IsSubscription, string? SubscriptionId, bool Removable)> BuildUnifiedServerIdMap(AppSettings settings)
    {
        var unified = GetUnifiedServersWithSource(settings);
        var result = new List<(string Id, VlessServerEntry Server, bool IsSubscription, string? SubscriptionId, bool Removable)>(unified.Count);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < unified.Count; i++)
        {
            var (s, isSub, subscriptionId, removable) = unified[i];
            if (s == null) continue;
            var key = $"{s.Protocol ?? "vless"}|{s.Name}|{s.Server}|{s.Port}|{s.Uuid}";
            counts.TryGetValue(key, out var count);
            counts[key] = count + 1;

            var raw = $"{key}|{count}";
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
            var id = "srv_" + Convert.ToHexStringLower(hash)[..16];
            result.Add((id, s, isSub, subscriptionId, removable));
        }

        return result;
    }

}
