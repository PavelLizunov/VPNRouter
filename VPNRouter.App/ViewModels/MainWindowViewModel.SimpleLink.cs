using VPNRouter.Core;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private bool _savingSimpleLink;

    internal bool SimpleUsesDirectLink =>
        string.Equals(_settings.App.ConfigMode?.Trim(), "generated", StringComparison.OrdinalIgnoreCase) && Servers.Count > 0;

    internal string SimpleSavedLink
    {
        get
        {
            var app = _settings.App;
            if (SimpleUsesDirectLink)
                return app.SimpleServerLink is { Length: > 0 } link && SelectedServer is { } server &&
                    app.SimpleServerLinkRow == SubscriptionEntry.RowKey(server.SourceEntry) ? link : string.Empty;
            if (!IsSubscribeConfig(app.ConfigMode)) return string.Empty;

            var id = SimpleServerPreference?.FeedId ?? SelectedSubscriptionServer?.SubscriptionId ?? app.ActiveSubscriptionId;
            return Subscriptions.FirstOrDefault(feed => feed.Enabled && feed.Id == id)?.Url
                ?? Subscriptions.FirstOrDefault(feed => feed.Enabled && SimpleConnectPolicy.SameUrl(feed.Url, SmpInput))?.Url
                ?? string.Empty;
        }
    }

    internal readonly record struct SimpleLinkSaveResult(string? Error, string? Notice);

    // The editor owns the draft. The view supplies its lifetime so a cancelled or edited submission
    // cannot publish a late network result to the settings or to a different view.
    internal async Task<string?> SaveSimpleLinkAsync(string input, Func<bool> isCurrent) =>
        (await SaveSimpleLinkDetailedAsync(input, isCurrent)).Error;

    internal async Task<SimpleLinkSaveResult> SaveSimpleLinkDetailedAsync(string input, Func<bool> isCurrent)
    {
        if (SafeMode.Enabled) return new(Strings.ApplyFailed, null);
        if (_savingSimpleLink || !CanSaveSimpleLink()) return new(Strings.SmpLinkSaveBusy, null);
        input = input.Trim();
        var kind = SimpleInputDetector.Classify(input);
        if (kind == SmpInputKind.Invalid || (kind == SmpInputKind.SubscriptionUrl && input.Any(char.IsControl)))
            return new(Strings.SmpLinkInputInvalid, null);

        var choiceUnchanged = CaptureSimpleChoice(out _);
        var generation = _connectionGeneration;
        var applyGeneration = _subscriptionRefreshApplyGeneration;
        var revision = _routingSettingsRevision;
        var wasConnected = IsConnected;
        var settings = _settings;
        _savingSimpleLink = true;
        SubscriptionCacheUpdate.RejectionScope? rejections = null;
        try
        {
            VlessServerEntry? server = null;
            VlessServerEntry[]? pair = null;
            SubscriptionEntry? feed = null;
            var refreshFailed = false;
            ProviderAutoHints.Snapshot? hints = null;
            SubscriptionInputAction action = default;
            if (kind == SmpInputKind.ServerUri)
            {
                if (input.IndexOfAny(['\r', '\n']) >= 0)
                {
                    pair = ServerUriParser.ParseTurnRelayPair(input, out _);
                    if (pair == null) return new(Strings.SmpTurnRelayChainRequired, null);
                    server = pair[^1];
                }
                else
                {
                    if (input.Any(char.IsControl)) return new(Strings.SmpLinkInputInvalid, null);
                    server = ParseSimpleServerLink(input, out var error);
                    if (server == null) return new(error, null);
                }
            }
            else
            {
                if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
                    return new(Strings.SmpLinkInputInvalid, null);

                var registered = Subscriptions.Select(row => row.ToEntry()).ToList();
                action = SimpleConnectPolicy.DecideSubscriptionInput(input, registered);
                if (action == SubscriptionInputAction.Disabled) return new(SubscriptionDisabledMessage, null);
                feed = registered.FirstOrDefault(entry => entry.Enabled && SimpleConnectPolicy.SameUrl(entry.Url, input))
                    ?? new SubscriptionEntry { Name = "simple", Url = input, Enabled = true };
                if (action != SubscriptionInputAction.KeepCached)
                {
                    rejections = new(_settings.App, registered);
                    var update = await SubscriptionCacheUpdate.FetchAsync(feed, _logger, CancellationToken.None, RejectionJournal,
                        rejections);
                    refreshFailed = update.Failed || update.Candidate.Servers.Count == 0;
                    update.Candidate.Name = feed.Name;
                    feed = update.Candidate;
                    hints = update.Hints;
                    if (update.RejectedOption != null && refreshFailed)
                        return new(Strings.UnsupportedServerOption(update.RejectedOption), null);
                }
            }

            bool Current() => isCurrent() && CanSaveSimpleLink() && generation == _connectionGeneration &&
                IsConnected == wasConnected && applyGeneration == _subscriptionRefreshApplyGeneration &&
                revision == _routingSettingsRevision && ReferenceEquals(settings, _settings) && choiceUnchanged();
            if (!Current()) return new(Strings.SmpLinkSaveStale, null);
            if (refreshFailed) return new(Strings.SyncEmpty, null);
            if (server != null && input == SimpleSavedLink ||
                feed != null && action == SubscriptionInputAction.KeepCached && SimpleConnectPolicy.SameUrl(input, SimpleSavedLink))
                return new(null, Strings.SmpLinkAlreadySaved);

            var candidate = SnapshotDesktopSettings();
            if (server != null)
            {
                var conflict = PrepareManualLink(server, pair, out var existingRow, out var newHop);
                if (conflict != null) return new(conflict, null);

                candidate.App.ConfigMode = "generated";
                candidate.App.SubscriptionPreference = null;
                if (newHop != null) candidate.Vless.Servers.Add(newHop);
                if (existingRow != null)
                {
                    var pastedName = server.Name;
                    // The detached snapshot preserves the order of the editable Servers list.
                    server = candidate.Vless.Servers.Where(row => !row.IsRetiredDnsTunnel())
                        .ElementAt(Servers.IndexOf(existingRow));
                    if (string.IsNullOrWhiteSpace(server.Name)) server.Name = pastedName;
                }
                else
                    candidate.Vless.Servers.Add(server);
                candidate.Vless.ActiveServer = server.Name ?? string.Empty;
                candidate.Vless.ActiveServerRow = candidate.Vless.Servers.Count > 1
                    ? SubscriptionEntry.RowKey(server) : null;
                SetLegacyManualServer(candidate.Vless, server);
                RememberSimpleDirectLink(candidate.App, server, input, pair != null);
            }
            else
            {
                SelectSavedSimpleFeed(candidate, feed!, action);
                if (rejections?.RejectedProjection() is { } previousCache)
                {
                    rejections.Retire(candidate, candidate.App.Subscriptions);
                    previousCache.RemoveMirrors(candidate.Vless, rejections.RetainedProjection(candidate.App, candidate.App.Subscriptions));
                }
            }

            var before = SettingsLoader.GetSubmittedRevision(settings);
            var rows = Servers.ToArray();
            BackupConfigFile();
            if (!_settingsStore.TrySave(candidate, AppPaths.ConfigYamlPath, write =>
                {
                    if (SafeMode.Enabled || !Current() || !rows.SequenceEqual(Servers) ||
                        before != SettingsLoader.GetSubmittedRevision(settings)) return false;
                    write();
                    return true;
                })) return new(SafeMode.Enabled ? Strings.ApplyFailed : Strings.SmpLinkSaveStale, null);
            PublishSavedSimpleLink(candidate, input, server != null);
            ProviderAutoHints.Shared.Publish(hints);
            if (server != null)
            {
                _consumedServerInput = input;
                _consumedServerEntry = SelectedServer?.SourceEntry;
            }
            var loadedCount = server != null ? 1 :
                (feed?.Servers.Count(s => !s.IsTurnRelay && !s.IsRetiredDnsTunnel()) ?? SmpSelectableServerCount);
            var countLabel = Strings.SmpKindServers(loadedCount);
            var notice = wasConnected
                ? Strings.SmpLinkSavedConnected(countLabel)
                : Strings.SmpLinkSavedLoaded(countLabel);
            return new(null, notice);
        }
        catch (UnsupportedServerOptionException ex)
        {
            return new(Strings.UnsupportedServerOption(ex.Option), null);
        }
        catch (Exception ex)
        {
            _logger.Warning("[Simple] Link save failed ({ErrorType})", ex.GetType().Name);
            return new(Strings.ApplyFailed, null);
        }
        finally
        {
            _savingSimpleLink = false;
            if (rejections != null) ApplyDesktopSubscriptionRejections(rejections);
        }
    }

    private bool CanSaveSimpleLink() => !_disposed && (IsSimpleMode || IsSubscribeMode) &&
        !SimpleCtaIsConnecting && !_isReconnecting && !SmpSubscriptionsRefreshing;

    private static void SelectSavedSimpleFeed(AppSettings settings, SubscriptionEntry feed, SubscriptionInputAction action)
    {
        var app = settings.App;
        var preference = SubscriptionServerPreference.For(app);
        var keepSelection = IsSubscribeConfig(app.ConfigMode) &&
            (preference?.FeedId ?? app.ActiveSubscriptionId) == feed.Id;
        var keepRetiredSelection = IsSubscribeConfig(app.ConfigMode) &&
            VlessServersResolver.FindRetiredSubscriptionSelection(app, settings.Vless.ActiveServer) is { } retired &&
            (retired.Feed?.Id == feed.Id || retired.Feed == null && SimpleConnectPolicy.SameUrl(app.SubscriptionUrl, feed.Url));
        var selected = keepSelection && preference != null ? preference.Preferred(app, [feed])?.Server
            : keepSelection ? feed.FindExactRow(app.ActiveSubscriptionServer, app.ActiveSubscriptionRow) : null;
        if (selected == null || selected.IsTurnRelay || selected.IsRetiredDnsTunnel())
            selected = keepSelection && preference != null ? null :
                feed.Servers.FirstOrDefault(row => !row.IsTurnRelay && !row.IsRetiredDnsTunnel());

        if (action == SubscriptionInputAction.Replace) app.Subscriptions.Add(feed);
        else if (action == SubscriptionInputAction.KeepAndRefresh)
            app.Subscriptions[app.Subscriptions.FindIndex(entry => entry.Id == feed.Id)] = feed;
        if (keepRetiredSelection) return;
        if (!keepSelection) app.SubscriptionPreference = null;

        app.ConfigMode = "subscribe";
        app.ActiveSubscriptionId = feed.Id;
        app.ActiveSubscriptionSuggested = app.SubscriptionPreference == null && selected?.Awg != null;
        app.ActiveSubscriptionServer = selected?.Name ?? string.Empty;
        app.ActiveSubscriptionRow = selected == null ? (keepSelection ? preference?.RowKey : null) : SubscriptionEntry.RowKey(selected);
    }

    private static void RememberSimpleDirectLink(AppConfig app, VlessServerEntry server, string input, bool isPair = false)
    {
        // A legacy/manual edit of the row invalidates its original link without changing the usable server.
        app.SimpleServerLink = !isPair && input.Any(char.IsControl) ? null : input;
        app.SimpleServerLinkRow = app.SimpleServerLink == null ? null : SubscriptionEntry.RowKey(server);
    }

    private void PublishSavedSimpleLink(AppSettings candidate, string input, bool direct)
    {
        _settings = candidate;
        var loading = _isLoadingUI;
        _isLoadingUI = true;
        try
        {
            IsSubscribeMode = !direct;
            IsVlessMode = direct;
            if (direct)
            {
                SmpFormExpanded = false;
                LoadServersIntoUI();
            }
            else
            {
                SelectedSubscriptionServer = null;
                LoadSubscriptionsIntoUI();
            }
            SmpInput = input;
        }
        finally { _isLoadingUI = loading; }

        RefreshBackgroundProbeConfigSnapshot();
        MarkRoutingSettingsChanged();
        RefreshActiveIndicator();
        RaiseSimpleHomeProps();
    }
}
