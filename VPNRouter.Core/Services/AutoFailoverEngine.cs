using Serilog;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public sealed class AutoFailoverEngine
{
    public const int MaxAttempts = 3;

    private readonly AppSettings _settings;
    private readonly ILogger? _logger;
    private readonly Func<CancellationToken, Task<bool>>? _restart;
    private readonly ISettingsStore _store;

    public IReadOnlySet<string> TriedServers => _tried;
    private readonly HashSet<string> _tried = new(StringComparer.OrdinalIgnoreCase);

    internal Func<bool>? IsCurrentIntent { get; init; }
    internal Func<bool>? IsSelectionConfirmed { get; init; }

    // When set, the caller that began this start still owns which outbound launches (the desktop
    // Connect retry loop owns it until typed readiness). Core must not choose a replacement, and
    // must not reintroduce a row that caller already excluded, on its own.
    internal Func<bool>? ReplacementSelectionDeferred { get; init; }
    internal bool DefersReplacementSelection => ReplacementSelectionDeferred?.Invoke() == true;

    // When set, the replacement is the fastest candidate that answers a quick probe, not the first in list order.
    internal Func<VlessServerEntry, CancellationToken, Task<ServerProbeResult>>? ProbeCandidate { get; init; }

    internal const int MaxCandidateProbes = 8;
    internal static readonly TimeSpan CandidateProbeBudget = TimeSpan.FromSeconds(4);

    private bool IsIntentCurrent() => IsCurrentIntent?.Invoke() ?? true;

    public AutoFailoverEngine(
        AppSettings settings,
        ConfigSanityCheck sanity,
        Func<CancellationToken, Task<bool>>? restart = null,
        ILogger? logger = null,
        ISettingsStore? store = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        ArgumentNullException.ThrowIfNull(sanity);
        _restart = restart;
        _logger = logger;
        _store = store ?? RealSettingsStore.Instance;
    }

    private sealed record Selection(
        string ActiveServer,
        string SubscriptionName,
        string? FeedId,
        string? RowKey,
        SubscriptionServerPreference? Preference)
    {
        internal static Selection Read(AppSettings settings) => new(
            settings.Vless.ActiveServer,
            settings.App.ActiveSubscriptionServer,
            settings.App.ActiveSubscriptionId,
            settings.App.ActiveSubscriptionRow,
            settings.App.SubscriptionPreference);

        internal void Apply(AppSettings settings)
        {
            settings.Vless.ActiveServer = ActiveServer;
            settings.App.ActiveSubscriptionServer = SubscriptionName;
            settings.App.ActiveSubscriptionId = FeedId;
            settings.App.ActiveSubscriptionRow = RowKey;
            if (Preference != null && SubscriptionServerPreference.For(settings.App)?.IsAutomatic() == true)
                settings.App.SubscriptionPreference = Preference;
        }
    }

    public Task<FailoverOutcome> HandleDeadConfigAsync(string reason, CancellationToken ct = default) =>
        HandleDeadConfigAsync(reason, ct, _restart, canReplace: null);

    internal async Task<FailoverOutcome> HandleDeadConfigAsync(string reason, CancellationToken ct,
        Func<CancellationToken, Task<bool>>? restart, Func<bool>? canReplace)
    {
        _logger?.Warning("[AutoFailover] Dead config reported");

        if (DefersReplacementSelection)
        {
            _logger?.Information(
                "[AutoFailover] Replacement selection is owned by the caller that started this session — keeping the current exit");
            return new FailoverOutcome(Switched: false, NewActiveServer: null, UserFacingMessage: null);
        }

        var rejected = TryRejectBeforeSwitch(reason, out var pool);
        if (rejected != null)
            return rejected;
        var candidate = await ChooseCandidateAsync(pool, ct).ConfigureAwait(false);

        var previous = Selection.Read(_settings);
        var oldActive = ActiveAttemptName();

        var newName = candidate.Name;
        if (string.IsNullOrWhiteSpace(newName))
        {
            newName = $"{candidate.Server}:{candidate.Port}";
        }

        if (!IsIntentCurrent() || canReplace?.Invoke() == false)
        {
            _logger?.Information(
                "[AutoFailover] Stale failover intent before selector mutation — aborting without changes");
            return new FailoverOutcome(Switched: false, NewActiveServer: null, UserFacingMessage: null);
        }

        bool addedOld = !string.IsNullOrWhiteSpace(oldActive) && _tried.Add(oldActive);

        var previousPreference = SubscriptionServerPreference.For(_settings.App);
        var source = _settings.App.Subscriptions?.FirstOrDefault(feed =>
            feed is { Enabled: true, Servers: not null } && feed.Servers.Contains(candidate));
        var selectionName = source == null ? newName : candidate.Name;
        var rowKey = source == null ? null : SubscriptionEntry.RowKey(candidate);
        var nextPreference = previousPreference?.IsAutomatic() == true && source != null && rowKey != null
            ? previousPreference with { FeedId = source.Id, RowKey = rowKey }
            : previous.Preference;
        var replacement = new Selection(selectionName, selectionName, source?.Id, rowKey, nextPreference);
        replacement.Apply(_settings);

        var committed = await RestartWithRollbackAsync(previous, ct, restart);

        if (!IsIntentCurrent())
        {
            _logger?.Information(
                "[AutoFailover] Stale failover intent after restart — aborting without rollback or persist");
            return new FailoverOutcome(Switched: false, NewActiveServer: null, UserFacingMessage: null);
        }

        if (!committed)
        {
            if (canReplace?.Invoke() == false)
            {
                if (addedOld) _tried.Remove(oldActive);
            }
            else if (!ct.IsCancellationRequested && !string.IsNullOrWhiteSpace(newName))
                _tried.Add(AttemptKey(candidate));
            previous.Apply(_settings);
            _logger?.Information(
                "[AutoFailover] Replacement start not confirmed, restored previous selection");
            return new FailoverOutcome(Switched: false, NewActiveServer: null, UserFacingMessage: null);
        }

        PersistSelection(replacement, previousPreference);

        return new FailoverOutcome(
            Switched: true,
            NewActiveServer: newName,
            UserFacingMessage: Strings.FailoverSwitching(newName));
    }

    private FailoverOutcome? TryRejectBeforeSwitch(string reason, out List<VlessServerEntry> pool)
    {
        pool = new List<VlessServerEntry>();

        if (!IsIntentCurrent())
        {
            _logger?.Information("[AutoFailover] Stale failover intent at entry — aborting without changes");
            return new FailoverOutcome(Switched: false, NewActiveServer: null, UserFacingMessage: null);
        }

        var configMode = (_settings.App.ConfigMode ?? "generated").Trim().ToLowerInvariant();
        if (configMode == "custom")
        {
            return new FailoverOutcome(
                Switched: false,
                NewActiveServer: null,
                UserFacingMessage: Strings.FailoverCustomConfigUnusable);
        }

        if (VlessServersResolver.HasRetiredSelection(_settings))
            return new FailoverOutcome(false, null, Strings.RetiredDnsTunnelSelection);

        var preference = SubscriptionServerPreference.For(_settings.App);
        if (preference?.IsManualPin() == true)
            return new FailoverOutcome(false, null, Strings.SmpPinnedServerUnreachable);

        var active = VlessServersResolver.GetActiveServers(_settings).FirstOrDefault();
        if (active?.DirectIpv6 != null && preference == null && !_settings.Vless.AutoSelectBestServer)
            return new FailoverOutcome(false, null, Strings.SmpPinnedServerUnreachable);
        if (preference != null && active == null)
            return new FailoverOutcome(false, null, Strings.SmpSelectionUnavailable);
        if (active?.Dnstt != null || active?.IsTurnRelay == true ||
            (configMode == "generated" && IsSelectionConfirmed?.Invoke() != true && active?.UseAsSingleOutbound == true))
            return new FailoverOutcome(false, null, null);

        var hasEnabledSub = _settings.App.Subscriptions?
            .Any(s => s != null && s.Enabled && (s.Servers?.Count ?? 0) > 0) == true;

        if (configMode == "generated"
            && hasEnabledSub
            && IsActiveLegitimateManual())
        {
            _logger?.Information(
                "[AutoFailover] Keeping active manual selection in generated mode");
            return new FailoverOutcome(
                Switched: false,
                NewActiveServer: null,
                UserFacingMessage: Strings.FailoverManualServerSilent(
                    _settings.Vless.ActiveServer ?? "", reason));
        }

        if (_tried.Count >= MaxAttempts)
        {
            _logger?.Warning(
                "[AutoFailover] Exceeded MaxAttempts ({Max}) — surfacing alert",
                MaxAttempts);
            return new FailoverOutcome(
                Switched: false,
                NewActiveServer: null,
                UserFacingMessage: Strings.FailoverAllServersDown(_tried.Count));
        }

        pool = PickCandidates(out var poolSource);
        if (pool.Count == 0)
        {
            _logger?.Warning(
                "[AutoFailover] No candidate servers left (pool source: {Source})",
                poolSource);
            return new FailoverOutcome(
                Switched: false,
                NewActiveServer: null,
                UserFacingMessage: preference?.GetCategory() != null ? Strings.SmpNoOtherInCategory :
                    poolSource == "subscriptions" ? Strings.FailoverNoOtherInSubscription : Strings.FailoverNoOtherInList);
        }

        return null;
    }

    private async Task<bool> RestartWithRollbackAsync(
        Selection previous, CancellationToken ct, Func<CancellationToken, Task<bool>>? restart)
    {
        bool committed = true;
        if (restart != null)
        {
            try { committed = await restart(ct); }
            catch (Exception ex) when (ex is OperationCanceledException or TunnelLaunchRejectedException)
            {
                if (IsIntentCurrent()) previous.Apply(_settings);
                throw;
            }
            catch (Exception) { _logger?.Warning("[AutoFailover] Restart delegate threw"); committed = false; }
            _logger?.Information("[AutoFailover] Restart delegate returned {Ok}", committed);
        }

        return committed;
    }

    private void PersistSelection(Selection replacement, SubscriptionServerPreference? expectedPreference)
    {
        try
        {
            var onDisk = _store.Load();
            if (VlessServersResolver.HasRetiredSelection(onDisk) ||
                SubscriptionServerPreference.For(onDisk.App) != expectedPreference)
                return;
            replacement.Apply(onDisk);
            _store.Save(onDisk);
            _logger?.Information("[AutoFailover] Persisted replacement server selection");
        }
        catch (Exception)
        {
            _logger?.Warning(
                "[AutoFailover] Failed to persist ActiveServer migration — proceeding in-memory only");
        }
    }

    private bool IsActiveLegitimateManual()
    {
        var active = _settings.Vless?.ActiveServer;
        if (string.IsNullOrWhiteSpace(active)) return false;

        var entry = (_settings.Vless?.Servers ?? new())
            .FirstOrDefault(s => !string.IsNullOrEmpty(s?.Name)
                && s.Name.Equals(active, StringComparison.OrdinalIgnoreCase));
        if (entry == null || entry.Dnstt != null || entry.IsTurnRelay) return false;

        return !VlessServersResolver.IsPlaceholderEntry(entry);
    }

    private List<VlessServerEntry> PickCandidates(out string poolSource)
    {
        var oldActive = ActiveAttemptName();

        if (SubscriptionServerPreference.For(_settings.App) is { } preference)
        {
            poolSource = "subscriptions";
            return preference.Candidates(_settings.App.Subscriptions).Select(row => row.Server)
                .Where(IsCandidateUsable)
                .Where(server => !IsAlreadyTried(server, oldActive))
                .ToList();
        }

        var subs = _settings.App.Subscriptions ?? new List<SubscriptionEntry>();
        var subscriptionPool = subs
            .Where(s => s != null && s.Enabled && s.Servers != null)
            .SelectMany(s => s.Servers ?? new List<VlessServerEntry>())
            .Where(IsCandidateUsable)
            .Where(s => !IsAlreadyTried(s, oldActive))
            .ToList();

        if (subscriptionPool.Count > 0)
        {
            poolSource = "subscriptions";
            return subscriptionPool;
        }

        var manualPool = (_settings.Vless?.Servers ?? new List<VlessServerEntry>())
            .Where(IsCandidateUsable)
            .Where(s => !IsAlreadyTried(s, oldActive))
            .ToList();

        if (manualPool.Count > 0)
        {
            poolSource = "vless.servers";
            return manualPool;
        }

        poolSource = subs.Count > 0 ? "subscriptions" : "vless.servers";
        return manualPool;
    }

    private async Task<VlessServerEntry> ChooseCandidateAsync(List<VlessServerEntry> pool, CancellationToken ct)
    {
        if (ProbeCandidate is null || pool.Count < 2 || ct.IsCancellationRequested)
            return pool[0];

        // Order only the probe budget. An inconclusive check is not evidence
        // in favor of a suggested exit, so keep the original fallback order.
        var order = pool.Take(MaxCandidateProbes);
        if (SubscriptionServerPreference.For(_settings.App)?.IsAutomatic() == true)
        {
            var priorities = ProviderAutoHints.Shared.Priorities(_settings.App.Subscriptions);
            order = order.OrderByDescending(row => priorities.GetValueOrDefault(row));
        }
        var head = order.ToList();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(CandidateProbeBudget);

        var results = await Task.WhenAll(head.Select(async server =>
        {
            try { return await ProbeCandidate(server, budget.Token).ConfigureAwait(false); }
            catch (Exception) { return ServerProbeResult.Unknown; }
        })).ConfigureAwait(false);

        var reachable = Enumerable.Range(0, head.Count)
            .Where(i => results[i].IsReachable)
            .OrderBy(i => results[i].LatencyMs)
            .ThenBy(i => i)
            .ToList();
        if (reachable.Count > 0)
        {
            var best = reachable[0];
            _logger?.Information(
                "[AutoFailover] Candidate probe: {Reachable}/{Probed} reachable, selected fastest ({Ms} ms)",
                reachable.Count, head.Count, results[best].LatencyMs);
            return head[best];
        }

        // Nothing proved reachable: prefer one the probe could not judge (unsupported protocol, cancelled) over a known-dead one.
        var undecided = Enumerable.Range(0, head.Count)
            .Where(i => results[i].Status is ServerProbeStatus.Unknown or ServerProbeStatus.SkippedNotApplicable)
            .ToList();
        if (undecided.Count > 0)
        {
            _logger?.Information(
                "[AutoFailover] Candidate probe: none confirmed, selecting from {Count} unverified candidates",
                undecided.Count);
            var unknown = undecided.Select(i => head[i]).ToHashSet(ReferenceEqualityComparer.Instance);
            return pool.First(unknown.Contains);
        }

        _logger?.Warning(
            "[AutoFailover] Candidate probe: all {Probed} candidates look unreachable, trying first candidate",
            head.Count);
        return pool[0];
    }

    private bool IsCandidateUsable(VlessServerEntry? entry)
    {
        if (entry == null || entry.IsRetiredDnsTunnel()) return false;
        if (string.IsNullOrWhiteSpace(entry.Server)) return false;
        if (entry.Server == "your.server.com") return false;
        if (entry.Port <= 0 || entry.Port > 65535) return false;

        if (PlaceholderDefense.Inspect(entry) is not null)
            return false;

        // A TurnRelay row is a hop, never a replacement exit.
        if (entry.IsTurnRelay)
            return false;

        if (!string.IsNullOrEmpty(entry.DetourVia))
        {
            if (entry.DirectIpv6 != null)
                return entry.PairHop is { } hop && SubscriptionChainSelection.IsUsableChainUpstream(hop);
            var hops = AllRows().Where(hop => string.IsNullOrEmpty(hop.DetourVia) &&
                string.Equals(hop.OutboundId, entry.DetourVia, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToList();
            if (hops.Count != 1 || !SubscriptionChainSelection.IsUsableChainUpstream(hops[0]))
                return false;
        }

        return true;
    }

    private IEnumerable<VlessServerEntry> AllRows()
    {
        foreach (var row in _settings.Vless?.Servers ?? new List<VlessServerEntry>())
            yield return row;
        foreach (var feed in _settings.App.Subscriptions ?? new List<SubscriptionEntry>())
        {
            if (feed is not { Enabled: true, Servers: { } rows }) continue;
            foreach (var row in rows)
                yield return row;
        }
    }

    private string ActiveAttemptName()
    {
        if (SubscriptionServerPreference.For(_settings.App) is { } preference)
            return preference.Preferred(_settings.App) is { } chosen ? AttemptKey(chosen.Server) : string.Empty;

        if (!string.IsNullOrWhiteSpace(_settings.Vless.ActiveServer)) return _settings.Vless.ActiveServer;
        var app = _settings.App;
        var source = app.Subscriptions?.FirstOrDefault(s => s != null && s.Id == app.ActiveSubscriptionId);
        var row = source?.FindExactRow(app.ActiveSubscriptionServer, app.ActiveSubscriptionRow);
        return row == null ? string.Empty : $"{row.Server}:{row.Port}";
    }

    private bool IsAlreadyTried(VlessServerEntry entry, string oldActive)
    {
        var nameKey = AttemptKey(entry);

        if (string.Equals(nameKey, oldActive, StringComparison.OrdinalIgnoreCase))
            return true;
        if (_tried.Contains(nameKey))
            return true;
        return false;
    }

    private string AttemptKey(VlessServerEntry entry)
    {
        if (SubscriptionServerPreference.For(_settings.App) != null) return SubscriptionEntry.RowKey(entry);
        return string.IsNullOrWhiteSpace(entry.Name) ? $"{entry.Server}:{entry.Port}" : entry.Name;
    }

    public void ResetCycle()
    {
        _tried.Clear();
    }
}

public sealed record FailoverOutcome(
    bool Switched,
    string? NewActiveServer,
    string? UserFacingMessage);
