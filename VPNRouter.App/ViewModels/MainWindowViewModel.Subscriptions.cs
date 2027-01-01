#nullable enable
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private bool _deferSubscriptionRefreshApply;

    private string SubscriptionDisabledMessage => IsRussian
        ? "Подписка выключена. Включите её в разделе «Подписки»."
        : "This subscription is disabled. Enable it in Subscriptions.";

    private SubscriptionViewModel CreateSubscriptionView(SubscriptionEntry entry) => new(entry, sub =>
    {
        if (_isLoadingUI || !Subscriptions.Contains(sub)) return;
        var enabled = sub.Enabled;
        if (!TryCommitSourceList(ResolveSourceSelection,
                () => Subscriptions.Contains(sub) && sub.Enabled == enabled))
        {
            RestoreControl(() => sub.Enabled = !enabled);
            return;
        }
        PublishSources(!enabled ? sub.Url : null);
        MarkRoutingSettingsChanged();
    });

    private (string? Feed, string Route)? SelectedSubscriptionRoute() => SelectedSubscriptionServer is { } row
        ? (row.SubscriptionId, SubscriptionEntry.RouteKey(row.SourceEntry,
            SubscriptionServers.Where(s => s.SubscriptionId == row.SubscriptionId).Select(s => s.SourceEntry))) : null;

    // Use the same selection rules for the provisional file and the visible pool.
    // A missing chain or a manual pin must never turn into an arbitrary replacement.
    private (string? Feed, VlessServerEntry? Server, bool KeepPool, bool KeepSelection) ChooseSubscription(
        AppSettings settings, List<SubscriptionEntry> enabled)
    {
        var app = settings.App;
        var previous = SelectedSubscriptionServer;
        var id = previous?.SubscriptionId ?? app.ActiveSubscriptionId;
        var name = previous?.Name ?? app.ActiveSubscriptionServer;
        var key = previous == null ? app.ActiveSubscriptionRow : SubscriptionEntry.RowKey(previous.SourceEntry);
        if (previous == null && VlessServersResolver.HasRetiredSubscriptionSelection(app, settings.Vless.ActiveServer))
            return (null, null, false, true);

        if (SubscriptionServerPreference.For(app) is { } preference)
        {
            var chosen = preference.Preferred(app, enabled);
            return (chosen?.Feed.Id, chosen?.Server, false, chosen == null);
        }

        var source = enabled.FirstOrDefault(feed => feed.Id == id);
        var entries = enabled.SelectMany(feed => feed.Servers).Where(row => !row.IsRetiredDnsTunnel());
        var selected = SubscriptionRefreshDiff.FindRegisteredServer(source, entries, name, key,
            previous?.SourceEntry, SelectedSubscriptionRoute()?.Route);
        if (selected == null && IsSubscribeConfig(app.ConfigMode) && source != null &&
            SubscriptionChainSelection.RequiresMatchingSuccessor(previous?.SourceEntry))
            return (null, null, true, true);
        selected ??= entries.FirstOrDefault(row => !row.IsTurnRelay);
        var owner = selected == null ? null : enabled.FirstOrDefault(feed => feed.Servers.Contains(selected));
        return (owner?.Id, selected, false, false);
    }

    private void ResolveSourceSelection(AppSettings candidate)
    {
        var app = candidate.App;
        var choice = ChooseSubscription(candidate, app.Subscriptions.Where(feed => feed.Enabled).ToList());
        if (choice.KeepSelection) return;
        app.ActiveSubscriptionSuggested = SubscriptionServerPreference.For(app) == null && choice.Server?.Awg != null;
        app.ActiveSubscriptionServer = choice.Server?.Name ?? "";
        app.ActiveSubscriptionId = choice.Feed;
        app.ActiveSubscriptionRow = choice.Server == null ? null : SubscriptionEntry.RowKey(choice.Server);
    }

    private void PublishSources(string? removedUrl)
    {
        var replace = removedUrl != null && SimpleConnectPolicy.SameUrl(SmpInput, removedUrl);
        RebuildSubscriptionPool();
        if (replace)
            SmpInput = Subscriptions.FirstOrDefault(s => s.Id == SelectedSubscriptionServer?.SubscriptionId)?.Url
                ?? (SimpleServerPreference == null ? Subscriptions.FirstOrDefault(s => s.Enabled)?.Url : null)
                ?? string.Empty;
        OnPropertyChanged(nameof(SmpHasRefreshableSubscriptions));
        OnPropertyChanged(nameof(ShowBatchSubscriptionRefresh));
        OnPropertyChanged(nameof(L_FeedEmptyAction));
        NotifySubscriptionRefreshState();
        RefreshBackgroundProbeConfigSnapshot();
        MarkOrphanServers();
    }

    private void RebuildSubscriptionPool()
    {
        var prevLoading = _isLoadingUI;
        _isLoadingUI = true;
        try
        {
            RefreshAutomaticExitRoutes();
            var enabled = Subscriptions.Where(s => s.Enabled).ToList();
            var choice = ChooseSubscription(_settings, enabled.Select(feed => feed.UnderlyingEntry).ToList());
            if (choice.KeepPool)
            {
                foreach (var row in SubscriptionServers.Where(row => enabled.All(feed => feed.Id != row.SubscriptionId)).ToArray())
                    SubscriptionServers.Remove(row);
                RefreshActiveIndicator();
                return;
            }

            SubscriptionServers.Clear();
            var poolEntries = new List<(VlessServerEntry Entry, string FeedId)>();
            foreach (var feed in enabled)
                foreach (var entry in feed.UnderlyingEntry.Servers)
                    if (!entry.IsRetiredDnsTunnel())
                        poolEntries.Add((entry, feed.Id));
            var healthEntries = new VlessServerEntry?[poolEntries.Count];
            for (int i = 0; i < poolEntries.Count; i++)
                healthEntries[i] = poolEntries[i].Entry;
            var healthRecords = ServerHealthStore.GetFreshRecords(healthEntries);
            for (int i = 0; i < poolEntries.Count; i++)
                SubscriptionServers.Add(new ServerViewModel(poolEntries[i].Entry, healthRecords[i]?.Verdict) { SubscriptionId = poolEntries[i].FeedId });
            ServerViewModel.RefreshUdpSiblingFlags(SubscriptionServers);
            ServerViewModel.RefreshProviderRiskFlags(SubscriptionServers, healthRecords);
            ServerViewModel.RefreshChainFlags(SubscriptionServers);

            SelectedSubscriptionServer = SubscriptionServers.FirstOrDefault(row =>
                row.SubscriptionId == choice.Feed && ReferenceEquals(row.SourceEntry, choice.Server));

            RefreshActiveIndicator();
        }
        finally
        {
            _isLoadingUI = prevLoading;
            RaiseSimpleHomeProps();
        }
    }

    private Func<string>? _subscriptionFormIssue;
    public string SubscriptionFormIssue => _subscriptionFormIssue?.Invoke() ?? "";
    public bool CanSubmitSubscription => !string.IsNullOrWhiteSpace(NewSubUrl);

    partial void OnNewSubUrlChanged(string value)
    {
        OnPropertyChanged(nameof(CanSubmitSubscription));
        SetSubscriptionIssue(null);
    }

    private void SetSubscriptionIssue(Func<string>? message)
    {
        _subscriptionFormIssue = message;
        OnPropertyChanged(nameof(SubscriptionFormIssue));
    }

    [RelayCommand]
    private async Task AddSubscriptionAsync()
    {
        var draft = (NewSubUrl, NewSubName);
        var url = (NewSubUrl ?? "").Trim();
        if (!CanSubmitSubscription) return;
        if (url.Any(char.IsControl) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host))
        {
            StatusText = Strings.SubscriptionEnterUrl;
            SetSubscriptionIssue(() => Strings.SourceFeedUrlHint);
            return;
        }
        if (Subscriptions.FirstOrDefault(s => SimpleConnectPolicy.SameUrl(s.Url, url)) is { } known)
        {
            SetSubscriptionIssue(() => known.Enabled ? Strings.SourceFeedExists : SubscriptionDisabledMessage);
            StatusText = SubscriptionFormIssue;
            return;
        }

        var name = (NewSubName ?? "").Trim();
        if (string.IsNullOrEmpty(name)) name = $"Sub {Subscriptions.Count + 1}";
        var entry = new SubscriptionEntry { Name = name, Url = url, Enabled = true };
        if (!TryCommitSourceList(candidate =>
            {
                candidate.App.Subscriptions.Add(entry);
                candidate.App.ConfigMode = "subscribe";
                ResolveSourceSelection(candidate);
            }, () => draft == (NewSubUrl, NewSubName)))
        {
            if (draft == (NewSubUrl, NewSubName))
            {
                var readOnly = StatusText == Strings.SourceListReadOnly;
                var stale = StatusText == Strings.SourceListChanged;
                SetSubscriptionIssue(() => readOnly ? Strings.SourceListReadOnly :
                    stale ? Strings.SourceListChanged : Strings.SourceListWriteFailed);
            }
            return;
        }

        var svm = CreateSubscriptionView(entry);
        Subscriptions.Add(svm);
        NewSubName = string.Empty;
        NewSubUrl = string.Empty;
        if (!IsSubscribeMode)
        {
            IsSubscribeMode = true;
            IsVlessMode = false;
            SelectedTabIndex = 1;
        }
        PublishSources(null);
        // Registration is durable before the first network request. A failed
        // refresh can be retried on that row without submitting the URL again.
        await RefreshSubscriptionAsync(svm);
    }

    [RelayCommand]
    private void RemoveSubscription(SubscriptionViewModel? sub)
    {
        if (sub == null || !Subscriptions.Contains(sub)) return;
        var index = Subscriptions.IndexOf(sub);
        var removedInput = IsSubscribeMode ? sub.Url : null;
        var wasSelected = SelectedSubscriptionServer?.SubscriptionId == sub.Id && CanPickSimpleSubscriptionServer;
        if (!TryCommitSourceList(candidate =>
            {
                candidate.App.Subscriptions.RemoveAt(index);
                ResolveSourceSelection(candidate);
            }, () => index < Subscriptions.Count && ReferenceEquals(Subscriptions[index], sub))) return;
        Subscriptions.RemoveAt(index);
        PublishSources(removedInput);
        if (wasSelected) MarkRoutingSettingsChanged();
    }

    [RelayCommand]
    private async Task RefreshSubscriptionAsync(SubscriptionViewModel? sub)
    {
        if (sub == null || !sub.Enabled || string.IsNullOrWhiteSpace(sub.Url)) return;
        if (sub.IsRefreshing) return;

        await RefreshRegisteredSubscriptionsAsync([sub], CancellationToken.None);
    }

    [RelayCommand]
    private async Task RefreshAllSubscriptionsAsync()
    {
        var enabled = Subscriptions.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url)).ToList();
        if (enabled.Count > 0) await RefreshRegisteredSubscriptionsAsync(enabled, CancellationToken.None);
    }

    internal Func<string, Task>? SubscriptionRefreshReconnect { get; set; }
    internal event Action? SubscriptionRefreshFeedbackChanged;

    private enum SubscriptionRefreshFeedbackKind
    {
        None,
        UpdatedOffline,
        UpdatedConnectedUnchanged,
        UpdatedConnectedReconnecting,
        UpdatedConnectedService,
        PartialFailure,
        FailedCached,
        FailedEmpty,
        ChainPreserved,
    }

    private sealed record SubscriptionRefreshFeedback(
        SubscriptionRefreshFeedbackKind Kind,
        int SelectableCount,
        int SucceededFeeds,
        int TotalFeeds,
        string FailedFeedNames,
        DateTimeOffset At);

    private SubscriptionRefreshFeedback? _lastSubscriptionRefreshFeedback;

    internal bool SmpRefreshResultIsError => _lastSubscriptionRefreshFeedback?.Kind is
        SubscriptionRefreshFeedbackKind.PartialFailure
        or SubscriptionRefreshFeedbackKind.FailedCached
        or SubscriptionRefreshFeedbackKind.FailedEmpty
        or SubscriptionRefreshFeedbackKind.ChainPreserved;

    internal string SmpRefreshResultText
    {
        get
        {
            if (_lastSubscriptionRefreshFeedback is not { } fb) return string.Empty;
            var countText = Core.Localization.Strings.SmpKindServers(fb.SelectableCount);
            return fb.Kind switch
            {
                SubscriptionRefreshFeedbackKind.UpdatedOffline =>
                    Core.Localization.Strings.SmpRefreshUpdated(countText, fb.At.ToLocalTime().ToString("HH:mm")),
                SubscriptionRefreshFeedbackKind.UpdatedConnectedUnchanged =>
                    Core.Localization.Strings.SmpRefreshUpdatedConnectedUnchanged(countText),
                SubscriptionRefreshFeedbackKind.UpdatedConnectedReconnecting =>
                    Core.Localization.Strings.SmpRefreshUpdatedConnectedReconnecting,
                SubscriptionRefreshFeedbackKind.UpdatedConnectedService =>
                    Core.Localization.Strings.SmpRefreshUpdatedConnectedService,
                SubscriptionRefreshFeedbackKind.PartialFailure =>
                    Core.Localization.Strings.SmpRefreshPartialFailure(fb.SucceededFeeds, fb.TotalFeeds, fb.FailedFeedNames),
                SubscriptionRefreshFeedbackKind.FailedCached =>
                    Core.Localization.Strings.SmpRefreshFailedCached(countText),
                SubscriptionRefreshFeedbackKind.FailedEmpty =>
                    Core.Localization.Strings.SmpRefreshFailedEmpty,
                SubscriptionRefreshFeedbackKind.ChainPreserved =>
                    Core.Localization.Strings.SmpRefreshChainPreserved,
                _ => string.Empty,
            };
        }
    }

    private void SetSubscriptionRefreshFeedback(SubscriptionRefreshFeedback? feedback)
    {
        _lastSubscriptionRefreshFeedback = feedback;
        SubscriptionRefreshFeedbackChanged?.Invoke();
    }

    private int _subscriptionRefreshApplyGeneration;

    partial void OnIsApplyingChanged(bool value)
    {
        if (value) _subscriptionRefreshApplyGeneration++;
    }

    private void NotifySubscriptionRefreshState()
    {
        OnPropertyChanged(nameof(SmpSubscriptionsRefreshing));
        OnPropertyChanged(nameof(SmpCanConnect));
        OnPropertyChanged(nameof(SmpHomeSubline));
        SubscriptionRefreshFeedbackChanged?.Invoke();
    }

    private async Task RefreshRegisteredSubscriptionsAsync(List<SubscriptionViewModel> targets, CancellationToken ct)
    {
        if (_disposed || ct.IsCancellationRequested || !SmpCanRefreshSubscriptions || _isReconnecting) return;
        targets.RemoveAll(row => row.IsRefreshing);
        if (targets.Count == 0) return;

        var previous = SelectedSubscriptionServer;
        var previousRoute = SelectedSubscriptionRoute();
        SyncSelectedServerForGeneratedRefresh();
        var generatedGrant = DnsttSelectionRefresh.Capture(_settings);
        var generation = _connectionGeneration;
        var applyGeneration = _subscriptionRefreshApplyGeneration;
        var rejections = new SubscriptionCacheUpdate.RejectionScope(_settings.App, Subscriptions.Select(row => row.ToEntry()));
        string? rejectedOption = null;
        var succeededCount = 0;
        var failedNames = string.Empty;
        foreach (var row in targets) row.IsRefreshing = true;
        NotifySubscriptionRefreshState();
        try
        {
            var updates = await FetchSubscriptionRowsAsync(targets, ct, rejections);
            rejectedOption = updates.Select(update => update.RejectedOption).FirstOrDefault(option => option != null);
            if (_disposed || ct.IsCancellationRequested || !SmpCanRefreshSubscriptions || _isReconnecting ||
                generation != _connectionGeneration || applyGeneration != _subscriptionRefreshApplyGeneration) return;
            succeededCount = updates.Count(u => !u.Failed);
            var failedFeeds = targets.Zip(updates)
                .Where(pair => pair.Second.Failed)
                .Select(pair => pair.First.DisplayName)
                .ToList();
            failedNames = string.Join(", ", failedFeeds);

            var published = PublishSubscriptionRows(targets, updates, rejections, generatedGrant: generatedGrant);
            if (!published.Accepted)
            {
                if (rejectedOption != null)
                {
                    SetSubscriptionRefreshFeedback(null);
                    StatusText = SmpErrorText = Core.Localization.Strings.UnsupportedServerOption(rejectedOption);
                    return;
                }
                if (published.GeneratedOutcome is DnsttSelectionRefresh.RefreshOutcome.Missing
                    or DnsttSelectionRefresh.RefreshOutcome.Ambiguous)
                {
                    StatusText = GeneratedDnsttBlockMessage(published.GeneratedOutcome);
                }
                var selectable = SmpSelectableServerCount;
                var kind = succeededCount > 0
                    ? SubscriptionRefreshFeedbackKind.ChainPreserved
                    : selectable > 0
                        ? SubscriptionRefreshFeedbackKind.FailedCached
                        : SubscriptionRefreshFeedbackKind.FailedEmpty;
                SetSubscriptionRefreshFeedback(new(kind, selectable, succeededCount, targets.Count, failedNames, DateTimeOffset.UtcNow));
                return;
            }
        }
        catch (UnsupportedServerOptionException ex)
        {
            foreach (var row in targets) row.LastRefreshFailed = true;
            SetSubscriptionRefreshFeedback(null);
            StatusText = SmpErrorText = Core.Localization.Strings.UnsupportedServerOption(ex.Option);
            return;
        }
        finally
        {
            if (IsConnected && rejections.HasRejections) _deferSubscriptionRefreshApply = true;
            ApplyDesktopSubscriptionRejections(rejections);
            foreach (var row in targets) row.IsRefreshing = false;
            NotifySubscriptionRefreshState();
        }

        var sameSelection = ReferenceEquals(previous, SelectedSubscriptionServer);
        // RowKey intentionally omits the direct IPv6 alternative. Rebuild if it changed,
        // otherwise an old view would still describe the previous route.
        var shown = SubscriptionServers.Select(row =>
            (row.SubscriptionId, SubscriptionEntry.RowKey(row.SourceEntry), row.SourceEntry.DirectIpv6));
        var refreshed = Subscriptions.Where(s => s.Enabled).SelectMany(s =>
            s.UnderlyingEntry.Servers.Where(row => !row.IsRetiredDnsTunnel())
                .Select(row => ((string?)s.Id, SubscriptionEntry.RowKey(row), row.DirectIpv6)));
        if (!shown.SequenceEqual(refreshed)) RebuildSubscriptionPool();
        else RefreshAutomaticExitRoutes();
        if (!_deferSubscriptionRefreshApply)
        {
            try
            {
                if (SafeMode.Enabled) { StatusText = Strings.SourceListReadOnly; return; }
                SaveSettings();
            }
            catch (Exception ex)
            {
                _logger.Warning("[VM] Failed to save refreshed sources ({ErrorType})", ex.GetType().Name);
                StatusText = Strings.SourceFeedPending;
                SetSubscriptionRefreshFeedback(null);
                return;
            }
        }
        else RefreshBackgroundProbeConfigSnapshot();
        if (generatedGrant != null)
            _generatedDnsttRefreshKey = DnsttSelectionRefresh.KeyOf(DnsttSelectionRefresh.Capture(_settings));

        if (rejectedOption != null && (SmpSelectableServerCount == 0 ||
            SimpleServerPreference is { } pin && pin.Preferred(_settings.App) == null))
            StatusText = SmpErrorText = Core.Localization.Strings.UnsupportedServerOption(rejectedOption);

        var selectableAfter = SmpSelectableServerCount;
        if (succeededCount == targets.Count && selectableAfter > 0 && rejectedOption == null)
        {
            if (Core.Localization.Strings.IsEmptySubscriptionMessage(SmpErrorText))
                SmpErrorText = string.Empty;
            if (Core.Localization.Strings.IsEmptySubscriptionMessage(StatusText))
                StatusText = Strings.SyncComplete(selectableAfter);
        }
        var routeChanged = sameSelection && previousRoute != null && previousRoute != SelectedSubscriptionRoute();
        var willReconnect = routeChanged && !MissingManualSubscriptionServer && !_deferSubscriptionRefreshApply &&
            generation == _connectionGeneration && IsConnected && IsSubscribeConfig(_settings.App.ConfigMode) &&
            !IsConnecting && !IsApplying && !_isReconnecting;

        SubscriptionRefreshFeedbackKind resultKind;
        if (succeededCount == 0)
            resultKind = selectableAfter > 0 ? SubscriptionRefreshFeedbackKind.FailedCached : SubscriptionRefreshFeedbackKind.FailedEmpty;
        else if (succeededCount < targets.Count)
            resultKind = SubscriptionRefreshFeedbackKind.PartialFailure;
        else if (IsConnected && IsSubscribeConfig(_settings.App.ConfigMode))
            resultKind = !willReconnect
                ? SubscriptionRefreshFeedbackKind.UpdatedConnectedUnchanged
                : IsServiceManagedVpn
                    ? SubscriptionRefreshFeedbackKind.UpdatedConnectedService
                    : SubscriptionRefreshFeedbackKind.UpdatedConnectedReconnecting;
        else
            resultKind = SubscriptionRefreshFeedbackKind.UpdatedOffline;

        SetSubscriptionRefreshFeedback(new(resultKind, selectableAfter, succeededCount, targets.Count, failedNames, DateTimeOffset.UtcNow));

        if (!routeChanged)
        {
            RefreshActiveIndicator();
            OnPropertyChanged(nameof(SimpleStatusDescription));
            OnPropertyChanged(nameof(SimpleActiveOutboundLine));
            return;
        }
        if (!willReconnect)
            return;

        var name = SelectedSubscriptionServer?.Name ?? "subscription";
        if (SubscriptionRefreshReconnect is { } reconnect) await reconnect(name);
        else await ReconnectAsync(name, ReconnectIntent.Follow);
    }

    private Task<SubscriptionCacheUpdate[]> FetchSubscriptionRowsAsync(List<SubscriptionViewModel> rows, CancellationToken ct,
        SubscriptionCacheUpdate.RejectionScope rejections)
    {
        var journal = RejectionJournal;
        return Task.WhenAll(rows.Select(s => SubscriptionCacheUpdate.FetchAsync(s.ToEntry(), _logger, ct, journal, rejections)));
    }

    private void ApplyDesktopSubscriptionRejections(SubscriptionCacheUpdate.RejectionScope rejections)
    {
        if (_disposed || rejections.RejectedProjection() is not { } previous) return;
        var feeds = Subscriptions.Select(row => row.ToEntry()).ToList();
        var retired = rejections.Retire(_settings, feeds);
        var retained = rejections.RetainedProjection(_settings.App, feeds);

        // Evaluate the editable rows while the rejected pools still identify their mirrors.
        var config = _settings.Vless;
        var editor = Servers.ToArray();
        var entries = editor.Select(row => row.ToEntry()).ToList();
        var legacy = previous.LegacyMirrorKeys(config);
        var mirrors = editor.Where((_, index) => previous.RemovesMirror(entries[index], entries, retained, legacy)).ToList();
        previous.RemoveMirrors(config, retained);
        if (mirrors.Count > 0)
        {
            var loading = _isLoadingUI;
            _isLoadingUI = true;
            try
            {
                foreach (var mirror in mirrors) Servers.Remove(mirror);
                if (SelectedServer == null || mirrors.Contains(SelectedServer))
                    SelectedServer = Servers.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay);
            }
            finally { _isLoadingUI = loading; }
            ServerViewModel.RefreshUdpSiblingFlags(Servers);
            ServerViewModel.RefreshProviderRiskFlags(Servers);
            MarkOrphanServers();
        }
        if (retired)
        {
            foreach (var view in Subscriptions.Where(row => rejections.Revokes(row.UnderlyingEntry)))
            {
                view.LastServerCount = view.UnderlyingEntry.LastServerCount;
                view.LastRefreshFailed = true;
            }
            RebuildSubscriptionPool();
        }
        RefreshBackgroundProbeConfigSnapshot();
    }

    private readonly record struct SubscriptionPublishResult(
        bool Accepted,
        DnsttSelectionRefresh.RefreshOutcome GeneratedOutcome);

    private SubscriptionPublishResult PublishSubscriptionRows(List<SubscriptionViewModel> rows, SubscriptionCacheUpdate[] updates,
        SubscriptionCacheUpdate.RejectionScope rejections, AppSettings? submission = null, DnsttSelectionRefresh.Binding? generatedGrant = null)
    {
        var feeds = submission?.App.Subscriptions ?? Subscriptions.Select(s => s.ToEntry()).ToList();
        var app = submission?.App ?? _settings.App;
        var preference = SubscriptionServerPreference.For(app);
        var chain = submission != null || preference != null ? SubscriptionChainSelection.Capture(app, feeds) : null;
        // A generated-mode row is not selected from the subscription pool; that pool selection must
        // not veto a feed replacement or a legacy DNSTT reconciliation.
        if (submission == null && preference == null && IsSubscribeConfig(app.ConfigMode) &&
            SelectedSubscriptionServer is { } selectedRow &&
            SubscriptionChainSelection.RequiresMatchingSuccessor(selectedRow.SourceEntry) &&
            feeds.FirstOrDefault(s => s.Id == selectedRow.SubscriptionId) is { } source)
            chain = new(source.Id, source.Url, selectedRow.SourceEntry, SelectedSubscriptionRoute()?.Route);

        // generatedGrant was captured before the await; re-capturing here could bind to a foreign
        // grant or lose the only link to the old cache after an in-flight selection/edit.
        var binding = submission == null ? generatedGrant : null;
        var bindingUpdate = binding == null
            ? null
            : updates.FirstOrDefault(candidate => candidate.Origin.Id == binding.FeedId);
        ServerViewModel? editorRow = null;
        var outcome = DnsttSelectionRefresh.RefreshOutcome.Invalid;
        bool PublishRows()
        {
            if (!SubscriptionCacheUpdate.TryPublish(updates, feeds, chain, out var successor, app, rejections))
                return false;
            if (successor != null) chain?.RebindPin(app, feeds, successor);
            else chain?.KeepUnavailablePin(app);
            return true;
        }
        bool accepted;
        if (binding == null)
        {
            accepted = PublishRows();
        }
        else
        {
            accepted = false;
            if (bindingUpdate != null && CanApplyGeneratedDnsttRefresh(binding, out editorRow))
            {
                outcome = DnsttSelectionRefresh.Evaluate(_settings, binding, bindingUpdate);
                // A failed/empty feed and a removed or ambiguous grant must not replace the cache:
                // the old list is the only remaining link to the selected row. Only an unchanged
                // or a safely rotated grant may be published.
                if (outcome is DnsttSelectionRefresh.RefreshOutcome.Unchanged
                    or DnsttSelectionRefresh.RefreshOutcome.Applied)
                    accepted = PublishRows();
            }
        }

        if (accepted && binding != null && outcome == DnsttSelectionRefresh.RefreshOutcome.Applied)
        {
            if (DnsttSelectionRefresh.TryApply(_settings, binding, bindingUpdate!, _logger))
            {
                editorRow!.Server = binding.Active.Server;
                editorRow.Port = binding.Active.Port;
                editorRow.Security = binding.Active.Security;
            }
            else
            {
                // The feed was already published, but the selected row was not rotated. Do not
                // report success or consume the first-connect skip for an inconsistent state.
                accepted = false;
                outcome = DnsttSelectionRefresh.RefreshOutcome.Invalid;
            }
        }

        if (accepted && submission == null)
        {
            foreach (var update in updates)
                DnsttSelectionRefresh.RememberDisplacedGrants(_settings, update);
            if (binding != null) binding.Active.DnsttRefreshBinding = null;
        }
        else if (binding != null && outcome is (DnsttSelectionRefresh.RefreshOutcome.Missing
            or DnsttSelectionRefresh.RefreshOutcome.Ambiguous))
        {
            _generatedDnsttRefreshKey = null;
            var key = DnsttSelectionRefresh.KeyOf(binding);
            if (binding.Active.DnsttRefreshBinding != key)
            {
                binding.Active.DnsttRefreshBinding = key;
                try { _settingsStore.Save(_settings, AppPaths.ConfigYamlPath); }
                catch (Exception ex)
                {
                    _logger.Warning("[DnsttSelectionRefresh] Could not save the required grant check ({ErrorType})", ex.GetType().Name);
                }
            }
        }

        foreach (var (view, update) in rows.Zip(updates))
        {
            view.LastRefreshFailed = !accepted || update.Failed;
            if (!accepted) continue;
            view.LastRefreshedAt = update.Origin.LastRefreshedAt;
            view.LastServerCount = update.Origin.Servers.Count(row => !row.IsRetiredDnsTunnel());
        }
        if (!accepted && binding != null)
        {
            switch (outcome)
            {
                case DnsttSelectionRefresh.RefreshOutcome.Missing:
                    _logger.Warning(
                        "[DnsttSelectionRefresh] The feed no longer advertises the selected DNSTT grant; kept the previous cache");
                    break;
                case DnsttSelectionRefresh.RefreshOutcome.Ambiguous:
                    _logger.Warning(
                        "[DnsttSelectionRefresh] The feed advertised an ambiguous DNSTT grant; kept the previous cache");
                    break;
                case DnsttSelectionRefresh.RefreshOutcome.FetchFailed:
                    _logger.Information(
                        "[DnsttSelectionRefresh] Could not refresh the selected DNSTT grant; kept the previous cache for a retry");
                    break;
                default:
                    _logger.Information(
                        "[DnsttSelectionRefresh] Kept the previous subscription cache; the selected generated grant changed or is ambiguous");
                    break;
            }
        }
        return new(accepted, outcome);
    }

    private static bool IsSubscribeConfig(string? mode) =>
        string.Equals(mode?.Trim(), "subscribe", StringComparison.OrdinalIgnoreCase);

    private bool CanApplyGeneratedDnsttRefresh(DnsttSelectionRefresh.Binding binding, out ServerViewModel? row)
    {
        row = Servers.FirstOrDefault(view => ReferenceEquals(view.SourceEntry, binding.Active));
        // The editor must still show the selected row without an unsaved edit; otherwise the
        // next SaveSettings would write the user's value over the rotated grant.
        return row != null &&
            ReferenceEquals(SelectedServer ?? Servers.FirstOrDefault(item => !item.SourceEntry.IsTurnRelay), row) &&
            row.Name == binding.Active.Name &&
            row.Server == binding.Active.Server &&
            row.Port == binding.Active.Port &&
            row.Uuid == binding.Active.Uuid &&
            row.Flow == binding.Active.Flow &&
            row.Security == binding.Active.Security;
    }

    [RelayCommand]
    private async Task SyncSubscriptionAsync()
    {
        if (string.IsNullOrWhiteSpace(SubscriptionUrl))
        {
            StatusText = Strings.SubscriptionEnterUrl;
            return;
        }

        StatusText = Strings.Syncing;
        try
        {
            var url = SubscriptionUrl;
            var registered = Subscriptions.FirstOrDefault(s => s.Enabled && SimpleConnectPolicy.SameUrl(s.Url, url));
            if (registered != null)
            {
                await RefreshSubscriptionAsync(registered);
                StatusText = registered.LastRefreshFailed ? Strings.SyncEmpty : Strings.SyncComplete(registered.CachedServerCount);
                return;
            }
            if (Subscriptions.Any(s => !s.Enabled && SimpleConnectPolicy.SameUrl(s.Url, url)))
            {
                StatusText = SubscriptionDisabledMessage;
                return;
            }
            var selectionAtStart = SelectedSubscriptionServer;
            var entries = await SubscriptionFetcher.FetchAsync(url, _logger);
            if (_disposed || !SimpleConnectPolicy.SameUrl(url, SubscriptionUrl) ||
                !ReferenceEquals(selectionAtStart, SelectedSubscriptionServer)) return;

            if (entries.Count == 0)
            {
                StatusText = Strings.SyncEmpty;
                return;
            }

            if (SelectedSubscriptionServer is { } selected && !string.IsNullOrEmpty(selected.SourceEntry.DetourVia) &&
                Subscriptions.FirstOrDefault(s => s.Id == selected.SubscriptionId) is { } owner)
            {
                var chain = new SubscriptionChainSelection(owner.Id, owner.Url, selected.SourceEntry, SelectedSubscriptionRoute()?.Route);
                var pool = Subscriptions.Where(s => s.Enabled).SelectMany(s => s.UnderlyingEntry.Servers).Concat(entries);
                if (chain.Match(owner.UnderlyingEntry, pool) == null)
                {
                    StatusText = Strings.SyncEmpty;
                    return;
                }
                Subscriptions.Add(CreateSubscriptionView(new SubscriptionEntry { Url = url, Name = "Default", Servers = entries }));
                RebuildSubscriptionPool();
                SaveSettings();
                StatusText = Strings.SyncComplete(entries.Count);
                return;
            }
            SubscriptionServers.Clear();
            var syncHealth = ServerHealthStore.GetFreshRecords(entries);
            for (int i = 0; i < entries.Count; i++)
                SubscriptionServers.Add(new ServerViewModel(entries[i], syncHealth[i]?.Verdict));
            ServerViewModel.RefreshUdpSiblingFlags(SubscriptionServers);
            ServerViewModel.RefreshProviderRiskFlags(SubscriptionServers, syncHealth);
            ServerViewModel.RefreshChainFlags(SubscriptionServers);

            SelectedSubscriptionServer = SubscriptionServers.FirstOrDefault(row => !row.SourceEntry.IsTurnRelay);
            SaveSettings();
            StatusText = Strings.SyncComplete(entries.Count);
        }
        catch (Exception ex)
        {
            _logger.Error("[VM] Subscription sync failed ({ExceptionType})", ex.GetType().Name);
            StatusText = Strings.SyncFailed(CrashReporter.ScrubSecrets(ex.Message));
        }
    }

    [RelayCommand]
    private void ClearSubscription()
    {
        SubscriptionServers.Clear();
        SubscriptionUrl = string.Empty;
        SelectedSubscriptionServer = null;
        SaveSettings();
        StatusText = Strings.SubscriptionCleared;
    }

    private void StartSubRefreshTimer()
    {
        StopSubRefreshTimer();
        if (!(_settings.App.ConfigMode ?? "generated")
            .Equals("subscribe", StringComparison.OrdinalIgnoreCase)) return;
        var hasLegacyUrl = !string.IsNullOrWhiteSpace(SubscriptionUrl);
        var hasEnabledMultiSub = Subscriptions.Any(s =>
            s.Enabled && !string.IsNullOrWhiteSpace(s.Url));
        if (!hasLegacyUrl && !hasEnabledMultiSub) return;

        _logger.Information("[SubRefresh] Starting timer (interval: {Sec}s)", SubRefreshIntervalMs / 1000);
        _subRefreshTimer = new System.Threading.Timer(
            _ => Dispatcher.UIThread.Post(async () => await RefreshSubscriptionSilentAsync()),
            null,
            SubRefreshIntervalMs,
            SubRefreshIntervalMs);
    }

    private void StopSubRefreshTimer()
    {
        _subRefreshTimer?.Dispose();
        _subRefreshTimer = null;
    }

    private string? _generatedDnsttRefreshKey;

    // The Advanced server list is bound to the view models, while Capture reads AppSettings.
    // Persisting the visible choice into the in-memory settings before capture makes an
    // immediate Connect use the row the user sees, without waiting for the later SaveSettings.
    private void SyncSelectedServerForGeneratedRefresh()
    {
        if (!DnsttSelectionRefresh.IsGenerated(_settings.App.ConfigMode)) return;
        // Settings are reloaded after a manual Advanced connect. Re-point the feed entry graph
        // to the live subscription views so capture, fetch and publish all reference the same
        // registration objects; otherwise a later generated refresh is rejected as stale.
        _settings.App.Subscriptions = Subscriptions.Select(s => s.ToEntry()).ToList();
        ApplyServersToSettings();
    }

    private string GeneratedDnsttRefreshBusyMessage => IsRussian
        ? "Подписка ещё обновляется. Дождитесь завершения и нажмите «Подключить» снова."
        : "The subscription is still refreshing. Wait for it to finish, then press Connect again.";

    private string GeneratedDnsttSelectionChanged => IsRussian
        ? "Выбранный сервер изменился. Нажмите «Подключить» для нового сервера."
        : "The selected server changed. Press Connect to check the new server.";

    private string GeneratedDnsttRowConflict => IsRussian
        ? "У сохранённых серверов совпадает имя или идентификатор DNSTT. Переименуйте сервер с таким же именем или удалите дубликат профиля."
        : "Saved servers share a name or DNSTT ID. Rename the server with the same name or remove the duplicate profile.";

    private bool HasConflictingDnsttRow(ServerViewModel? selected, VlessServerEntry entry)
    {
        var name = string.IsNullOrWhiteSpace(selected?.Name) ? entry.Name : selected.Name;
        return Servers.Any(other => !ReferenceEquals(other, selected) &&
            (string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(other.SourceEntry.OutboundId, entry.OutboundId, StringComparison.OrdinalIgnoreCase)));
    }

    private string GeneratedDnsttConfirmationRequired => IsRussian
        ? "Подписка изменила или убрала этот DNSTT-сервер. Для подключения обновите подписку при доступной сети."
        : "The subscription changed or removed this DNSTT server. Refresh the subscription online before connecting.";

    private string GeneratedDnsttBlockMessage(DnsttSelectionRefresh.RefreshOutcome outcome) => outcome switch
    {
        DnsttSelectionRefresh.RefreshOutcome.Missing => IsRussian
            ? "Подписка больше не выдаёт выбранный DNSTT-сервер. Обновите подписку или выберите другой сервер."
            : "The subscription no longer provides the selected DNSTT server. Refresh the subscription or choose another server.",
        DnsttSelectionRefresh.RefreshOutcome.Ambiguous => IsRussian
            ? "Не удалось определить действующие параметры этого DNSTT-сервера. Обновите подписку или выберите другой сервер."
            : "The subscription could not confirm a unique, usable DNSTT server. Refresh the subscription or choose another server.",
        _ => string.Empty,
    };

    // Generated mode has no background refresh timer. Do one user-initiated fetch on the first
    // manual connect so a stale imported DNSTT grant is replaced before the candidate starts.
    // Returns a user-visible message only when the candidate must not start at all.
    private async Task<string?> RefreshGeneratedDnsttSelectionAsync(int generation, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || !IsCurrentConnectionPreparation(generation)) return null;

        if (!DnsttSelectionRefresh.IsGenerated(_settings.App.ConfigMode) ||
            SelectedServer?.SourceEntry is not { Dnstt: not null } selected) return null;
        SyncSelectedServerForGeneratedRefresh();
        var binding = DnsttSelectionRefresh.Capture(_settings);
        if (binding == null)
            return HasConflictingDnsttRow(SelectedServer, selected) &&
                DnsttSelectionRefresh.MatchesRegisteredGrant(_settings, selected) ? GeneratedDnsttRowConflict : null;
        // A Connect during an ordinary refresh must not race the old cached credential into
        // the engine. Refuse until the refresh settles; the user can press Connect again.
        if (Subscriptions.Any(row => row.IsRefreshing))
            return GeneratedDnsttRefreshBusyMessage;
        var key = DnsttSelectionRefresh.KeyOf(binding);
        var needsConfirmation = key != null && binding.Active.DnsttRefreshBinding == key;
        if (!needsConfirmation && key != null && _generatedDnsttRefreshKey == key) return null;
        var unavailable = needsConfirmation ? GeneratedDnsttConfirmationRequired : null;
        if (SuperStrictMode) return unavailable;
        var feed = Subscriptions.FirstOrDefault(row => row.Enabled && row.Id == binding.FeedId &&
            SimpleConnectPolicy.SameUrl(row.Url, binding.FeedUrl));
        if (feed == null) return unavailable;

        var applyGeneration = _subscriptionRefreshApplyGeneration;
        var rejections = new SubscriptionCacheUpdate.RejectionScope(_settings.App, Subscriptions.Select(row => row.ToEntry()));
        feed.IsRefreshing = true;
        NotifySubscriptionRefreshState();
        try
        {
            var update = await SubscriptionCacheUpdate.FetchAsync(feed.ToEntry(), _logger, ct, RejectionJournal, rejections);
            if (ct.IsCancellationRequested || !IsCurrentConnectionPreparation(generation) ||
                applyGeneration != _subscriptionRefreshApplyGeneration) return GeneratedDnsttSelectionChanged;
            if (!ReferenceEquals(SelectedServer?.SourceEntry, binding.Active))
            {
                feed.LastRefreshFailed = true;
                return GeneratedDnsttSelectionChanged;
            }
            if (update.Failed)
            {
                // A network failure preserves the last authoritative result for this grant.
                feed.LastRefreshFailed = true;
                _logger.Information("[DnsttSelectionRefresh] Could not refresh the selected DNSTT grant");
                return update.RejectedOption == null ? unavailable : Core.Localization.Strings.UnsupportedServerOption(update.RejectedOption);
            }
            var published = PublishSubscriptionRows([feed], [update], rejections, generatedGrant: binding);
            if (!published.Accepted)
            {
                if (published.GeneratedOutcome is DnsttSelectionRefresh.RefreshOutcome.Missing
                    or DnsttSelectionRefresh.RefreshOutcome.Ambiguous)
                {
                    return GeneratedDnsttBlockMessage(published.GeneratedOutcome);
                }
                return unavailable;
            }
            ApplyDesktopSubscriptionRejections(rejections);
            RebuildSubscriptionPool();
            SaveSettings();
            // The one-shot skip is keyed by the actual saved binding. A failed save above
            // leaves it unset, so the next connect retries and persists again.
            _generatedDnsttRefreshKey = DnsttSelectionRefresh.KeyOf(DnsttSelectionRefresh.Capture(_settings));
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (UnsupportedServerOptionException ex)
        {
            return Core.Localization.Strings.UnsupportedServerOption(ex.Option);
        }
        catch (Exception ex)
        {
            _logger.Warning(
                "[DnsttSelectionRefresh] Generated DNSTT refresh failed ({ExceptionType})",
                ex.GetType().Name);
            return unavailable;
        }
        finally
        {
            ApplyDesktopSubscriptionRejections(rejections);
            feed.IsRefreshing = false;
            NotifySubscriptionRefreshState();
        }
    }

    // The engine owns a detached session. Refresh only newer cache contents from
    // the same enabled registrations, never pending edits to the connection policy.
    private async Task RefreshAutomaticExitFeedsAsync(List<SubscriptionEntry> session, CancellationToken ct)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_disposed || !IsConnected || !AutoPickSelected || _deferSubscriptionRefreshApply) return;
            var registered = _settings.App.Subscriptions.ToLookup(feed => feed.Id);
            var updates = new List<(SubscriptionEntry Target, SubscriptionEntry Source)>();
            foreach (var feed in session)
            {
                if (!feed.Enabled || feed.CacheRejected || string.IsNullOrWhiteSpace(feed.Url) ||
                    registered[feed.Id].Take(2).ToArray() is not [var fresh] || !fresh.Enabled || fresh.CacheRejected ||
                    fresh.Url != feed.Url || fresh.LastRefreshedAt is not { } at || feed.LastRefreshedAt >= at ||
                    fresh.Servers.Count == 0) continue;
                updates.Add((feed, fresh));
            }
            if (updates.Count == 0) return;

            // Resolve and probe on private rows, including their own bound chain hops.
            var copy = SettingsLoader.Copy(new AppSettings
            {
                App = new() { Subscriptions = updates.Select(update => update.Source).ToList() }
            });
            foreach (var (update, fresh) in updates.Zip(copy.App.Subscriptions))
            {
                update.Target.Servers = fresh.Servers;
                update.Target.LastRefreshedAt = fresh.LastRefreshedAt;
                update.Target.LastServerCount = fresh.LastServerCount;
            }
        }, DispatcherPriority.Normal, ct);
    }

    internal async Task RefreshSubscriptionSilentAsync()
    {
        if (!IsConnected || _subRefreshCts != null || !SmpCanRefreshSubscriptions ||
            !IsSubscribeConfig(_settings.App.ConfigMode)) return;

        var enabled = Subscriptions.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url)).ToList();
        if (enabled.Count == 0) return;

        using var refresh = new CancellationTokenSource();
        _subRefreshCts = refresh;
        var ct = refresh.Token;

        try
        {
            _logger.Information("[SubRefresh] Checking {Count} subscription(s)...", enabled.Count);

            await RefreshRegisteredSubscriptionsAsync(enabled, ct);
        }
        catch (Exception)
        {
            _logger.Error("[SubRefresh] Auto-refresh failed");
        }
        finally
        {
            if (ReferenceEquals(_subRefreshCts, refresh)) _subRefreshCts = null;
        }
    }
}
