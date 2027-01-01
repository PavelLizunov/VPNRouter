using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

internal static class AndroidSubscriptionRefresh
{
    internal const string Subscriptions = "subscriptions_json";
    internal const string StandaloneServers = "servers_json";
    internal const string SelectedName = "selected_server_name";
    internal const string SubscriptionUrl = "subscription_url";
    internal const string PendingInputId = "pending_subscription_input_id";
    internal const string SelectedFeedId = "selected_subscription_id";
    internal const string SelectedFeedRow = "selected_subscription_row";
    internal const string FeedSelection = "subscription_selection_mode";
    private const string DefaultSelection = "default";
    private const string ManualSelection = "manual";
    private const string AutomaticSelection = "auto";
    internal const string ManualUri = "vless_uri";
    internal const string ConfigMode = "config_mode";
    private const string ResolvedCommand = "vpn_resolved_server_command";
    private const string ResolvedSource = "vpn_resolved_feed_source";
    private const string DnsttRowPrefix = "dnstt:";
    private const string ResolvedRoute = "vpn_resolved_feed_route";
    internal const string PreparedCommand = "vpn_prepared_config_command";
    internal const string PreparedSources = "vpn_prepared_config_sources";
    internal const string LastGoodSources = "last_good_config_sources";
    internal const string LastGoodRevision = "last_good_config_revision";
    internal const string UiCommand = "vpn_ui_command";
    internal const string CustomJson = "custom_config_json";
    internal const string CustomName = "custom_config_name";
    internal const string SupersededSelection = "vpn_superseded_selection";
    internal const string LegacyManualOwner = "subscription_manual_owner_hash";
    internal const string ImportRevision = "subscription_import_revision";
    internal const string LastGoodConfig = "last_good_config_json";
    internal const string LastGoodSource = "last_good_config_source";
    internal const string RestoreSourceExtra = "restore_source";

    private static readonly string[] RestoreInputKeys =
    [
        ConfigMode, CustomJson, ManualUri, SubscriptionUrl, Subscriptions, StandaloneServers,
        SelectedName, SelectedFeedId, SelectedFeedRow, LegacyManualOwner,
    ];

    private static readonly string[] RestoreCacheKeys =
    [
        LastGoodConfig, LastGoodSource, LastGoodSources, LastGoodRevision,
        "last_good_probe_managed_dnstt", "last_good_missing_geo", "last_good_per_app_mode",
        "last_good_per_app_packages_lines", "last_good_per_app_source_prefs",
        "last_good_dns_tunnel_domain", "last_good_dns_tunnel_resolvers_lines", "last_good_dns_tunnel_cert",
        "last_good_dns_tunnel_port", "last_good_dns_tunnel_use_system_resolver",
    ];

    internal static List<SubscriptionEntry> NormalizeSubscriptions(IEnumerable<SubscriptionEntry?>? entries)
    {
        var feeds = entries?.OfType<SubscriptionEntry>().ToList() ?? [];
        foreach (var feed in feeds)
        {
            if (feed.Servers == null || IsManualServerList(feed)) continue;
            int count = feed.Servers.Count;
            DualStackRoutes.Fold(feed.Servers);
            if (count != feed.Servers.Count) feed.LastServerCount = feed.Servers.Count;
        }
        return feeds;
    }

    internal static bool IsManualServerList(SubscriptionEntry? sub) =>
        sub != null && string.IsNullOrEmpty(sub.Url) &&
        string.Equals(sub.Name, "Manual", StringComparison.OrdinalIgnoreCase);

    // The row already offers a single refresh. Never refresh the previous
    // address under an editor or mistake a manual group for a provider.
    internal static SubscriptionEntry[] BulkRefreshTargets(IEnumerable<SubscriptionEntry> feeds, bool editing)
    {
        if (editing) return [];
        var targets = feeds.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url)).ToArray();
        return targets.Length > 1 ? targets : [];
    }

    internal static void CommitUserEdit(IReadOnlyDictionary<string, string?> changes, Func<string, string?> read,
        Action<IReadOnlyDictionary<string, string?>> commit, Action<IReadOnlyDictionary<string, string?>> restore)
    {
        var previous = changes.Keys.ToDictionary(key => key, read, StringComparer.Ordinal);
        try { commit(changes); }
        catch
        {
            restore(previous);
            throw;
        }
    }

    internal static string? PruneLegacyCopies(Func<string, string?> read, JsonSerializerOptions options)
    {
        var feeds = read(Subscriptions);
        if (string.IsNullOrWhiteSpace(feeds) || string.IsNullOrWhiteSpace(read(StandaloneServers))) return null;
        var standalone = ReadStandalone(read, options);
        var selected = read(SelectedName);
        // Match the complete stored row, including alternate addresses. Do not detach
        // hops from their targets or remove a manually selected standalone copy.
        string Identity(VlessServerEntry row) => JsonSerializer.Serialize(row, options);
        var copies = (JsonSerializer.Deserialize<List<SubscriptionEntry>>(feeds, options) ?? [])
            .Where(feed => feed != null && IsSubscriptionUrl(feed.Url))
            .SelectMany(feed => feed.Servers ?? [])
            .Where(row => row != null).Select(Identity).ToHashSet(StringComparer.Ordinal);
        int removed = standalone.RemoveAll(row => row != null && !row.UseAsSingleOutbound &&
            string.IsNullOrEmpty(row.DetourVia) && string.IsNullOrEmpty(row.OutboundId) &&
            !string.Equals(selected, row.Name, StringComparison.OrdinalIgnoreCase) && copies.Contains(Identity(row)));
        return removed == 0 ? null : JsonSerializer.Serialize(standalone, options);
    }

    internal static bool IsSubscriptionUrl(string? url) => SubscriptionHost(url) is not null;

    internal static string? SubscriptionHost(string? url) =>
        !string.IsNullOrWhiteSpace(url) && !url.Any(char.IsWhiteSpace) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Length != 0
            ? uri.Host : null;

    // Only the explicit first-entry draft may reappear in the editor. It is
    // never an active source and has no authority to start a tunnel on its own.
    internal static string? RetryInput(string? id, List<SubscriptionEntry> feeds) =>
        string.IsNullOrEmpty(id) ? null :
        feeds.Find(feed => feed is { Enabled: false, CacheRejected: false } &&
            feed.Id == id && IsSubscriptionUrl(feed.Url))?.Url;

    private static Dictionary<string, string?> SelectionReset()
    {
        var changes = new Dictionary<string, string?>
        {
            [ConfigMode] = null, [CustomJson] = null, [CustomName] = null,
            [ManualUri] = null, [SubscriptionUrl] = null,
            [PendingInputId] = null,
            [StandaloneServers] = null, [LegacyManualOwner] = null, [SelectedName] = null,
            [SelectedFeedId] = null, [SelectedFeedRow] = null, [FeedSelection] = null,
            [UiCommand] = null, [SupersededSelection] = null,
            [ResolvedCommand] = null, [ResolvedSource] = null, [ResolvedRoute] = null,
            [PreparedCommand] = null, [PreparedSources] = null,
            [ImportRevision] = Guid.NewGuid().ToString("N"),
        };
        ClearRestoreCache(changes);
        return changes;
    }

    private static void ClearRestoreCache(Dictionary<string, string?> changes)
    {
        foreach (var key in RestoreCacheKeys) changes[key] = null;
    }

    internal static IReadOnlyDictionary<string, string?> InvalidateRestore(
        IReadOnlyDictionary<string, string?> changes, Func<string, string?> read,
        bool autoSelect, bool autoSelectChanged, JsonSerializerOptions options)
    {
        if (string.IsNullOrEmpty(read(LastGoodConfig)) || changes.ContainsKey(LastGoodConfig) ||
            (!autoSelectChanged && !RestoreInputKeys.Any(changes.ContainsKey))) return changes;

        string? Projected(string key) => changes.TryGetValue(key, out var value) ? value : read(key);
        if (CanRestore(Projected, autoSelect, options)) return changes;

        var invalidated = new Dictionary<string, string?>(changes);
        ClearRestoreCache(invalidated);
        return invalidated;
    }

    internal static bool CanRestore(Func<string, string?> read, bool autoSelect, JsonSerializerOptions options) =>
        !string.IsNullOrEmpty(read(LastGoodConfig)) && read(LastGoodSource) is { Length: > 0 } source &&
        source == CurrentRestoreSource(read, autoSelect, options);

    internal sealed class RetiredTransportException()
        : NotSupportedException("The selected Slipstream transport has been retired.") { }

    internal static bool IsRetiredUri(string? uri) =>
        uri != null && ServerUriParser.IsRetiredDnsTunnelUri(uri.TrimStart());

    internal static bool IsRetiredRow(VlessServerEntry row) => row.IsRetiredDnsTunnel();

    private static bool IsSupportedExit(VlessServerEntry? row) => row is { IsTurnRelay: false } && !IsRetiredRow(row);

    private static readonly Dictionary<string, Task> PendingRefreshes = new(StringComparer.Ordinal);

    internal static async Task<int> RefreshAsync(SubscriptionEntry entry, string? importRevision,
        Action<SubscriptionEntry, bool, string?> persist, Func<SubscriptionEntry, DateTimeOffset?>? latest = null)
    {
        // Keep the request tied to the URL it actually fetched if the user edits the feed while waiting.
        var candidate = new SubscriptionEntry { Id = entry.Id, Url = entry.Url };
        // QR and page refresh can overlap. Commit each response before fetching the same source again.
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (PendingRefreshes)
        {
            previous = PendingRefreshes.GetValueOrDefault(candidate.Url, Task.CompletedTask);
            PendingRefreshes[candidate.Url] = finished.Task;
        }
        try
        {
            await previous;
            candidate.LastRefreshedAt = latest?.Invoke(candidate) ?? entry.LastRefreshedAt;
            return await FetchAndSaveAsync(candidate, (result, rejected) => persist(result, rejected, importRevision));
        }
        finally
        {
            lock (PendingRefreshes)
            {
                if (PendingRefreshes[candidate.Url] == finished.Task) PendingRefreshes.Remove(candidate.Url);
                finished.SetResult();
            }
        }
    }

    private static async Task<int> FetchAndSaveAsync(SubscriptionEntry candidate, Action<SubscriptionEntry, bool> persist)
    {
        ProviderAutoHints.Snapshot? hints = null;
        var (count, option) = await Task.Run(() =>
            SubscriptionFetcher.RefreshEntryWithRejectionAsync(candidate, logger: null, CancellationToken.None,
                snapshot => hints = snapshot));
        if (count > 0 || option != null)
        {
            persist(candidate, option != null);
            ProviderAutoHints.Shared.Publish(hints);
        }
        if (count == 0 && option != null) throw SubscriptionFetcher.CreateRejection(option);
        return count;
    }

    // The caller holds the preference transaction through read, selection check and commit.
    internal static bool Save(SubscriptionEntry refreshed, bool rejected, string? selectingCommand,
        Func<string, string?> read, Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options,
        string? importRevision, bool legacyPin = false, bool selectionWithdrawn = false)
    {
        if (read(ImportRevision) != importRevision)
            throw new InvalidOperationException("Subscription changed during refresh.");
        var json = read(Subscriptions);
        List<SubscriptionEntry> subscriptions;
        if (string.IsNullOrWhiteSpace(json) && read(SubscriptionUrl) == refreshed.Url)
        {
            // The old single-feed format kept its cache in servers_json and had no persistent ID.
            subscriptions = [new SubscriptionEntry
            {
                Id = refreshed.Id, Name = "Default", Url = refreshed.Url,
                Servers = ReadStandalone(read, options)
            }];
        }
        else
        {
            subscriptions = ReadSubscriptions(json, options);
        }

        var affected = subscriptions.Where(s => AppliesTo(s, refreshed, rejected)).ToList();
        if (affected.Count == 0) throw new InvalidOperationException("Subscription changed during refresh.");
        bool superseded = selectingCommand != null && (selectionWithdrawn || !IsCurrentSelection(selectingCommand, read));
        var retainedUri = ReadRetainedManualUri(read);
        bool retiredManual = IsRetiredUri(retainedUri);
        var retiredPin = ReadMode(read) == "subscribe" && retainedUri == null
            ? FindRetiredFeedSelection(subscriptions, read) : null;
        if (selectingCommand != null && !superseded &&
            ((retiredPin?.Feed is { } owner && owner.Url == refreshed.Url) ||
             (retiredManual && read(SubscriptionUrl) == refreshed.Url)))
            throw new RetiredTransportException();

        // Only a command which already resolved this selection can have the old row in flight.
        // An unrelated refresh must leave a newer command still awaiting its own feed untouched.
        var resolved = read(ResolvedCommand);
        var prepared = IsPendingConnect(resolved, read);
        var resolvedFeed = prepared ? read(ResolvedSource) : null;
        var retained = prepared && resolvedFeed == null ? ReadRetainedManual(read) : null;
        var oldRows = affected.SelectMany(s => s.Servers ?? []).Where(row => row != null).ToList();
        var previousRows = affected[0].Servers ?? [];
        var migrated = retiredPin == null && !retiredManual && selectingCommand == null &&
            (legacyPin || rejected) && read(FeedSelection) == null &&
            (read(SelectedFeedRow) != null || !string.IsNullOrEmpty(read(SelectedName))) &&
            ReadMode(read) == "subscribe" && ReadRetainedManual(read) == null &&
            FindFeedRow(subscriptions, read) is { } legacy && affected.Contains(legacy.Feed) ? legacy : null;
        foreach (var current in affected) CopyCache(refreshed, current);
        // A refreshed feed no longer supplies the old transport. Keep the saved row so its
        // pin stays identifiable on the next launch, even when a supported row has the same name.
        if (retiredPin != null && affected.Contains(retiredPin.Feed) &&
            !retiredPin.Feed.Servers.Any(row => row != null && RowIdentity(row) == RowIdentity(retiredPin.Row)))
            retiredPin.Feed.Servers.Add(retiredPin.Row);

        var updates = new Dictionary<string, string?>();
        if (migrated != null)
        {
            BindFeed(updates, migrated.Feed, migrated.Row);
            updates[FeedSelection] = ManualSelection;
        }
        // Keep the migrated identity so the pin cannot rebind, but let cleanup clear a removed display name.
        RemoveSupersededCopies(refreshed.Url, oldRows, subscriptions, read, options, updates,
            preserveSelection: retiredManual || (superseded && !rejected), rejected: rejected);
        bool selected = selectingCommand != null && !superseded && (!rejected || refreshed.Servers.Any(IsSupportedExit));
        if (selected)
        {
            affected[0].Enabled = true;
            SelectFeedRow(updates, affected[0], refreshed.Servers.FirstOrDefault(IsSupportedExit));
        }
        else if (retiredPin != null && read(SelectedFeedRow) == null)
        {
            // The refreshed cache can introduce a name collision in another feed. Bind the
            // pre-refresh owner together with the cache so the old URL cannot redirect the pin.
            BindFeed(updates, retiredPin.Feed, retiredPin.Row);
            if (read(LegacyManualOwner) is { } legacyOwner && read(ManualUri) is { } legacyUri &&
                legacyOwner == ManualOwner(retiredPin.Feed.Url, legacyUri))
                updates[LegacyManualOwner] = null; // The corrected URL must not reactivate an old manual owner.
        }
        else if (retiredPin == null && !retiredManual && !rejected && !superseded && ReadMode(read) == "subscribe" &&
            (migrated != null || (read(SelectedFeedId) == refreshed.Id && read(SubscriptionUrl) == refreshed.Url)) &&
            ReadRetainedManual(read) == null)
        {
            var identity = migrated == null ? read(SelectedFeedRow) : RowIdentity(migrated.Row);
            if (!refreshed.Servers.Any(row => RowIdentity(row) == identity))
            {
                var previous = identity == null ? null : previousRows.Find(row => row != null && (RowIdentity(row) == identity ||
                    DualStackRoutes.MatchesAlternate(row, identity, null)));
                var route = previous == null ? null : SubscriptionEntry.RouteKey(previous.OriginalRoute(), previousRows);
                var equivalent = previous is not null && (previous.Dnstt != null || previous.IsNativeTransport)
                    ? new SubscriptionChainSelection(affected[0].Id, affected[0].Url, previous, route)
                        .Match(affected[0], refreshed.Servers)
                    : route == null ? null : refreshed.Servers.FirstOrDefault(row => SubscriptionEntry.RouteKey(row.OriginalRoute(), refreshed.Servers) == route);
                if (equivalent != null)
                    BindFeed(updates, affected[0], equivalent);
                else if (migrated == null && read(FeedSelection) is not (ManualSelection or AutomaticSelection) &&
                    identity?.StartsWith(DnsttRowPrefix, StringComparison.Ordinal) != true &&
                    previous?.IsNativeTransport != true && string.IsNullOrEmpty(previous?.DetourVia))
                {
                    var name = read(SelectedName);
                    var matches = refreshed.Servers.Where(row => IsSupportedExit(row) &&
                        string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                    if (matches.Count <= 1)
                        BindFeed(updates, affected[0], matches.FirstOrDefault() ??
                            refreshed.Servers.FirstOrDefault(IsSupportedExit));
                }
            }
        }

        var resolvedRoute = resolvedFeed != null ? read(ResolvedRoute) : null;
        if ((resolvedRoute != null && affected.Any(feed => SourceIdentity(feed.Id, feed.Url) == resolvedFeed) &&
             !refreshed.Servers.Any(row => SubscriptionEntry.RouteKey(row, refreshed.Servers) == resolvedRoute)) ||
            (retained != null && updates.ContainsKey(ManualUri) && read(SubscriptionUrl) == refreshed.Url))
            updates[SupersededSelection] = resolved;
        if (rejected)
        {
            if (read(PendingInputId) is { } pending && affected.Any(feed => feed.Id == pending))
                updates[PendingInputId] = null;
            var prefix = CacheSource(refreshed.Url) + ":";
            var allowed = new Lazy<HashSet<string>>(() => CacheRoutes(refreshed.Servers));
            bool Revokes(string sources) => sources.Split('\n').Any(source => source.StartsWith(prefix, StringComparison.Ordinal) &&
                !allowed.Value.Contains(source[prefix.Length..]));

            var command = read(PreparedCommand);
            if (IsPendingConnect(command, read) && read(PreparedSources) is { } preparedSources && Revokes(preparedSources))
                updates[SupersededSelection] = command;
            if (read(LastGoodConfig) != null && (read(LastGoodSources) is not { } lastGoodSources || Revokes(lastGoodSources)))
            {
                // An older snapshot has no proof of ownership. Rebuild it on the next successful Connect.
                ClearRestoreCache(updates);
            }
        }
        updates[Subscriptions] = JsonSerializer.Serialize(subscriptions, options);
        commit(updates);
        return selected;
    }

    internal static bool SaveSingleServer(VlessServerEntry server, string uri, string command,
        Func<string, string?> read, Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options)
    {
        if (!IsCurrentSelection(command, read)) return false;
        if (IsRetiredUri(uri) || IsRetiredRow(server)) throw new RetiredTransportException();
        var servers = ReadStandalone(read, options);
        var updates = new Dictionary<string, string?>();
        // Removing the old scalar URL must not sever its ownership of legacy cached rows.
        PreserveLegacyFeed(updates, read, servers, options);
        // Earlier clients kept a duplicate of the superseded scalar in the standalone list.
        // Its digest still identifies it until this transaction changes the active selection.
        RemoveRetainedManualCopy(servers, ReadRetainedManual(read), options);
        SelectManualRow(updates, servers, server, uri, options);
        commit(updates);
        return true;
    }

    // Pasted hop + target pairs arrive as separate share links. Keep both rows so
    // the target's opaque detour id resolves, and select the target (never the hop).
    internal static bool SaveServerLinks(IReadOnlyList<VlessServerEntry> entries, string targetUri, string command,
        Func<string, string?> read, Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options)
    {
        if (!IsCurrentSelection(command, read)) return false;
        if (entries.Count == 0) return false;
        if (IsRetiredUri(targetUri) || entries.Any(IsRetiredRow)) throw new RetiredTransportException();

        var servers = ReadStandalone(read, options);
        var updates = new Dictionary<string, string?>();
        PreserveLegacyFeed(updates, read, servers, options);
        RemoveRetainedManualCopy(servers, ReadRetainedManual(read), options);

        foreach (var entry in entries.Take(entries.Count - 1))
        {
            if (entry.IsTurnRelay)
            {
                var matches = servers.Where(row =>
                    string.Equals(row.OutboundId, entry.OutboundId, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (matches.Length > 1 || matches.Length == 1 &&
                    (!matches[0].IsTurnRelay || SubscriptionEntry.OutboundKey(matches[0]) != SubscriptionEntry.OutboundKey(entry)))
                    return false;
                if (matches.Length == 1) continue;
            }
            AddStandaloneRow(servers, entry, options);
        }
        var targetIndex = AddStandaloneRow(servers, entries[^1], options);
        var target = servers[targetIndex];
        updates[SelectedFeedId] = null;
        updates[SelectedFeedRow] = null;
        updates[FeedSelection] = null;
        updates[StandaloneServers] = JsonSerializer.Serialize(servers, options);
        updates[SelectedName] = target.Name;
        updates[ManualUri] = targetUri;
        updates[PendingInputId] = null;
        updates[LegacyManualOwner] = null;
        updates[SubscriptionUrl] = null;
        updates[ConfigMode] = "manual";
        commit(updates);
        return true;
    }

    private static int AddStandaloneRow(List<VlessServerEntry> servers, VlessServerEntry entry,
        JsonSerializerOptions options)
    {
        var identity = JsonSerializer.Serialize(entry, options);
        var existing = servers.FindIndex(row => JsonSerializer.Serialize(row, options) == identity);
        if (existing >= 0) return existing;

        var names = servers.Select(row => row.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var baseName = string.IsNullOrWhiteSpace(entry.Name) ? entry.Server : entry.Name;
        var name = baseName;
        for (var suffix = 2; names.Contains(name); suffix++)
            name = $"{baseName} #{suffix}";
        entry.Name = name;
        servers.Add(entry);
        return servers.Count - 1;
    }

    private static void PreserveLegacyFeed(Dictionary<string, string?> changes, Func<string, string?> read,
        List<VlessServerEntry> servers, JsonSerializerOptions options)
    {
        if (!string.IsNullOrWhiteSpace(read(Subscriptions)) || read(SubscriptionUrl) is not { Length: > 0 } url) return;
        var feed = LegacyFeed(url, servers);
        changes[Subscriptions] = JsonSerializer.Serialize(new List<SubscriptionEntry> { feed }, options);
    }

    internal static void ResetServerSelection(List<VlessServerEntry> standalone, Func<string, string?> read,
        Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options)
    {
        var updates = SelectionReset();
        PreserveLegacyFeed(updates, read, standalone, options);
        // Clear the pin, not the source type. A subscription server selected
        // through manual mode would bypass the next on-connect refresh.
        var saved = updates.GetValueOrDefault(Subscriptions) ?? read(Subscriptions);
        if (!string.IsNullOrWhiteSpace(saved) &&
            ActiveFeed(_ => null, ReadSubscriptions(saved, options)) is { } source && IsSubscriptionUrl(source.Url))
            updates[ConfigMode] = "subscribe";
        commit(updates);
    }

    internal static bool SaveSubscriptionInput(string url, string command, List<VlessServerEntry> standalone,
        Func<string, string?> read, Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options)
    {
        if (!IsCurrentSelection(command, read)) return false;
        var updates = new Dictionary<string, string?>
        {
            [ManualUri] = null,
            [PendingInputId] = null,
            [LegacyManualOwner] = null,
            [ConfigMode] = "subscribe",
        };
        if (read(SubscriptionUrl) != url)
        {
            PreserveLegacyFeed(updates, read, standalone, options);
            BindFeed(updates, null, null);
            updates[SubscriptionUrl] = url;
            updates[FeedSelection] = null;
        }
        commit(updates);
        return true;
    }

    internal static SubscriptionEntry LegacyFeed(string url, List<VlessServerEntry> rows) =>
        new() { Id = "legacy-default", Name = "Default", Enabled = true, Url = url, Servers = rows };

    private static int RemoveRetainedManualCopy(List<VlessServerEntry> servers, VlessServerEntry? retired, JsonSerializerOptions options)
    {
        if (retired == null) return 0;
        var identity = JsonSerializer.Serialize(retired, options);
        return servers.RemoveAll(row => JsonSerializer.Serialize(row, options) == identity);
    }

    private static void SelectManualRow(Dictionary<string, string?> updates, List<VlessServerEntry> servers,
        VlessServerEntry server, string uri, JsonSerializerOptions options)
    {
        updates[PendingInputId] = null;
        var index = VPNRouter.Core.Services.FreeConfigs.FreeConfigSelection.SelectOrAdd(servers, server);
        updates[SelectedFeedId] = null;
        updates[SelectedFeedRow] = null;
        updates[FeedSelection] = null;
        updates[StandaloneServers] = JsonSerializer.Serialize(servers, options);
        updates[SelectedName] = servers[index].Name;
        updates[ManualUri] = uri;
        updates[LegacyManualOwner] = null;
        updates[SubscriptionUrl] = null;
        updates[ConfigMode] = "manual";
    }

    internal static bool IsCurrentSelection(string? command, Func<string, string?> read) =>
        command != null && command == read(UiCommand) && command != read(SupersededSelection);

    internal static IReadOnlyDictionary<string, string?> ClearCustomProfile(
        string? preparation, Func<string, string?> read)
    {
        var changes = new Dictionary<string, string?> { [CustomJson] = null };
        // Tile fallback may prepare again with the same command that just failed.
        if (read(ConfigMode) == "custom" && IsCurrentSelection(preparation, read) &&
            (read("vpn_state_command") != preparation || read("vpn_state") is "connecting" or "error"))
            changes[SupersededSelection] = preparation;
        return changes;
    }

    private static bool IsPendingConnect(string? command, Func<string, string?> read) =>
        IsCurrentSelection(command, read) && (read("vpn_state_command") != command || read("vpn_state") == "connecting");

    internal static string RowIdentity(VlessServerEntry row) =>
        (row.Dnstt == null ? string.Empty : DnsttRowPrefix) + SubscriptionEntry.RowKey(row);

    private static void BindFeed(Dictionary<string, string?> updates, SubscriptionEntry? feed, VlessServerEntry? row)
    {
        updates[SelectedName] = row?.Name;
        updates[SelectedFeedId] = feed?.Id;
        updates[SelectedFeedRow] = row == null ? null : RowIdentity(row);
        updates[SubscriptionUrl] = feed?.Url;
    }

    private static void SelectFeedRow(Dictionary<string, string?> updates, SubscriptionEntry feed, VlessServerEntry? row,
        string selection = DefaultSelection)
    {
        updates[PendingInputId] = null;
        BindFeed(updates, feed, row);
        updates[FeedSelection] = selection;
        updates[ManualUri] = null;
        updates[LegacyManualOwner] = null;
        updates[ConfigMode] = "subscribe";
    }

    internal static bool SaveFeedSelection(SubscriptionEntry source, VlessServerEntry row, string? command,
        List<SubscriptionEntry> subscriptions, Func<string, string?> read,
        Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options, bool requireVerifiedSource = false)
        => TrySaveFeedSelection(source, row, command, subscriptions, read,
            changes => { commit(changes); return true; }, options, requireVerifiedSource);

    internal static bool TrySaveFeedSelection(SubscriptionEntry source, VlessServerEntry row, string? command,
        List<SubscriptionEntry> subscriptions, Func<string, string?> read,
        Func<IReadOnlyDictionary<string, string?>, bool> commit, JsonSerializerOptions options, bool requireVerifiedSource = false,
        bool hasConfirmedTunnel = false)
    {
        if (command != null && !IsCurrentSelection(command, read)) return false;
        // The service may have accepted a tunnel while an unreserved picker tap waited for its monitor.
        // Recheck under that monitor before superseding the start or invalidating its restore config.
        if (command == null && hasConfirmedTunnel) return false;
        if (IsRetiredRow(row)) throw new RetiredTransportException();
        var feed = subscriptions.FirstOrDefault(s => s != null && s.Id == source.Id && s.Url == source.Url);
        var identity = RowIdentity(row);
        if (feed?.Servers == null ||
            (requireVerifiedSource && (!feed.Enabled || feed.LastRefreshedAt != source.LastRefreshedAt)) ||
            !feed.Servers.Any(s => s != null && RowIdentity(s) == identity))
            return false;
        feed.Enabled = true;
        var changes = new Dictionary<string, string?> { [Subscriptions] = JsonSerializer.Serialize(subscriptions, options) };
        if (command == null) changes[SupersededSelection] = read(UiCommand);
        SelectFeedRow(changes, feed, row, requireVerifiedSource ? AutomaticSelection : ManualSelection);
        return commit(changes);
    }

    // Build a live replacement against a private projection. The saved choice and the
    // last working configuration remain a pair until the service confirms the new TUN.
    internal sealed class ServerSwitch
    {
        internal string Command { get; }
        internal string Source { get; }
        internal List<SubscriptionEntry> Feeds { get; }
        internal IReadOnlyDictionary<string, string?> Changes { get; }
        private readonly Dictionary<string, string?> _before;
        private readonly bool _autoSelect;

        private ServerSwitch(string command, string source, List<SubscriptionEntry> feeds,
            IReadOnlyDictionary<string, string?> changes, Func<string, string?> read, bool autoSelect)
        {
            Command = command;
            Source = source;
            Feeds = feeds;
            _autoSelect = autoSelect;
            _before = changes.Keys.Concat(RestoreInputKeys).Append(ImportRevision).Distinct()
                .ToDictionary(key => key, read);
            // Usually the feed itself is unchanged. Avoid carrying its full JSON across JNI.
            Changes = changes.Where(pair => pair.Value != _before[pair.Key])
                .ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        internal static ServerSwitch? Stage(string command, SubscriptionEntry feed, VlessServerEntry row,
            List<SubscriptionEntry> feeds, Func<string, string?> read, bool autoSelect, JsonSerializerOptions options)
        {
            ServerSwitch? staged = null;
            TrySaveFeedSelection(feed, row, command, feeds, read, changes =>
            {
                string? Project(string key) => changes.TryGetValue(key, out var value) ? value : read(key);
                var source = CurrentRestoreSource(Project, false, options);
                if (source == null) return false;
                staged = new(command, source, feeds, changes, read, autoSelect);
                return true;
            }, options);
            return staged;
        }

        internal string? Read(string key, Func<string, string?> read) =>
            Changes.TryGetValue(key, out var value) ? value : read(key);

        // Also reject a refresh, import or removal that arrived under the same UI command.
        internal bool IsCurrent(Func<string, string?> read, bool autoSelect) =>
            IsCurrentSelection(Command, read) && autoSelect == _autoSelect &&
            _before.All(pair => read(pair.Key) == pair.Value);
    }

    // Hold the same preference monitor as refresh and selection. A detached
    // screen cannot restore a deleted feed or replace another feed's new cache.
    internal static bool EditRegistrations(Func<List<SubscriptionEntry>, bool> edit, string? initialInputId,
        Func<string, string?> read, Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options)
    {
        var json = read(Subscriptions);
        List<SubscriptionEntry> ReadCurrent()
        {
            if (string.IsNullOrWhiteSpace(json))
                return read(SubscriptionUrl) is { Length: > 0 } url
                    ? [LegacyFeed(url, ReadStandalone(read, options))] : [];
            // A damaged or unreadable value is not an empty list to overwrite.
            return NormalizeSubscriptions(JsonSerializer.Deserialize<List<SubscriptionEntry>>(json, options)
                ?? throw new JsonException());
        }

        var next = ReadCurrent();
        // Edits change registrations and row membership, never the row objects.
        // Capture the previous selection and ownership without reparsing every server.
        var previous = next.Select(feed => new SubscriptionEntry
        {
            Id = feed.Id, Name = feed.Name, Url = feed.Url, Enabled = feed.Enabled, CacheRejected = feed.CacheRejected,
            Servers = [.. (feed.Servers ?? [])],
        }).ToList();
        if (!edit(next)) return false;
        // The name and empty URL identify a manual list. Changing either would
        // turn its user-owned rows into a disposable provider cache.
        if (previous.Any(old => IsManualServerList(old) &&
            next.Any(feed => feed.Id == old.Id && !IsManualServerList(feed)))) return false;
        SaveRegistrations(previous, next, ReadMode(read), read, commit, options, initialInputId);
        return true;
    }

    internal static void SaveRegistrations(List<SubscriptionEntry> previous, List<SubscriptionEntry> next, string mode,
        Func<string, string?> read, Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options,
        string? initialInputId = null)
    {
        var changes = new Dictionary<string, string?>();
        if (initialInputId != null && RetryInput(initialInputId, next) != null)
            changes[PendingInputId] = initialInputId;
        else if (read(PendingInputId) is { } pending)
        {
            var retry = RetryInput(pending, next);
            if (retry == null || retry != RetryInput(pending, previous)) changes[PendingInputId] = null;
        }
        foreach (var feed in next)
        {
            if (feed == null || previous.Any(f => f != null && f.Id == feed.Id && f.Url == feed.Url) ||
                !previous.Any(f => f != null && f.Id == feed.Id)) continue;
            // A different URL has not supplied this registration's old cache or quota.
            feed.Servers = [];
            feed.LastServerCount = 0;
            feed.LastRefreshedAt = null;
            feed.CacheRejected = false;
            feed.UserInfo = null;
        }
        // The legacy single-feed layout stored its rows in the standalone collection.
        // Move those copies out when the old source changes. Other registrations retain their own caches.
        var legacy = previous.Find(f => f?.Id == "legacy-default" && !string.IsNullOrEmpty(f.Url));
        if (legacy?.Servers is { Count: > 0 } legacyRows && !next.Any(f => f is { Enabled: true } && f.Id == legacy.Id && f.Url == legacy.Url))
        {
            var owned = legacyRows.Where(row => row != null).Select(RowIdentity).ToHashSet(StringComparer.Ordinal);
            if (mode == "manual" && ServerUriParser.TryParse(read(ManualUri) ?? string.Empty) is { } manual)
                owned.Remove(RowIdentity(manual));
            var standalone = ReadStandalone(read, options);
            if (standalone.RemoveAll(row => row != null && owned.Contains(RowIdentity(row))) > 0)
                changes[StandaloneServers] = JsonSerializer.Serialize(standalone, options);
        }
        // Advanced Add saves before the network request. An empty first response
        // must still leave Connect with a source to retry, even after a restart.
        // Clear leaves the mode in place so an older route cannot silently take over.
        // A subsequent first registration may replace that empty profile.
        if ((mode != "custom" || string.IsNullOrWhiteSpace(read(CustomJson))) &&
            string.IsNullOrEmpty(read(SubscriptionUrl)) &&
            string.IsNullOrEmpty(read(ManualUri)) && string.IsNullOrEmpty(read(SelectedName)) &&
            !previous.Any(feed => feed is { Enabled: true } &&
                (!IsManualServerList(feed) || feed.Servers?.Any(IsSupportedExit) == true)) &&
            next.Find(feed => feed is { Enabled: true } && (IsSubscriptionUrl(feed.Url) ||
                IsManualServerList(feed) && feed.Servers?.Any(IsSupportedExit) == true)) is { } first &&
            ReadStandalone(read, options).Count == 0)
        {
            SelectFeedRow(changes, first, first.Servers?.FirstOrDefault(IsSupportedExit),
                IsManualServerList(first) ? ManualSelection : DefaultSelection);
            changes[SupersededSelection] = read(UiCommand);
        }
        else if (mode == "subscribe")
        {
            var retainedManual = ReadRetainedManual(read);
            var previousRow = retainedManual == null ? FindFeedRow(previous, read) : null;
            var url = read(SubscriptionUrl);
            var id = read(SelectedFeedId);
            var old = previousRow?.Feed ?? previous.Find(f => f != null && f.Url == url && (id == null || f.Id == id));
            if (old != null)
            {
                var same = next.Find(f => f is { Enabled: true } && f.Id == old.Id && f.Url == old.Url)
                    ?? next.Find(f => f is { Enabled: true } && f.Id == old.Id);
                if (same == null || same.Url != old.Url || previousRow != null && previousRow.In(same) == null)
                {
                    var target = same ?? next.Find(f => f is { Enabled: true, Servers.Count: > 0 })
                        ?? next.Find(f => f is { Enabled: true });
                    BindFeed(changes, target, target?.Servers?.FirstOrDefault(IsSupportedExit));
                    changes[FeedSelection] = DefaultSelection;
                    changes[SupersededSelection] = read(UiCommand);
                    if (retainedManual != null)
                    {
                        changes[ManualUri] = null;
                        changes[LegacyManualOwner] = null;
                    }
                }
            }
        }
        changes[Subscriptions] = JsonSerializer.Serialize(next, options);
        commit(changes);
    }

    internal static void ImportProfile(ConfigShareDocument doc, Func<string, string?> read,
        Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options,
        List<SubscriptionEntry>? previousFeeds = null)
    {
        var mode = (doc.ConfigMode ?? "subscribe").ToLowerInvariant();
        var feeds = NormalizeSubscriptions(doc.Subscriptions);
        var changes = new Dictionary<string, string?>
        {
            [ImportRevision] = Guid.NewGuid().ToString("N"),
            [PendingInputId] = null,
            [SupersededSelection] = read(UiCommand),
            [ConfigMode] = mode,
            [Subscriptions] = JsonSerializer.Serialize(feeds, options),
            [SelectedName] = null, [SelectedFeedId] = null, [SelectedFeedRow] = null, [FeedSelection] = null,
            [SubscriptionUrl] = null, [LegacyManualOwner] = null, [ManualUri] = null
        };
        if (mode == "manual")
        {
            if (IsRetiredUri(doc.ManualVlessUri)) throw new RetiredTransportException();
            if (string.IsNullOrWhiteSpace(doc.ManualVlessUri))
                changes[ManualUri] = string.Empty; // An exported empty profile has no active server.
            else
                SelectManualRow(changes, ReadStandalone(read, options), ServerUriParser.Parse(doc.ManualVlessUri),
                    doc.ManualVlessUri, options);
        }
        else if (mode == "subscribe")
        {
            var enabled = feeds.Where(f => f is { Enabled: true, Servers.Count: > 0 }).ToList();
            if (ReadMode(read) == "subscribe")
            {
                var previousPin = previousFeeds == null ? null : FindRetiredFeedSelection(previousFeeds, read);
                if (FindRetiredFeedSelection(feeds, read) != null ||
                    (previousPin != null && feeds.Any(f => f?.Url == previousPin.Feed.Url)) ||
                    (IsRetiredUri(ReadRetainedManualUri(read)) && feeds.Any(f => f?.Url == read(SubscriptionUrl))))
                    throw new RetiredTransportException();
            }
            var choice = read(ConfigMode) == "subscribe" ? FindFeedRow(feeds, read) : null;
            var source = choice?.Feed ?? enabled.Find(f => read(SelectedFeedId) == f.Id && read(SubscriptionUrl) == f.Url)
                ?? enabled.Find(f => read(SubscriptionUrl) == f.Url) ??
                enabled.Find(f => f.Servers.Any(IsSupportedExit)) ?? enabled.FirstOrDefault();
            if (source != null)
            {
                SelectFeedRow(changes, source, choice?.Row ?? source.Servers.FirstOrDefault(IsSupportedExit),
                    choice == null ? DefaultSelection : read(FeedSelection) ?? ManualSelection);
            }
            else changes[SubscriptionUrl] = feeds.FirstOrDefault(f => f?.Enabled == true)?.Url;
        }
        else if (mode == "custom" && doc.CustomConfig != null)
        {
            changes[CustomJson] = doc.CustomConfig.SingBoxJson;
            changes[CustomName] = doc.CustomConfig.Name;
        }
        else throw new FormatException("Invalid connection profile mode or payload.");
        commit(changes);
    }

    internal static void SaveCustomProfile(string raw, Func<string, string?> read,
        Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options)
    {
        var changes = new Dictionary<string, string?>
        {
            [CustomJson] = raw, [ConfigMode] = "custom", [SupersededSelection] = read(UiCommand),
            [LegacyManualOwner] = null, [PendingInputId] = null
        };
        var retired = ReadRetainedManual(read);
        if (retired != null || string.IsNullOrWhiteSpace(read(Subscriptions)) && !string.IsNullOrEmpty(read(SubscriptionUrl)))
        {
            var standalone = ReadStandalone(read, options);
            PreserveLegacyFeed(changes, read, standalone, options);
            if (RemoveRetainedManualCopy(standalone, retired, options) > 0)
                changes[StandaloneServers] = JsonSerializer.Serialize(standalone, options);
            if (retired != null) changes[ManualUri] = null;
        }
        BindFeed(changes, null, null);
        changes[FeedSelection] = null;
        commit(changes);
    }

    internal static VlessServerEntry? ResolveForConnect(string command, List<VlessServerEntry> standalone,
        List<SubscriptionEntry> subscriptions, string mode, Func<string, string?> read,
        Action<IReadOnlyDictionary<string, string?>> commit, JsonSerializerOptions options)
    {
        if (!IsCurrentSelection(command, read)) return null;
        if (HasRetiredSelection(standalone, subscriptions, mode, read)) throw new RetiredTransportException();
        var row = ResolveActiveServer(standalone, subscriptions, mode, read, commit, options);
        if (row == null) return null;
        SelectedSources.TryGetValue(row, out var source);
        if (source is { Url: null } && !IsExplicitManual(read))
        {
            var identity = RowIdentity(row);
            var copy = subscriptions.OfType<SubscriptionEntry>().SelectMany(feed => (feed.Servers ?? [])
                .Where(candidate => candidate != null && RowIdentity(candidate) == identity)
                .Select(candidate => FeedSource.Capture(feed, candidate))).FirstOrDefault();
            source = copy ?? source;
        }
        if (source?.Url != null || ReadRetainedManual(read) != null)
            commit(new Dictionary<string, string?>
            {
                [ResolvedCommand] = command,
                [ResolvedSource] = source?.Url == null ? null : SourceIdentity(source.Id, source.Url),
                [ResolvedRoute] = source?.Route
            });
        return row;
    }

    internal static async Task<VlessServerEntry?> PrepareAndResolveAsync(Func<Task<string?>> prepare,
        Func<bool> current, Func<VlessServerEntry?> resolve, Action<string?> rejected)
    {
        var error = await prepare();
        if (!current()) return null;
        if (error != null)
        {
            rejected(error);
            return null;
        }

        var row = resolve();
        if (row == null) rejected(null);
        return row;
    }

    internal static VlessServerEntry? ResolveActiveServer(List<VlessServerEntry> standalone,
        List<SubscriptionEntry> subscriptions, string mode, Func<string, string?> read,
        Action<IReadOnlyDictionary<string, string?>>? commit, JsonSerializerOptions options)
    {
        var name = read(SelectedName);
        if (mode == "custom") return null;
        if (HasRetiredSelection(standalone, subscriptions, mode, read)) return null;
        if (ReadRetainedManual(read) is { } retained &&
            (string.IsNullOrEmpty(name) || string.Equals(name, retained.Name, StringComparison.OrdinalIgnoreCase)))
        {
            retained.UseAsSingleOutbound = true;
            return retained;
        }

        if (mode == "manual" && read(ManualUri) is { } uri)
        {
            var manual = ServerUriParser.TryParse(uri);
            if (manual == null) return null;
            if (!string.IsNullOrEmpty(manual.DetourVia))
            {
                // A pasted hop + target pair is stored as plain rows; SelectOrAdd
                // rejects chained targets because it verifies standalone rows.
                var outbound = SubscriptionEntry.OutboundKey(manual);
                var linked = standalone.Find(row => row != null && !row.IsTurnRelay &&
                    string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    row.OutboundId == manual.OutboundId && row.DetourVia == manual.DetourVia &&
                    SubscriptionEntry.OutboundKey(row) == outbound);
                if (linked == null) return null;
                SelectedSources.AddOrUpdate(linked, FeedSource.Capture(null, linked));
                return linked;
            }
            // Old Simple saves could persist the fallback feed name when drawing the summary.
            var previous = standalone.Find(s => s != null && s.Name == name && s.UseAsSingleOutbound);
            var index = VPNRouter.Core.Services.FreeConfigs.FreeConfigSelection.SelectOrAdd(standalone, manual);
            var selected = standalone[index];
            SelectedSources.AddOrUpdate(selected, FeedSource.Capture(null, selected));
            if (!ReferenceEquals(previous, selected))
                commit?.Invoke(new Dictionary<string, string?>
                {
                    [StandaloneServers] = JsonSerializer.Serialize(standalone, options), [SelectedName] = selected.Name
                });
            return selected;
        }

        if (mode == "subscribe")
        {
            var choice = FindFeedRow(subscriptions, read);
            if (choice == null) return null;
            if (read(SelectedFeedRow) == null)
            {
                var changes = new Dictionary<string, string?>();
                BindFeed(changes, choice.Feed, choice.Row);
                commit?.Invoke(changes);
            }
            SelectedSources.AddOrUpdate(choice.Row, FeedSource.Capture(choice.Feed, choice.Row));
            return choice.Row;
        }
        var first = FindLegacyRow(standalone, subscriptions, name);
        if (first == null) return null;
        var source = subscriptions.Find(f => f is { Enabled: true } && f.Servers?.Contains(first) == true);
        SelectedSources.AddOrUpdate(first, FeedSource.Capture(source, first));
        if (!string.IsNullOrEmpty(first.Name) && first.Name != name)
            commit?.Invoke(new Dictionary<string, string?> { [SelectedName] = first.Name, [SelectedFeedRow] = null });
        return first;
    }

    internal sealed record FeedRow(SubscriptionEntry Feed, VlessServerEntry Row)
    {
        internal VlessServerEntry? In(SubscriptionEntry? source)
        {
            if (source == null || source.Id != Feed.Id || source.Url != Feed.Url || !source.Enabled) return null;
            var identity = RowIdentity(Row);
            return source.Servers?.Find(row => row != null && RowIdentity(row) == identity);
        }
    }

    internal static bool HasRetiredSelection(List<VlessServerEntry> standalone,
        List<SubscriptionEntry> subscriptions, string mode, Func<string, string?> read)
    {
        if (mode == "custom") return false;
        if (mode == "manual" && read(ManualUri) is { } uri) return IsRetiredUri(uri);
        if (mode == "subscribe")
            return IsRetiredUri(ReadRetainedManualUri(read)) ||
                (ReadRetainedManual(read) == null && FindRetiredFeedSelection(subscriptions, read) != null);

        var name = read(SelectedName);
        return !string.IsNullOrEmpty(name) &&
            standalone.Concat(CachedFeedExits(subscriptions).Select(choice => choice.Row))
                .Any(row => row != null && IsRetiredRow(row) &&
                    string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static FeedRow? FindRetiredFeedSelection(List<SubscriptionEntry> subscriptions, Func<string, string?> read)
    {
        var identity = read(SelectedFeedRow);
        var name = read(SelectedName);
        if (identity == null && string.IsNullOrEmpty(name)) return null;
        var choice = FindFeedRow(subscriptions, read);
        return choice != null && IsRetiredRow(choice.Row) ? choice : null;
    }

    private static VlessServerEntry? FindLegacyRow(List<VlessServerEntry> standalone,
        List<SubscriptionEntry> subscriptions, string? name)
    {
        var feedRows = subscriptions.Where(f => f is { Enabled: true, Servers: not null }).SelectMany(f => f.Servers);
        var available = standalone.Concat(feedRows).Where(IsSupportedExit);
        return available.FirstOrDefault(row => !string.IsNullOrEmpty(name) &&
            string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase)) ?? available.FirstOrDefault();
    }

    internal static FeedRow? FindFeedRow(List<SubscriptionEntry> subscriptions, Func<string, string?> read)
    {
        var id = read(SelectedFeedId);
        var url = read(SubscriptionUrl);
        var name = read(SelectedName);
        var rows = CachedFeedExits(subscriptions);
        bool Named(FeedRow choice) => !string.IsNullOrEmpty(name) &&
            (string.Equals(choice.Row.Name, name, StringComparison.OrdinalIgnoreCase) ||
             DualStackRoutes.MatchesAlternate(choice.Row, null, name));
        var selectedIdentity = read(SelectedFeedRow);
        if (id != null || selectedIdentity != null)
        {
            rows = rows.Where(choice => choice.Feed.Id == id && choice.Feed.Url == url);
            if (selectedIdentity is { } identity)
                return rows.FirstOrDefault(choice => RowIdentity(choice.Row) == identity ||
                    DualStackRoutes.MatchesAlternate(choice.Row, identity, name));
        }
        else
        {
            // The old picker wrote only a name and could leave the URL of an earlier import.
            var named = rows.Where(Named).Take(2).ToList();
            if (named.Count == 1) return named[0];
            if (!string.IsNullOrEmpty(url)) rows = rows.Where(choice => choice.Feed.Url == url);
        }
        // Name-only pins predate row fingerprints. An ambiguous name can still refer
        // to a retired row in the applicable feed, so don't resolve it to a neighbor.
        return rows.FirstOrDefault(choice => Named(choice) && IsRetiredRow(choice.Row)) ??
            rows.FirstOrDefault(Named) ?? rows.FirstOrDefault(choice => IsSupportedExit(choice.Row));
    }

    internal static FeedRow[] AutoCandidates(IEnumerable<SubscriptionEntry> feeds, AutoPickSource? saved)
    {
        bool Saved(FeedRow choice) => saved != null && choice.Feed.Id == saved.FeedId &&
            RowIdentity(choice.Row) == saved.RowKey;
        return EnabledFeedExits(feeds)
            .Where(choice => SubscriptionServerPreference.CanAutoSelect(choice.Row))
            .OrderByDescending(choice => choice.Row.DirectIpv6 != null && Saved(choice))
            .ThenByDescending(choice => ProviderAutoHints.Shared.Priority(choice.Feed, choice.Row))
            .ThenByDescending(Saved).ToArray();
    }

    internal static IEnumerable<FeedRow> EnabledFeedExits(IEnumerable<SubscriptionEntry> subscriptions) =>
        CachedFeedExits(subscriptions).Where(choice => !IsRetiredRow(choice.Row));

    private static IEnumerable<FeedRow> CachedFeedExits(IEnumerable<SubscriptionEntry> subscriptions) =>
        subscriptions.Where(feed => feed is { Enabled: true, Servers: not null })
            .SelectMany(feed => feed.Servers.Where(row => row is { IsTurnRelay: false })
                .Select(row => new FeedRow(feed, row)));

    internal sealed record AutoPickSource(string Mode, string Input, string? FeedId, string? RowKey,
        DateTimeOffset? FeedRefreshedAt, string? Revision, string DpiMode)
    {
        internal static AutoPickSource Capture(string mode, string input, FeedRow? choice, string? revision, string dpiMode) =>
            new(mode, input, choice?.Feed.Id, choice is null ? null : RowIdentity(choice.Row),
                choice?.Feed.LastRefreshedAt, revision, dpiMode);
    }

    internal static AutoPickSource ReadAutoPickSource(Func<string, string?> read,
        Func<List<SubscriptionEntry>> getFeeds, string dpiMode)
    {
        var mode = ReadMode(read);
        var choice = mode == "subscribe" && ReadRetainedManual(read) == null ? FindFeedRow(getFeeds(), read) : null;
        var input = SavedServerInput(mode, read, getFeeds);
        return AutoPickSource.Capture(mode, input, choice, read(ImportRevision), dpiMode);
    }

    internal static bool HasSingleHopOnlyFeed(IReadOnlyList<SubscriptionEntry> subscriptions) =>
        subscriptions is [{ Enabled: true, Servers.Count: > 0 } feed] &&
        feed.Servers.All(row => row is { IsTurnRelay: true } && !string.IsNullOrWhiteSpace(row.Server));

    internal static string SavedServerInput(string mode, Func<string, string?> read, Func<List<SubscriptionEntry>> getFeeds)
    {
        if (mode == "manual") return read(ManualUri) ?? string.Empty;
        if (mode != "subscribe") return string.Empty;
        if (read(SelectedFeedId) == null && !string.IsNullOrEmpty(read(SelectedName)) && ReadRetainedManual(read) == null)
            return FindFeedRow(getFeeds(), read)?.Feed.Url ?? read(SubscriptionUrl) ?? string.Empty;
        return read(SubscriptionUrl) ?? string.Empty;
    }

    internal static string ReadMode(Func<string, string?> read) => read(ConfigMode) switch
    {
        "custom" => "custom",
        "subscribe" => "subscribe",
        "manual" => "manual",
        _ => string.IsNullOrEmpty(read(SubscriptionUrl)) ? "manual" : "subscribe"
    };

    internal static bool HasActiveSubscription(Func<string, string?> read, Func<List<SubscriptionEntry>> getFeeds) =>
        ActiveSubscription(read, getFeeds) != null;

    internal static SubscriptionEntry? ActiveSubscription(Func<string, string?> read,
        Func<List<SubscriptionEntry>> getFeeds) =>
        ReadMode(read) == "subscribe" ? ActiveFeed(read, getFeeds()) : null;

    internal static SubscriptionEntry? ActiveFeed(Func<string, string?> read, List<SubscriptionEntry> feeds)
    {
        var name = read(SelectedName);
        if (IsRetiredUri(ReadRetainedManualUri(read))) return null;
        if (ReadRetainedManual(read) is { } manual &&
            (string.IsNullOrEmpty(name) || string.Equals(name, manual.Name, StringComparison.OrdinalIgnoreCase)))
            return null;

        if (FindFeedRow(feeds, read) is { } choice) return choice.Feed;
        var url = read(SubscriptionUrl);
        var id = read(SelectedFeedId);
        // No binding and no cached exit after a selection reset. An explicitly
        // enabled, empty registration can still be retried on Connect.
        if (url == null && id == null && name == null && read(SelectedFeedRow) == null)
            return feeds.Find(feed => feed is { Enabled: true, CacheRejected: false, Servers.Count: 0 } &&
                IsSubscriptionUrl(feed.Url));
        if (string.IsNullOrWhiteSpace(url)) return null;
        return feeds.Find(feed => feed is { Enabled: true } && feed.Url == url && (id == null || feed.Id == id));
    }

    internal static bool ShouldRefreshOnConnect(SubscriptionEntry feed, DateTimeOffset sessionStart, DateTimeOffset now) =>
        !IsManualServerList(feed) && (feed.Servers is not { Count: > 0 } || feed.LastRefreshedAt is not { } last ||
        last < sessionStart || now - last >= TimeSpan.FromMinutes(5));

    internal static bool IsAutoPickSelected(SubscriptionEntry? feed, FeedRow? selected, Func<string, string?> read,
        bool legacyPin) =>
        feed != null && (read(FeedSelection) switch
        {
            AutomaticSelection => true,
            ManualSelection => false,
            _ => !(legacyPin && read(FeedSelection) == null && selected != null) &&
                (selected == null || SubscriptionServerPreference.CanAutoSelect(selected.Row)) &&
                feed.Servers?.Any(SubscriptionServerPreference.CanAutoSelect) == true,
        });

    internal static bool HasAutoPickedRow(Func<string, string?> read) => read(FeedSelection) == AutomaticSelection;

    internal static string? SubscriptionToRefresh(string input, string mode, Func<string, string?> read,
        Func<List<SubscriptionEntry>> getFeeds)
    {
        var typedUrl = input.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                       input.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        if (!typedUrl && (input.Length != 0 || mode != "subscribe")) return null;
        var saved = mode == "subscribe" ? SavedServerInput(mode, read, getFeeds) : null;
        var url = typedUrl ? input : saved;
        if (string.IsNullOrEmpty(url)) return null;
        var id = read(SelectedFeedId);
        if (url != saved) return url;
        var registered = getFeeds().Where(f => f is { Enabled: true } && f.Url == url && (id == null || f.Id == id)).ToList();
        if (id != null && registered.Count == 0) return null;
        return registered.Any(f => f.Servers is { Count: > 0 }) ? null : url;
    }

    // The Android service passes the resolved entry to the builder on a worker thread.
    // Keep its registration with that instance until the builder checks the current preferences.
    private sealed record FeedSource(string? Id, string? Url, string Route)
    {
        internal static FeedSource Capture(SubscriptionEntry? feed, VlessServerEntry row) =>
            new(feed?.Id, feed?.Url, feed == null ? RowIdentity(row) : SubscriptionEntry.RouteKey(row, feed.Servers));
    }

    private static string SourceIdentity(string? id, string url)
    {
        // A length prefix distinguishes missing and empty IDs without splitting imported text.
        return HashRestoreInput($"{id?.Length ?? -1}:{id}{url}");
    }

    private static readonly ConditionalWeakTable<VlessServerEntry, FeedSource> SelectedSources = new();

    private static string CacheSource(string url) => SourceIdentity(null, url);

    private static HashSet<string> CacheRoutes(List<VlessServerEntry> rows) =>
        rows.Where(row => row != null && !IsRetiredRow(row))
            .Select(row => SubscriptionEntry.RouteKey(row, rows)).ToHashSet(StringComparer.Ordinal);

    private static bool IsExplicitManual(Func<string, string?> read) =>
        ReadMode(read) == "manual" && read(ManualUri) is { Length: > 0 };

    private static string? IndependentManualIdentity(Func<string, string?> read) =>
        ReadRetainedManualUri(read) == null && ServerUriParser.TryParse(read(ManualUri) ?? string.Empty) is { } manual
            ? RowIdentity(manual) : null;

    // A preferred server is not evidence of the member used by a selector.
    // Match the generated proxy leaf against the very same prepared feed snapshot.
    private static ConnectionReportTarget? ReportTarget(SingBoxConfig config, VlessServerEntry selected,
        List<SubscriptionEntry> subscriptions, FeedSource? origin)
    {
        if (origin == null || string.IsNullOrWhiteSpace(origin.Id) || selected.DirectIpv6 != null ||
            selected.Dnstt != null || config.Outbounds.Any(row => row.Tag == "proxy-udp")) return null;
        var proxies = config.Outbounds.Where(row => row.Tag == "proxy").ToList();
        var endpoints = (config.Endpoints ?? []).Where(row => row.Tag == "proxy").ToList();
        if (proxies.Count + endpoints.Count != 1) return null;
        if (proxies.Count == 1)
        {
            var proxy = proxies[0];
            if (proxy.Type is "urltest" or "selector" || !ReferenceEquals(proxy.SourceServer, selected)) return null;
        }
        else if (!ReferenceEquals(endpoints[0].SourceServer, selected)) return null;

        var feeds = subscriptions.Where(item => item?.Id == origin.Id).ToList();
        if (feeds.Count != 1 || feeds[0] is not { Enabled: true, CacheRejected: false, Servers: not null } feed ||
            feed.Url != origin.Url || !feed.Servers.Contains(selected)) return null;
        var identity = RowIdentity(selected);
        if (feed.Servers.Count(row => row != null && RowIdentity(row) == identity) != 1) return null;
        return ConnectionReportTarget.FromVerifiedFeed(feed, selected, viaIpv6: false);
    }

    internal static Func<SingBoxConfig, string> CaptureSources(VlessServerEntry selected,
        List<SubscriptionEntry> subscriptions, Func<string, string?> read, Action<ConnectionReportTarget?>? captureTarget = null)
    {
        SelectedSources.TryGetValue(selected, out var origin);
        bool explicitManual = IsExplicitManual(read);
        var manualIdentity = IndependentManualIdentity(read);
        var retained = ReadRetainedManual(read);
        string? retainedSource = null;
        if (retained != null && read(SubscriptionUrl) is { } url)
        {
            var route = SubscriptionEntry.RouteKey(retained, [retained]);
            retained.UseAsSingleOutbound = true;
            if (RowIdentity(selected) == RowIdentity(retained))
                retainedSource = CacheSource(url) + ":" + route;
        }

        if (captureTarget != null)
        {
            try
            {
                if (retained != null || ReadMode(read) != "subscribe") captureTarget = null;
            }
            catch { captureTarget = null; }
        }
        return config =>
        {
            if (captureTarget != null)
            {
                try { captureTarget(ReportTarget(config, selected, subscriptions, origin)); }
                catch { /* Reports must never block VPN configuration. */ }
            }
            var sources = new HashSet<string>(StringComparer.Ordinal);
            var cached = subscriptions.OfType<SubscriptionEntry>().SelectMany(feed =>
                (feed.Servers ?? []).OfType<VlessServerEntry>().Select(row => new FeedRow(feed, row))).ToLookup(item => item.Row);
            var copies = new Lazy<ILookup<string, FeedRow>>(() => cached.SelectMany(group => group)
                .ToLookup(item => RowIdentity(item.Row), StringComparer.Ordinal));
            var rows = config.Outbounds.Select(outbound => outbound.SourceServer)
                .Concat((config.Endpoints ?? []).Select(endpoint => endpoint.SourceServer)).OfType<VlessServerEntry>().Distinct();
            foreach (var row in rows)
            {
                if (ReferenceEquals(row, selected))
                {
                    if (origin?.Url is { } sourceUrl)
                    {
                        sources.Add(CacheSource(sourceUrl) + ":" + origin.Route);
                        continue;
                    }
                    if (retainedSource != null)
                    {
                        sources.Add(retainedSource);
                        continue;
                    }
                }

                var owners = cached[row];
                if (!owners.Any() && origin != null && !explicitManual)
                {
                    // A legacy standalone projection can also be emitted by the generator.
                    var identity = RowIdentity(row);
                    if (identity != manualIdentity) owners = copies.Value[identity];
                }
                foreach (var owner in owners)
                    sources.Add(CacheSource(owner.Feed.Url) + ":" + SubscriptionEntry.RouteKey(owner.Row, owner.Feed.Servers));
            }
            return string.Join('\n', sources.Order(StringComparer.Ordinal));
        };
    }

    internal static bool SavePreparedConnect(string command, string sources, Func<List<SubscriptionEntry>> getFeeds,
        Func<string, string?> read, Action<IReadOnlyDictionary<string, string?>> commit)
    {
        if (!IsCurrentSelection(command, read)) return false;
        if (sources.Length > 0 && !SourcesAvailable(sources, getFeeds(), read))
            throw new InvalidOperationException("A prepared subscription route is no longer available.");
        commit(new Dictionary<string, string?>
        {
            [PreparedCommand] = command,
            [PreparedSources] = sources,
        });
        return true;
    }

    private static bool SourcesAvailable(string sources, List<SubscriptionEntry> subscriptions, Func<string, string?> read)
    {
        var missing = sources.Split('\n').ToHashSet(StringComparer.Ordinal);
        foreach (var feed in subscriptions.Where(feed => feed is { Servers: not null }))
        {
            var prefix = CacheSource(feed.Url) + ":";
            if (missing.Any(source => source.StartsWith(prefix, StringComparison.Ordinal)))
                foreach (var route in CacheRoutes(feed.Servers))
                    missing.Remove(prefix + route);
        }
        if (missing.Count > 0 && ReadRetainedManual(read) is { } retained && read(SubscriptionUrl) is { } url)
            missing.Remove(CacheSource(url) + ":" + SubscriptionEntry.RouteKey(retained, [retained]));
        return missing.Count == 0;
    }

    internal static string? PreparePool(VlessConfig config, VlessServerEntry selected, List<VlessServerEntry> standalone,
        List<SubscriptionEntry> subscriptions, string mode, Func<string, string?> read, JsonSerializerOptions options,
        bool autoSelect = true)
    {
        // An explicit URI passed directly to the builder has no saved source to restore.
        if (!SelectedSources.TryGetValue(selected, out var origin))
        {
            config.Servers = [selected];
            return null;
        }
        var current = ResolveActiveServer(standalone, subscriptions, mode, read, null, options);
        if (current == null || !SelectedSources.TryGetValue(current, out var currentSource) ||
            currentSource != origin)
            throw new InvalidOperationException("Selected server is no longer available.");

        return PrepareResolvedPool(config, current, currentSource, standalone, subscriptions, mode, autoSelect);
    }

    internal static string? CustomRestoreSource(string? raw) => string.IsNullOrWhiteSpace(raw)
        ? null : HashRestoreInput("custom\n" + raw);

    internal static string? CurrentRestoreSource(Func<string, string?> read, bool autoSelect, JsonSerializerOptions options)
    {
        var mode = ReadMode(read);
        if (mode == "custom") return CustomRestoreSource(read(CustomJson));

        try
        {
            var standalone = ReadStandalone(read, options);
            var json = read(Subscriptions);
            List<SubscriptionEntry> subscriptions = string.IsNullOrWhiteSpace(json) && read(SubscriptionUrl) is { Length: > 0 } url
                ? [LegacyFeed(url, standalone)] : ReadSubscriptions(json, options);
            var current = ResolveActiveServer(standalone, subscriptions, mode, read, null, options);
            return current != null && SelectedSources.TryGetValue(current, out var source)
                ? PrepareResolvedPool(new VlessConfig(), current, source, standalone, subscriptions, mode, autoSelect)
                : null;
        }
        catch (JsonException) { return null; }
    }

    private static string PrepareResolvedPool(VlessConfig config, VlessServerEntry current, FeedSource origin,
        List<VlessServerEntry> standalone, List<SubscriptionEntry> subscriptions, string mode, bool autoSelect)
    {
        var source = origin.Url == null ? "standalone" : SourceIdentity(origin.Id, origin.Url);
        var identity = new StringBuilder().AppendLine(mode).AppendLine(source).AppendLine(origin.Route);
        config.Servers = [current];
        if (!string.IsNullOrEmpty(current.DetourVia))
        {
            var feed = origin.Url == null
                ? null
                : subscriptions.FirstOrDefault(f => f is { Enabled: true, Servers: not null } &&
                    f.Id == origin.Id && f.Url == origin.Url && f.Servers.Contains(current));
            // A manual hop + target paste keeps both rows in the standalone list.
            var siblings = feed?.Servers ?? standalone;
            config.Servers.AddRange(siblings.Where(row => row != null && !IsRetiredRow(row) && string.IsNullOrEmpty(row.DetourVia) &&
                string.Equals(row.OutboundId, current.DetourVia, StringComparison.OrdinalIgnoreCase)));
            config.ActiveServer = current.Name ?? string.Empty;
            if (feed == null)
                foreach (var hop in config.Servers.Skip(1)) identity.AppendLine(RowIdentity(hop));
        }
        else if (autoSelect && !current.UseAsSingleOutbound)
        {
            var activeRow = RowIdentity(current);
            void AddFallbacks(IEnumerable<VlessServerEntry> rows, string? owner)
            {
                foreach (var row in rows)
                {
                    if (row == null || IsRetiredRow(row)) continue;
                    var fingerprint = RowIdentity(row);
                    if (fingerprint == activeRow) continue;
                    config.Servers.Add(row);
                    identity.AppendLine(owner).AppendLine(fingerprint);
                }
            }

            AddFallbacks(standalone, null);
            foreach (var feed in subscriptions.Where(feed => feed is { Enabled: true, Servers: not null }))
                AddFallbacks(feed.Servers, SourceIdentity(feed.Id, feed.Url));
            config.ActiveServer = current.Name ?? string.Empty;
            config.AutoSelectBestServer = config.Servers.Count > 1;
        }
        return HashRestoreInput(identity.ToString());
    }

    private static string HashRestoreInput(string input)
    {
        var bytes = Encoding.UTF8.GetBytes(input);
        try { return Convert.ToHexString(SHA256.HashData(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static bool HasServerInputEdit(string? displayed, string? saved)
    {
        var input = displayed?.Trim();
        return !string.IsNullOrEmpty(input) && !string.Equals(input, saved?.Trim(), StringComparison.Ordinal);
    }

    internal static string RebindSimpleInput(string? displayed, string? previous, string saved) =>
        previous != null && HasServerInputEdit(displayed, previous) ? displayed! : saved;

    private static string ManualOwner(string url, string uri) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(url + "\0" + uri)));

    internal static VlessServerEntry? ReadRetainedManual(Func<string, string?> read)
    {
        var uri = ReadRetainedManualUri(read);
        return uri == null || IsRetiredUri(uri) ? null : ServerUriParser.TryParse(uri);
    }

    private static string? ReadRetainedManualUri(Func<string, string?> read)
    {
        var owner = read(LegacyManualOwner);
        if (owner == null || read(ConfigMode) is not (null or "subscribe") ||
            read(SubscriptionUrl) is not { Length: > 0 } url || read(ManualUri) is not { Length: > 0 } uri ||
            owner != ManualOwner(url, uri)) return null;
        return uri;
    }

    internal static bool AppliesTo(SubscriptionEntry? registration, SubscriptionEntry refreshed, bool rejected) =>
        registration != null && registration.Url == refreshed.Url && (rejected || registration.Id == refreshed.Id);

    internal static void CopyCache(SubscriptionEntry refreshed, SubscriptionEntry current)
    {
        current.Servers = [.. refreshed.Servers];
        current.LastServerCount = refreshed.LastServerCount;
        current.LastRefreshedAt = refreshed.LastRefreshedAt;
        current.CacheRejected = refreshed.CacheRejected;
        if (refreshed.UserInfo != null) current.UserInfo = refreshed.UserInfo;
    }

    private static List<VlessServerEntry> ReadStandalone(Func<string, string?> read, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<List<VlessServerEntry>>(read(StandaloneServers) ?? "[]", options) ?? [];

    private static List<SubscriptionEntry> ReadSubscriptions(string? json, JsonSerializerOptions options) =>
        NormalizeSubscriptions(JsonSerializer.Deserialize<List<SubscriptionEntry>>(json ?? "[]", options));

    private static void RemoveSupersededCopies(string url, List<VlessServerEntry> oldRows,
        List<SubscriptionEntry> subscriptions, Func<string, string?> read, JsonSerializerOptions options,
        Dictionary<string, string?> updates, bool preserveSelection, bool rejected)
    {
        var recordedOwner = read(LegacyManualOwner);
        if (oldRows.Count == 0 && !(rejected && recordedOwner != null)) return;

        // A name or endpoint alone can also identify an independently saved manual server.
        string Identity(VlessServerEntry row) => JsonSerializer.Serialize(row, options);
        var oldCopies = oldRows.Select(Identity).ToHashSet(StringComparer.Ordinal);
        var retained = subscriptions.OfType<SubscriptionEntry>().SelectMany(s => s.Servers ?? [])
            .Where(row => row != null).Select(Identity).ToHashSet(StringComparer.Ordinal);
        oldCopies.ExceptWith(retained);

        var uri = read(ManualUri);
        var manual = IsRetiredUri(uri) ? null : ServerUriParser.TryParse(uri ?? string.Empty);
        string? retiredManualName = null;
        bool keepScalarOnly = false;
        if (manual != null)
        {
            var manualKey = Identity(manual);
            if (read(SubscriptionUrl) == url && read(ConfigMode) is null or "subscribe")
            {
                // A superseded success keeps the selected legacy URI but replaces the cache that
                // identified its owner. Retain only a digest so a later rejection can still clear it.
                var owner = ManualOwner(url, uri!);
                if (rejected && recordedOwner == owner && !retained.Contains(manualKey)) oldCopies.Add(manualKey);
                if (oldCopies.Contains(manualKey))
                {
                    if (preserveSelection)
                    {
                        updates[LegacyManualOwner] = owner;
                        keepScalarOnly = true;
                    }
                    else
                    {
                        updates[ManualUri] = null;
                        updates[LegacyManualOwner] = null;
                        retiredManualName = manual.Name;
                        manual = null;
                    }
                }
            }
            if (manual != null && !keepScalarOnly) oldCopies.Remove(manualKey);
        }
        var standalone = ReadStandalone(read, options);
        if (standalone.RemoveAll(row => oldCopies.Contains(Identity(row))) > 0)
            updates[StandaloneServers] = JsonSerializer.Serialize(standalone, options);

        if (preserveSelection) return;
        var selected = read(SelectedName);
        bool IsSelected(VlessServerEntry row) => string.Equals(row?.Name, selected, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(selected) && (oldRows.Any(IsSelected) ||
                string.Equals(selected, retiredManualName, StringComparison.OrdinalIgnoreCase))
            && !standalone.Any(IsSelected) && !subscriptions.Any(s => s is { Enabled: true } && s.Servers?.Any(IsSelected) == true)
            && (manual == null || !IsSelected(manual)))
            updates[SelectedName] = null;
    }
}
