using System.Text;
using System.Text.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Headless.Features;
using VPNRouter.Headless.Protocol;
using VPNRouter.Headless.Storage;

namespace VPNRouter.Headless.Tests;

public static class SubscriptionRefreshChecks
{
    private const string FreshBody = "ss://aes-256-gcm:synthetic-password@192.0.2.8:443#fresh";
    private const string RejectedBody = """
        {"outbounds":[{"type":"vless","tag":"old-target","server":"exit.invalid","server_port":443,
        "uuid":"00000000-0000-4000-8000-000000000001","detour":"missing-private-hop"}]}
        """;

    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "vpnrouter-refresh-" + Guid.NewGuid().ToString("N"));
        var previousHttp = SubscriptionFetcher.Http;
        try
        {
            foreach (var scenario in new[] { "http", "transport", "empty", "invalid", "cancel", "partial", "success", "none" })
                await CheckAsync(Path.Combine(root, scenario), scenario);
            foreach (var scenario in new[] { "rotated", "strict-rotated", "removed", "invalid-native" })
                await CheckRequiredDetourAsync(Path.Combine(root, "detour-" + scenario), scenario);
            await CheckRejectedChainAsync(Path.Combine(root, "chain"), refreshAll: false);
            await CheckRejectedChainAsync(Path.Combine(root, "chain-batch"), refreshAll: true);
            await CheckRetiredTransportAsync(Path.Combine(root, "retired-transport"));
            await CheckRetiredPinDuringSuccessfulRefreshAsync(Path.Combine(root, "retired-chain-name"));
            await CheckManualFallbackWithRetiredCacheAsync(Path.Combine(root, "retired-cache-fallback"), mirror: false);
            await CheckManualFallbackWithRetiredCacheAsync(Path.Combine(root, "retired-mirror-fallback"), mirror: true);
            await CheckManualFallbackWithRetiredCacheAsync(Path.Combine(root, "retired-mirror-legacy-name"),
                mirror: true, legacyName: true);
            await CheckGeneratedMirrorAsync(Path.Combine(root, "generated-mirror"));
            await CheckGeneratedMirrorAsync(Path.Combine(root, "independent-ws-scalar"), ScalarProfile.WebSocket);
            await CheckGeneratedMirrorAsync(Path.Combine(root, "independent-tls-scalar"), ScalarProfile.Tls);
            await CheckGeneratedMirrorAsync(Path.Combine(root, "legacy-generated-mirror"), layout: CacheLayout.Legacy);
            await CheckGeneratedMirrorAsync(Path.Combine(root, "same-url-legacy-mirror"), layout: CacheLayout.SameUrl);
            await CheckExplicitScalarSelectAsync(Path.Combine(root, "explicit-scalar"));
            await CheckRejectedAliasGenerationsAsync(Path.Combine(root, "alias-generations"));
            await CheckUnavailablePinAsync(Path.Combine(root, "unavailable-pin"), legacy: false);
            await CheckUnavailablePinAsync(Path.Combine(root, "unavailable-legacy-pin"), legacy: true);
            foreach (var scenario in new[] { "mixed", "mixed-batch-failed", "all-rejected", "transient" })
                await CheckVlessSecurityRefreshAsync(Path.Combine(root, "vless-security-" + scenario), scenario);
            foreach (var scenario in new[] { "mixed", "all-rejected", "transient", "later-failure", "targeted", "disabled", "success", "detour" })
                await CheckSameUrlRefreshAsync(Path.Combine(root, "same-url-" + scenario), scenario);
            foreach (var scenario in new[] { "success", "rejected", "transient" })
                await CheckLegacyRefreshAsync(Path.Combine(root, "legacy-" + scenario), scenario);
            await CheckLegacyRefreshAsync(Path.Combine(root, "legacy-scalar-only"), "rejected", scalarOnly: true);
            await CheckStaleSameUrlResultAsync(Path.Combine(root, "newer-rejected"), rejectNewer: true);
            await CheckStaleSameUrlResultAsync(Path.Combine(root, "newer-valid"), rejectNewer: false);
            Console.WriteLine("[SubscriptionRefreshChecks] Offline refresh and persistence scenarios passed");
        }
        finally
        {
            SubscriptionFetcher.Http = previousHttp;
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task CheckAsync(string dir, string scenario)
    {
        const string safeMessage = "Subscription refresh failed or returned no usable servers. Cached servers were kept.";
        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        settings.App.Subscriptions = scenario == "none" ? new() : new() { Entry("first") };
        if (scenario == "partial") settings.App.Subscriptions.Add(Entry("second"));
        if (scenario == "transport")
        {
            settings.App.ConfigMode = "subscribe";
            settings.App.ActiveSubscriptionServer = settings.Vless.ActiveServer = "cached";
        }
        storage.SaveSettings(settings, storage.CurrentRevision);
        var before = File.ReadAllBytes(storage.ConfigPath);
        var revision = storage.CurrentRevision;
        using var cancellation = new CancellationTokenSource();
        SubscriptionFetcher.Http = new RefreshHttp((request, ct) =>
        {
            if (scenario == "cancel")
            {
                cancellation.Cancel();
                ct.ThrowIfCancellationRequested();
            }
            if (scenario == "transport")
                throw new HttpRequestException("Synthetic provider failure: https://fixture.invalid/private-token");
            var body = scenario switch
            {
                "empty" => "",
                "invalid" => "not a subscription",
                _ => FreshBody
            };
            var status = scenario == "http" || (scenario == "partial" && request.Uri.AbsolutePath == "/second") ? 503 : 200;
            return Task.FromResult(Reply(body, status));
        });
        var session = new FakeRouterSession { State = "connected" };
        await using var backend = new RouterBackend(session, dir);
        await using var handler = new RouterBackendHandler(backend);
        var dispatcher = new ProtocolDispatcher(handler);
        var response = await dispatcher.DispatchAsync(new ProtocolRequest(1, "refresh-1", "subscriptions.refresh",
            JsonSerializer.SerializeToElement(new { revision })), cancellation.Token);
        using var frame = JsonDocument.Parse(response.ToUtf8Bytes());
        var wire = frame.RootElement;
        Assert(wire.GetProperty("id").GetString() == "refresh-1", "Response must retain the request identity");
        if (scenario is "success" or "none")
        {
            Assert(wire.TryGetProperty("result", out _), $"{scenario}: valid refresh or no targets must succeed");
            if (scenario == "success")
            {
                Assert(storage.GetSettings().App.Subscriptions[0].Servers.Single().Name == "fresh", "Fresh servers must persist");
                Assert(session.ApplyCallCount == 1, "Successful refresh must apply the committed candidate");
            }
        }
        else
        {
            var error = wire.GetProperty("error");
            var cancelled = scenario == "cancel";
            Assert(error.GetProperty("code").GetString() == (cancelled ? "cancelled" : "subscription_refresh_failed"),
                "Failure must expose the structured code; caller cancellation takes precedence");
            Assert(error.GetProperty("message").GetString() == (cancelled ? "The operation was cancelled." : safeMessage),
                "Wire message must be fixed and contain no provider input");
            Assert(before.SequenceEqual(File.ReadAllBytes(storage.ConfigPath)), "Failure must preserve exact cached settings");
            Assert(storage.CurrentRevision == revision, "Failure must preserve the configuration revision");
            Assert(session.ApplyCallCount == 0, "Failure must not reapply the active connection");
            Assert(session.State == "connected", "Failure must preserve the active session");
            if (scenario == "transport")
            {
                var reloaded = new ConfigStorage(dir).GetSettings();
                Assert(reloaded.App.ConfigMode == "subscribe" && reloaded.App.ActiveSubscriptionServer == "cached"
                    && VlessServersResolver.Resolve(reloaded).Single().Name == "cached",
                    "The last usable subscription and selection must survive a network failure and reload");
            }
        }
    }

    private static async Task CheckRequiredDetourAsync(string dir, string scenario)
    {
        const string user = "00000000-0000-4000-8000-000000000001";
        const string direct = $"vless://{user}@exit.invalid:443?security=none#node";
        static string Target(string id) => $"vless://{user}@exit.invalid:443?security=none&detour={id}#node";
        static string Hop(string id, int port) => $"vless://{user}@entry.invalid:{port}?security=none&outbound={id}#via";
        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        var target = ServerUriParser.Parse(Target("old"));
        var source = Entry("selected");
        source.Servers = [ServerUriParser.Parse(direct), target, ServerUriParser.Parse(Hop("old", 443))];
        var unrelated = Entry("unrelated-rejected");
        settings.App.Subscriptions = scenario == "rotated" ? [source, unrelated] : [source];
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionId = source.Id;
        settings.App.ActiveSubscriptionServer = target.Name;
        settings.App.ActiveSubscriptionRow = SubscriptionEntry.RowKey(target);
        if (scenario == "strict-rotated")
            settings.App.SubscriptionPreference = new() { FeedId = source.Id, RowKey = settings.App.ActiveSubscriptionRow };
        storage.SaveSettings(settings, storage.CurrentRevision);
        var revision = storage.CurrentRevision;
        var original = File.ReadAllBytes(storage.ConfigPath);
        var updated = scenario == "rotated";
        var body = scenario is "rotated" or "strict-rotated" ? string.Join("\n", direct, Target("fresh"), Hop("fresh", 8443))
            : scenario == "removed" ? direct : RejectedBody;
        SubscriptionFetcher.Http = new RefreshHttp((request, _) => Task.FromResult(Reply(
            request.Uri.AbsoluteUri == unrelated.Url ? RejectedBody : body)));
        var session = new FakeRouterSession { State = "connected" };
        await using var handler = new RouterBackendHandler(new RouterBackend(session, dir));
        var dispatcher = new ProtocolDispatcher(handler);
        var response = await dispatcher.DispatchAsync(new(1, "refresh", "subscriptions.refresh",
            JsonSerializer.SerializeToElement(new { revision, id = source.Id })), CancellationToken.None);

        Assert(session.State == "connected" && session.DisconnectCallCount == 0, "The current session must stay connected");
        Assert(session.ApplyCallCount == (updated ? 1 : 0), "Only a usable selected chain may reach Apply");
        if (scenario == "invalid-native")
        {
            Assert(response.Error?.Code == "subscription_chain_unsupported", "A confirmed parser rejection must evict the feed");
            var reopened = new ConfigStorage(dir).GetSettings();
            Assert(reopened.App.Subscriptions.Single().Servers.Count == 0, "Reopening must not revive a rejected registration");
            VlessServersResolver.Resolve(reopened);
            Assert(!reopened.Vless.GetActiveServers().Any(s => s.Server == target.Server || s.OutboundId == "old"),
                "Neither a direct sibling nor its former hop may recover from the rejected feed");
            return;
        }
        if (updated) Assert(response.Error == null, "A single replacement chain should be accepted");
        else Assert(response.Error?.Code == "subscription_refresh_failed" && storage.CurrentRevision == revision &&
            original.SequenceEqual(File.ReadAllBytes(storage.ConfigPath)), "Rejection must preserve the exact recovery file");
        var saved = new ConfigStorage(dir).GetSettings();
        VlessServersResolver.Resolve(saved);
        var active = saved.Vless.GetActiveServers();
        Assert(active.Count == 2 && active[0].DetourVia == (updated ? "fresh" : "old") &&
            active[0].DetourVia == active[1].OutboundId && active[1].Port == (updated ? 8443 : 443),
            "Recovery must select the registered detour even with an identical direct sibling first");
        if (!updated) return;

        var rejected = await dispatcher.DispatchAsync(new(1, "reject-other", "subscriptions.refresh",
            JsonSerializer.SerializeToElement(new { revision = storage.CurrentRevision, id = unrelated.Id })), CancellationToken.None);
        Assert(rejected.Error?.Code == "subscription_chain_unsupported" && session.ApplyCallCount == 1,
            "Rejecting an unrelated feed must not apply or change the working tunnel");
        Assert(new ConfigStorage(dir).GetSettings().App.SubscriptionPreference == null,
            "An unrelated rejection must not promote a working detour to a strict pin");

        body = string.Join("\n", direct, Target("second"), Hop("second", 9443));
        var rotatedAgain = await dispatcher.DispatchAsync(new(1, "refresh-again", "subscriptions.refresh",
            JsonSerializer.SerializeToElement(new { revision = storage.CurrentRevision, id = source.Id })), CancellationToken.None);
        Assert(rotatedAgain.Error == null && session.ApplyCallCount == 2, "A second legacy rotation must reach Apply");
        saved = new ConfigStorage(dir).GetSettings();
        VlessServersResolver.Resolve(saved);
        active = VlessServersResolver.GetActiveServers(saved);
        Assert(saved.App.SubscriptionPreference == null && active.Count == 2 &&
            active[0].DetourVia == "second" && active[1].OutboundId == "second" && active[1].Port == 9443,
            "The second rotation must persist the selected target and its hop without promoting the legacy selection to a pin");

        var listed = await dispatcher.DispatchAsync(new(1, "list", "servers.list", JsonSerializer.SerializeToElement(new { })),
            CancellationToken.None);
        using var list = JsonDocument.Parse(listed.ToUtf8Bytes());
        var siblings = list.RootElement.GetProperty("result").GetProperty("items").EnumerateArray()
            .Where(row => row.GetProperty("source").GetString() == "subscription" &&
                row.GetProperty("subscriptionId").GetString() == source.Id && row.GetProperty("name").GetString() == "node")
            .ToArray();
        Assert(siblings.Length == 2 && !siblings[0].GetProperty("selected").GetBoolean() && siblings[1].GetProperty("selected").GetBoolean(),
            "Only the registered chained row should be selected when a direct sibling shares its name");
        var directId = siblings[0].GetProperty("id").GetString();
        var selection = await dispatcher.DispatchAsync(new(1, "select", "servers.select",
            JsonSerializer.SerializeToElement(new { revision = storage.CurrentRevision, id = directId })), CancellationToken.None);
        Assert(selection.Error == null, "An explicit choice of the direct sibling must supersede the detour");
        saved = new ConfigStorage(dir).GetSettings();
        VlessServersResolver.Resolve(saved);
        Assert(saved.Vless.GetActiveServers().Single().DetourVia.Length == 0, "The explicit direct choice must survive reload");
    }

    private static async Task CheckRejectedChainAsync(string dir, bool refreshAll)
    {
        static VlessServerEntry Flattened() => new()
        {
            Name = "old-target", Server = "exit.invalid", Port = 443, Security = "tls",
            Tls = new VlessTlsConfig { Enabled = true, ServerName = "exit.invalid" },
            Transport = new VlessTransportConfig { Type = "ws", Path = "/fixture" },
            Uuid = "00000000-0000-4000-8000-000000000001"
        };

        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        var rejected = Entry("rejected");
        rejected.Servers = [Flattened()];
        var other = Entry("other");
        other.Url = "https://fixture.invalid/REJECTED";
        other.Enabled = refreshAll;
        var shared = other.Servers.Single();
        var alias = Entry("alias");
        alias.Url = rejected.Url;
        alias.Enabled = !refreshAll;
        alias.UserInfo = "alias quota";
        var aliasRow = new VlessServerEntry { Name = "old-alias", Server = "old-alias.invalid" };
        alias.Servers = [aliasRow, shared];
        alias.LastServerCount = alias.Servers.Count;
        var manual = new VlessServerEntry { Name = "manual", Server = "manual.invalid" };
        var sameName = new VlessServerEntry { Name = "old-target", Server = "other-manual.invalid" };
        settings.App.Subscriptions = [other, rejected, alias];
        settings.App.ConfigMode = "subscribe";
        settings.App.SubscriptionUrl = refreshAll ? other.Url : rejected.Url;
        settings.App.SubscriptionServers = refreshAll ? Entry("other").Servers : [Flattened()];
        settings.App.ActiveSubscriptionServer = settings.Vless.ActiveServer = "old-target";
        var renamed = Flattened();
        renamed.Name = "renamed copy";
        settings.Vless.Servers = [Flattened(), renamed, aliasRow, manual, sameName, shared];
        // Older settings mirrored the selected row here without its TLS or transport fields.
        settings.Vless.Server = rejected.Servers[0].Server;
        settings.Vless.Port = rejected.Servers[0].Port;
        settings.Vless.Uuid = rejected.Servers[0].Uuid;
        settings.Vless.Security = rejected.Servers[0].Security;
        settings.App.StrictDns = true;
        storage.SaveSettings(settings, storage.CurrentRevision);

        var requests = new List<string>();
        SubscriptionFetcher.Http = new RefreshHttp((request, _) =>
        {
            requests.Add(request.Uri.AbsolutePath);
            var body = request.Uri.AbsolutePath == "/rejected" ? RejectedBody :
                "ss://aes-256-gcm:synthetic-password@192.0.2.8:443#staged";
            return Task.FromResult(Reply(body));
        });
        var response = await DispatchRefreshAsync(dir, storage.CurrentRevision, refreshAll ? null : rejected.Id);
        using var frame = JsonDocument.Parse(response.ToUtf8Bytes());
        var error = frame.RootElement.GetProperty("error");
        Assert(error.GetProperty("code").GetString() == "subscription_chain_unsupported", "Expected an unsupported-chain error");
        Assert(error.GetProperty("message").GetString() == "The subscription uses an unsupported proxy chain. Its cached servers were removed.",
            "The rejection must explain eviction without exposing provider data");
        Assert(requests.SequenceEqual(refreshAll ? new[] { "/REJECTED", "/rejected" } : new[] { "/rejected" }),
            "The fixture must reach the rejected feed through the requested refresh path");

        var reloaded = new ConfigStorage(dir).GetSettings();
        var purged = reloaded.App.Subscriptions.Single(s => s.Id == rejected.Id);
        var purgedAlias = reloaded.App.Subscriptions.Single(s => s.Id == alias.Id);
        var kept = reloaded.App.Subscriptions.Single(s => s.Id == other.Id);
        Assert(purged.Servers.Count == 0 && purged.LastServerCount == 0 && purged.Enabled && purged.Url == rejected.Url,
            "Reload must retain the subscription registration and evict its historical rows");
        Assert(purgedAlias.Servers.Count == 0 && purgedAlias.LastServerCount == 0
            && purgedAlias.Name == alias.Name && purgedAlias.Url == rejected.Url && purgedAlias.Enabled == alias.Enabled
            && purgedAlias.UserInfo == alias.UserInfo, "Reload must evict the duplicate cache and retain its registration");
        var legacy = reloaded.App.SubscriptionServers;
        Assert(refreshAll ? legacy.Single().Server == other.Servers.Single().Server : legacy.Count == 0,
            "Reload must keep a different feed's legacy cache and evict the rejected feed's mirror");
        Assert(reloaded.Vless.Servers.Select(s => s.Server).SequenceEqual(new[] { manual.Server, sameName.Server, shared.Server }),
            "Evict all flattened copies, including a renamed copy, but preserve independent and shared rows");
        Assert(string.IsNullOrEmpty(reloaded.Vless.Server) && string.IsNullOrEmpty(reloaded.Vless.Uuid),
            "The scalar fallback must not retain the evicted destination and credentials");
        Assert(kept.Enabled == other.Enabled && kept.Servers.Single().Server == other.Servers.Single().Server
            && kept.LastRefreshedAt == other.LastRefreshedAt && reloaded.App.StrictDns,
            "Eviction must preserve the other feed's saved state and unrelated settings");
        var active = refreshAll ? kept.Servers.Single().Name : manual.Name;
        var mode = refreshAll ? "subscribe" : "generated";
        Assert(reloaded.App.ConfigMode == mode, $"Rejected chain: expected {mode} mode after reload");
        Assert(reloaded.App.ActiveSubscriptionServer == (refreshAll ? active : string.Empty),
            $"Rejected chain: wrong subscription selection after reload in {mode} mode");
        Assert(reloaded.Vless.ActiveServer == active, $"Rejected chain: wrong active server after reload in {mode} mode");
        var journal = new SubscriptionRejectionJournal(storage.ConfigPath);
        var resolved = VlessServersResolver.Resolve(reloaded);
        Assert(resolved.Any(s => s.Name == active) && resolved.All(s => s.Server != "exit.invalid" && s.Server != aliasRow.Server),
            "Offline selection after restart must not return the historical direct target");
        Assert(journal.CaptureAdmission(reloaded)() && VlessServersResolver.GetActiveServers(reloaded).Any(row => row.Name == active),
            "A fresh reader must admit the surviving selected route, not an evicted mirror");
    }

    private static async Task CheckLegacyRefreshAsync(string dir, string scenario, bool scalarOnly = false)
    {
        const string url = "https://fixture.invalid/legacy-feed";
        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        var old = new VlessServerEntry
        {
            Name = "old-target", OutboundId = "subscription-exit", Server = "exit.invalid",
            Port = 443, Uuid = "00000000-0000-4000-8000-000000000001"
        };
        var manual = new VlessServerEntry { Name = "manual", Server = "manual.invalid" };
        settings.App.Subscriptions = [];
        settings.App.SubscriptionUrl = url;
        settings.App.SubscriptionServers = [old];
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionServer = settings.Vless.ActiveServer = old.Name;
        settings.Vless.Servers = scalarOnly ? [] : [old, manual];
        settings.Vless.Server = old.Server;
        settings.Vless.Port = old.Port;
        settings.Vless.Uuid = old.Uuid;
        settings.App.StrictDns = true;
        storage.SaveSettings(settings, storage.CurrentRevision);
        var before = File.ReadAllBytes(storage.ConfigPath);
        var revision = storage.CurrentRevision;

        var requests = new List<string>();
        var body = scenario == "rejected" ? RejectedBody : FreshBody;
        var status = scenario == "transient" ? 503 : 200;
        SubscriptionFetcher.Http = new RefreshHttp((request, _) =>
        {
            requests.Add(request.Uri.OriginalString);
            return Task.FromResult(Reply(body, status));
        });
        var response = await DispatchRefreshAsync(dir, revision);
        Assert(requests.SequenceEqual(new[] { url }), "Refresh-all must fetch the exact legacy URL once");

        var reopened = new ConfigStorage(dir);
        var reloaded = reopened.GetSettings();
        if (scalarOnly)
        {
            Assert(response.Error?.Code == "subscription_chain_unsupported" &&
                reloaded.App.Subscriptions.Single().Servers.Count == 0 && reloaded.App.SubscriptionServers.Count == 0 &&
                reloaded.Vless.Servers.Count == 0 && string.IsNullOrEmpty(reloaded.Vless.Server) &&
                reloaded.Vless.GetEffectiveServers().Count == 0,
                "A rejected tagged row must not return through the legacy scalar after reopening an empty list");
            return;
        }
        Assert(reloaded.App.SubscriptionUrl == url && reloaded.App.StrictDns && reloaded.Vless.Servers.Any(s => s.Server == manual.Server),
            "Refresh must preserve the legacy URL, manual profile and unrelated settings");
        if (scenario == "transient")
        {
            Assert(response.Error?.Code == "subscription_refresh_failed" && reopened.CurrentRevision == revision
                && before.SequenceEqual(File.ReadAllBytes(reopened.ConfigPath)), "A transient legacy failure must keep the exact saved file");
            Assert(reloaded.App.Subscriptions.Count == 0 && reloaded.App.SubscriptionServers.Single().Server == old.Server
                && reloaded.App.ConfigMode == "subscribe" && reloaded.App.ActiveSubscriptionServer == old.Name
                && reloaded.Vless.ActiveServer == old.Name && reloaded.Vless.Server == old.Server && reloaded.Vless.Uuid == old.Uuid,
                "The legacy cache, scalar and selection must survive a transient failure");
            return;
        }

        var feed = reloaded.App.Subscriptions.Single();
        Assert(feed.Enabled && feed.Url == url && reloaded.App.SubscriptionServers.Count == 0,
            "A definitive legacy refresh must save the registration and retire its old cache");
        if (scenario == "success")
        {
            Assert(response.Error == null && feed.Servers.Single().Name == "fresh" && feed.LastServerCount == 1
                && reloaded.App.ConfigMode == "subscribe" && reloaded.App.ActiveSubscriptionServer == "fresh"
                && reloaded.Vless.ActiveServer == "fresh" && VlessServersResolver.Resolve(reloaded).Single().Name == "fresh",
                "The fresh legacy result and subscription selection must survive a restart");
            body = RejectedBody;
            response = await DispatchRefreshAsync(dir, reopened.CurrentRevision);
            Assert(requests.SequenceEqual(new[] { url, url }), "The next refresh must fetch the same registered legacy URL");
            reloaded = new ConfigStorage(dir).GetSettings();
        }
        var rejected = reloaded.App.Subscriptions.Single();
        Assert(response.Error?.Code == "subscription_chain_unsupported" && rejected.Id == feed.Id && rejected.Url == url
            && rejected.Servers.Count == 0 && rejected.LastServerCount == 0 && reloaded.App.SubscriptionServers.Count == 0,
            "Legacy rejection must be visible and its historical feed cache must be empty after restart");
        Assert(reloaded.Vless.Servers.Single().Server == manual.Server && string.IsNullOrEmpty(reloaded.Vless.Server)
            && string.IsNullOrEmpty(reloaded.Vless.Uuid) && reloaded.App.StrictDns, "Superseded mirrors must not outlive the legacy cache");
        Assert(reloaded.App.ConfigMode == "generated" && reloaded.App.ActiveSubscriptionServer == string.Empty
            && reloaded.Vless.ActiveServer == manual.Name && VlessServersResolver.Resolve(reloaded).Single().Server == manual.Server,
            "Legacy rejection must select the surviving manual server");
    }

    private static async Task CheckRejectedAliasGenerationsAsync(string dir)
    {
        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        var disabled = Entry("disabled");
        disabled.Enabled = false;
        disabled.LastRefreshedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        var enabled = Entry("enabled");
        enabled.Url = disabled.Url;
        enabled.LastRefreshedAt = disabled.LastRefreshedAt.Value.AddMinutes(1);
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [disabled, enabled];
        storage.SaveSettings(settings, storage.CurrentRevision);

        var journal = new SubscriptionRejectionJournal(storage.ConfigPath);
        var admitted = journal.CaptureAdmission(storage.GetSettings());
        Assert(admitted(), "The enabled generation must be admissible before the targeted refresh");
        SubscriptionFetcher.Http = new RefreshHttp((_, _) => Task.FromResult(Reply(RejectedBody)));

        var response = await DispatchRefreshAsync(dir, storage.CurrentRevision, disabled.Id);
        Assert(response.Error?.Code == "subscription_chain_unsupported", "The disabled registration must report the rejection");
        Assert(storage.GetSettings().App.Subscriptions.All(feed => feed.CacheRejected && feed.Servers.Count == 0),
            "The targeted refresh must retire both same-URL caches");
        Assert(journal.IsCacheRevoked(disabled.Url, disabled.LastRefreshedAt) &&
            journal.IsCacheRevoked(enabled.Url, enabled.LastRefreshedAt) && !admitted(),
            "Every evicted generation, including the enabled one already admitted by another reader, must be revoked");
    }

    private enum ScalarProfile { Mirror, WebSocket, Tls }
    private enum CacheLayout { Registered, Legacy, SameUrl }

    private static async Task CheckGeneratedMirrorAsync(string dir, ScalarProfile scalarProfile = ScalarProfile.Mirror,
        CacheLayout layout = CacheLayout.Registered)
    {
        var security = scalarProfile == ScalarProfile.Tls ? "none" : "tls";
        var link = $"vless://00000000-0000-4000-8000-000000000001@exit.invalid:443?security={security}&type=ws";
        var source = Entry("rejected");
        var registered = ServerUriParser.Parse(link + "&path=%2Ffeed#feed");
        source.Servers = [registered];
        var mirror = ServerUriParser.Parse(link + "&path=%2Ffeed#renamed");
        var settings = new AppSettings().EnsureSane();
        settings.App.ConfigMode = "generated";
        if (layout != CacheLayout.Registered)
        {
            settings.App.SubscriptionUrl = source.Url;
            settings.App.SubscriptionServers = [registered];
        }
        if (layout == CacheLayout.SameUrl)
        {
            source.Servers = [ServerUriParser.Parse(FreshBody)];
            source.LastRefreshedAt = DateTimeOffset.UtcNow;
        }
        if (layout != CacheLayout.Legacy) settings.App.Subscriptions = [source];
        settings.Vless.Servers = [mirror];
        settings.Vless.ActiveServer = mirror.Name;
        settings.Vless.ActiveServerRow = SubscriptionEntry.RowKey(mirror);
        settings.Vless.Server = mirror.Server;
        settings.Vless.Uuid = mirror.Uuid;
        settings.Vless.Port = mirror.Port;
        settings.Vless.Security = mirror.Security;
        if (scalarProfile == ScalarProfile.WebSocket)
        {
            var separate = ServerUriParser.Parse(link + "&path=%2Fmanual#manual");
            settings.Vless.Tls = separate.Tls;
            settings.Vless.Transport = separate.Transport;
        }
        else if (scalarProfile == ScalarProfile.Tls)
        {
            settings.Vless.Security = "tls";
            settings.Vless.Tls = new() { Enabled = true };
        }
        var scalarBefore = settings.Vless.GetLegacyScalarServer()!;

        var storage = new ConfigStorage(dir);
        storage.SaveSettings(settings, storage.CurrentRevision);
        var journal = new SubscriptionRejectionJournal(storage.ConfigPath);
        var capturedBeforeRejection = journal.CaptureAdmission(storage.GetSettings());
        Assert(capturedBeforeRejection(), "The configured mirror must be admitted before its source rejects it");
        SubscriptionFetcher.Http = new RefreshHttp((_, _) => Task.FromResult(Reply(RejectedBody)));
        var response = await DispatchRefreshAsync(dir, storage.CurrentRevision, layout == CacheLayout.Legacy ? null : source.Id);
        Assert(response.Error?.Code == "subscription_chain_unsupported", "The mirror source must be rejected");
        Assert(!capturedBeforeRejection(), "An older snapshot must not be allowed to start the retired mirror");

        var reopened = new ConfigStorage(dir).GetSettings();
        Assert(reopened.Vless.Servers.Count == 0 && reopened.App.Subscriptions.Single().CacheRejected,
            "The saved list mirror must be evicted");
        var resolved = VlessServersResolver.Resolve(reopened);
        var admitted = journal.CaptureAdmission(reopened);
        Assert(scalarProfile != ScalarProfile.Mirror ? admitted() &&
            SubscriptionEntry.OutboundKey(resolved.Single()) == SubscriptionEntry.OutboundKey(scalarBefore)
            : resolved.Count == 0 && VlessServersResolver.GetActiveServers(reopened).Count == 0,
            "Reopening must admit the independent scalar route only, never the retired projection");
    }

    private static async Task CheckRetiredTransportAsync(string dir)
    {
        var storage = new ConfigStorage(dir);
        var retired = new VlessServerEntry { Name = "node", Server = "retired.invalid", Protocol = "dns-tunnel" };
        var supported = ServerUriParser.Parse("vless://00000000-0000-4000-8000-000000000001@supported.invalid:443?security=none#node");
        supported.DnsResolvers = ["192.0.2.53"];
        var source = Entry("retired");
        source.Servers = [retired, .. source.Servers];
        var replacement = Entry("supported");
        replacement.Servers = [supported];
        var settings = storage.GetSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [source, replacement];
        settings.App.ActiveSubscriptionServer = retired.Name;
        storage.SaveSettings(settings, storage.CurrentRevision);

        SubscriptionFetcher.Http = new RefreshHttp((_, _) => Task.FromResult(Reply(RejectedBody)));
        var refresh = await DispatchRefreshAsync(dir, storage.CurrentRevision, source.Id);
        Assert(refresh.Error?.Code == "subscription_chain_unsupported", "The rejected feed must still fail");
        var reopened = new ConfigStorage(dir);
        var saved = reopened.GetSettings();
        Assert(saved.App.Subscriptions.Single(feed => feed.Id == source.Id).Servers.Single().Server == retired.Server &&
            VlessServersResolver.HasRetiredSelection(saved), "Refresh must retain the selected retired identity only");

        var session = new FakeRouterSession();
        await using var handler = new RouterBackendHandler(new RouterBackend(session, dir));
        var dispatcher = new ProtocolDispatcher(handler);
        var listed = await dispatcher.DispatchAsync(new(1, "list", "servers.list", JsonSerializer.SerializeToElement(new { })),
            CancellationToken.None);
        using var list = JsonDocument.Parse(listed.ToUtf8Bytes());
        var visible = list.RootElement.GetProperty("result").GetProperty("items").EnumerateArray().Single();
        Assert(visible.GetProperty("subscriptionId").GetString() == replacement.Id &&
            !visible.GetProperty("selected").GetBoolean(), "The supported neighbor must be visible without becoming selected");

        var revision = reopened.CurrentRevision;
        var blocked = await dispatcher.DispatchAsync(new(1, "connect", "connect", JsonSerializer.SerializeToElement(new { revision })),
            CancellationToken.None);
        Assert(blocked.Error?.Code == "retired_transport" && session.ConnectCallCount == 0,
            "The saved retired route must fail before starting a session");
        var rejected = await dispatcher.DispatchAsync(new(1, "import", "servers.import", JsonSerializer.SerializeToElement(
            new { revision, text = "dns-tunnel://private-fixture.invalid" })), CancellationToken.None);
        Assert(rejected.Error?.Code == "retired_transport" &&
            !Encoding.UTF8.GetString(rejected.ToUtf8Bytes()).Contains("private-fixture", StringComparison.Ordinal),
            "Retired imports must report a fixed error without exposing the input");

        var selected = await dispatcher.DispatchAsync(new(1, "select", "servers.select", JsonSerializer.SerializeToElement(
            new { revision, id = visible.GetProperty("id").GetString() })), CancellationToken.None);
        Assert(selected.Error == null &&
            new ConfigStorage(dir).GetSettings().App.ActiveSubscriptionId == replacement.Id,
            "An explicit supported replacement must still be selectable");
    }

    private static async Task CheckVlessSecurityRefreshAsync(string dir, string scenario)
    {
        const string oldUri = "vless://00000000-0000-4000-8000-000000000001@old.invalid:443?security=none#same";
        const string freshUri = "vless://00000000-0000-4000-8000-000000000002@fresh.invalid:443?security=none#same";
        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        var old = ServerUriParser.Parse(oldUri);
        var feed = Entry("security");
        feed.Servers = [old];
        var other = Entry("other");
        var mixed = scenario is "mixed" or "mixed-batch-failed";
        settings.App.Subscriptions = scenario == "mixed-batch-failed" ? [feed, other] : [feed];
        settings.App.ConfigMode = "subscribe";
        settings.App.ActiveSubscriptionServer = settings.Vless.ActiveServer = old.Name;
        settings.App.ActiveSubscriptionId = feed.Id; // Legacy name pin without a row key.
        settings.App.SubscriptionUrl = feed.Url;
        settings.App.SubscriptionServers = [old];
        settings.Vless.Servers = [old];
        settings.Vless.Server = old.Server;
        settings.Vless.Port = old.Port;
        settings.Vless.Uuid = old.Uuid;
        settings.Vless.Security = old.Security;
        storage.SaveSettings(settings, storage.CurrentRevision);
        var before = File.ReadAllBytes(storage.ConfigPath);
        var body = oldUri.Replace("#", "&pqv=synthetic-verification#", StringComparison.Ordinal);
        if (mixed) body += "\n" + freshUri;
        SubscriptionFetcher.Http = new RefreshHttp((request, _) => Task.FromResult(
            Reply(body, scenario == "transient" || request.Uri.AbsolutePath == "/other" ? 503 : 200)));
        var response = await DispatchRefreshAsync(dir, storage.CurrentRevision, scenario == "mixed-batch-failed" ? null : feed.Id);
        var reopened = new ConfigStorage(dir);
        var saved = reopened.GetSettings();
        var registered = saved.App.Subscriptions.Single(source => source.Id == feed.Id);
        if (scenario == "transient")
        {
            Assert(response.Error?.Code == "subscription_refresh_failed" && before.SequenceEqual(File.ReadAllBytes(reopened.ConfigPath)),
                "A transient security-feed failure must keep the saved cache and selection");
            return;
        }

        var expected = scenario switch
        {
            "all-rejected" => "subscription_server_option_unsupported",
            "mixed-batch-failed" => "subscription_refresh_failed",
            _ => null
        };
        Assert(response.Error?.Code == expected &&
            !Encoding.UTF8.GetString(response.ToUtf8Bytes()).Contains("synthetic-verification", StringComparison.Ordinal),
            "Refresh should preserve its result without exposing a security option value");
        Assert(registered.CacheRejected &&
            (mixed ? registered.Servers.Single().Server == "fresh.invalid" : registered.Servers.Count == 0) &&
            saved.App.SubscriptionServers.Count == 0 && saved.Vless.Servers.Count == 0 &&
            string.IsNullOrEmpty(saved.Vless.Server), "A rejected cache must lose its old routes and flattened copies");
        Assert(saved.App.SubscriptionPreference?.RowKey == SubscriptionEntry.RowKey(old) &&
            VlessServersResolver.Resolve(saved).Count == 0, "The legacy pin must not move to a same-name sibling or a fallback");

        var session = new FakeRouterSession();
        await using var handler = new RouterBackendHandler(new RouterBackend(session, dir));
        var dispatcher = new ProtocolDispatcher(handler);
        var revision = reopened.CurrentRevision;
        var blocked = await dispatcher.DispatchAsync(new(1, "blocked", "connect", JsonSerializer.SerializeToElement(new { revision })),
            CancellationToken.None);
        Assert(blocked.Error?.Code == "subscription_server_option_unsupported" && session.ConnectCallCount == 0,
            "Connect must refuse the rejected pin before dispatching to the session");
        if (!mixed || scenario == "mixed-batch-failed") return;

        var listed = await dispatcher.DispatchAsync(new(1, "list", "servers.list", JsonSerializer.SerializeToElement(new { })),
            CancellationToken.None);
        using var list = JsonDocument.Parse(listed.ToUtf8Bytes());
        var id = list.RootElement.GetProperty("result").GetProperty("items").EnumerateArray().Single().GetProperty("id").GetString();
        var selected = await dispatcher.DispatchAsync(new(1, "select", "servers.select", JsonSerializer.SerializeToElement(new { revision, id })),
            CancellationToken.None);
        Assert(selected.Error == null, "The supported sibling must remain selectable");
        var connected = await dispatcher.DispatchAsync(new(1, "connect", "connect", JsonSerializer.SerializeToElement(
            new { revision = new ConfigStorage(dir).CurrentRevision })), CancellationToken.None);
        Assert(connected.Error == null && session.ConnectCallCount == 1 &&
            VlessServersResolver.GetActiveServers(session.LastSettings!).Single().Server == "fresh.invalid",
            "Connect must admit the supported sibling after explicit selection");
    }

    private static async Task CheckSameUrlRefreshAsync(string dir, string scenario)
    {
        const string uuid = "00000000-0000-4000-8000-000000000001";
        const string hopUri = $"vless://{uuid}@hop.invalid:443?security=none&outbound=hop#hop";
        const string rejectedUri = $"vless://{uuid}@old.invalid:443?security=none#old";
        var detour = scenario == "detour";
        var supportedUri = $"vless://{uuid}@supported.invalid:443?security=none" + (detour ? "&detour=hop" : "") + "#supported";
        var storage = new ConfigStorage(dir);
        var first = Entry("first");
        var second = Entry("second");
        second.Url = first.Url;
        second.Enabled = scenario != "disabled";
        first.LastRefreshedAt = DateTimeOffset.UnixEpoch.AddDays(1);
        second.LastRefreshedAt = DateTimeOffset.UnixEpoch.AddDays(2);
        first.UserInfo = "first quota";
        second.UserInfo = "second quota";
        var supported = ServerUriParser.Parse(supportedUri);
        var old = ServerUriParser.Parse(rejectedUri);
        first.Servers = [supported, old];
        if (detour) first.Servers.Add(ServerUriParser.Parse(hopUri));
        first.LastServerCount = first.Servers.Count;
        second.Servers = [old];
        var rowKey = SubscriptionEntry.RowKey(supported);
        var staged = Entry("staged");
        var laterFailure = scenario == "later-failure";
        var settings = storage.GetSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = laterFailure ? [staged, first, second, Entry("failure")] : [first, second];
        settings.App.ActiveSubscriptionId = first.Id;
        settings.App.ActiveSubscriptionRow = rowKey;
        settings.App.ActiveSubscriptionServer = supported.Name;
        if (!detour) settings.App.SubscriptionPreference = new() { FeedId = first.Id, RowKey = rowKey };
        storage.SaveSettings(settings, storage.CurrentRevision);
        var before = File.ReadAllBytes(storage.ConfigPath);
        var journal = new SubscriptionRejectionJournal(storage.ConfigPath);
        var admitted = journal.CaptureAdmission(storage.GetSettings());
        var requests = new List<string>();
        var rejectedBody = rejectedUri.Replace("#", "&pqv=synthetic-verification#", StringComparison.Ordinal);
        var body = scenario switch
        {
            "all-rejected" => rejectedBody,
            "success" => supportedUri,
            _ => (detour ? supportedUri + "\n" + hopUri : supportedUri) + "\n" + rejectedBody
        };
        SubscriptionFetcher.Http = new RefreshHttp((request, _) =>
        {
            var path = request.Uri.AbsolutePath;
            requests.Add(path);
            return Task.FromResult(Reply(path == "/staged" ? FreshBody : body,
                scenario == "transient" || path == "/failure" ? 503 : 200));
        });
        var session = new FakeRouterSession();
        await using var handler = new RouterBackendHandler(new RouterBackend(session, dir));
        var dispatcher = new ProtocolDispatcher(handler);
        var progress = new List<(int Completed, int Total)>();
        handler.ProgressChanged += value =>
        {
            var frame = JsonSerializer.SerializeToElement(value);
            progress.Add((frame.GetProperty("completed").GetInt32(), frame.GetProperty("total").GetInt32()));
        };
        var target = scenario == "targeted";
        var revision = storage.CurrentRevision;
        var parameters = target ? JsonSerializer.SerializeToElement(new { revision, id = first.Id })
            : JsonSerializer.SerializeToElement(new { revision });
        var response = await dispatcher.DispatchAsync(new(1, "refresh", "subscriptions.refresh", parameters), CancellationToken.None);
        Assert(requests.SequenceEqual(laterFailure ? new[] { "/staged", "/first", "/failure" } : new[] { "/first" }),
            "Each URL must be fetched only once per refresh operation");
        var expectedError = scenario switch
        {
            "all-rejected" => "subscription_server_option_unsupported",
            "transient" or "later-failure" => "subscription_refresh_failed",
            _ => null
        };
        Assert(response.Error?.Code == expectedError, "The refresh must return the appropriate batch result");
        if (scenario == "transient")
        {
            Assert(before.SequenceEqual(File.ReadAllBytes(storage.ConfigPath)) && admitted(),
                "An isolated 503 must preserve both caches and their admission");
            return;
        }

        var reopened = new ConfigStorage(dir);
        var saved = reopened.GetSettings();
        var firstCache = saved.App.Subscriptions.Single(feed => feed.Id == first.Id);
        var secondCache = saved.App.Subscriptions.Single(feed => feed.Id == second.Id);
        var allRejected = scenario == "all-rejected";
        var authoritative = scenario != "success";
        var expectedRows = first.Servers.Where(row => !allRejected && row != old).Select(SubscriptionEntry.RowKey).ToArray();
        var expectedAliasRows = target || !second.Enabled ? Array.Empty<string>() : expectedRows;
        Assert(firstCache.UserInfo == first.UserInfo && secondCache.UserInfo == second.UserInfo &&
            secondCache.Enabled == second.Enabled && firstCache.LastServerCount == expectedRows.Length &&
            secondCache.LastServerCount == expectedAliasRows.Length &&
            firstCache.Servers.Select(SubscriptionEntry.RowKey).SequenceEqual(expectedRows) &&
            secondCache.Servers.Select(SubscriptionEntry.RowKey).SequenceEqual(expectedAliasRows),
            "Each refreshed ID must own its supported rows and retain its own quota");
        Assert(firstCache.CacheRejected == authoritative && secondCache.CacheRejected == authoritative &&
            journal.IsCacheRevoked(first.Url, first.LastRefreshedAt) == authoritative &&
            journal.IsCacheRevoked(second.Url, second.LastRefreshedAt) == authoritative && admitted() != authoritative,
            "Only an authoritative response must retire every old generation");
        if (laterFailure)
            Assert(saved.App.Subscriptions.Single(feed => feed.Id == staged.Id).Servers.Single().Server == staged.Servers.Single().Server,
                "The later 503 must keep the earlier ordinary success staged");
        if (scenario == "mixed")
            Assert(progress.SequenceEqual(new[] { (0, 2), (1, 2), (1, 2), (2, 2) }),
                "Progress must still advance once per registration");

        var connected = await dispatcher.DispatchAsync(new(1, "connect", "connect",
            JsonSerializer.SerializeToElement(new { revision = reopened.CurrentRevision })), CancellationToken.None);
        if (allRejected)
            Assert(connected.Error?.Code == expectedError && session.ConnectCallCount == 0,
                "A fully rejected pin must never reach the session");
        else
            Assert(connected.Error == null && session.ConnectCallCount == 1 &&
                session.LastSettings!.App.SubscriptionPreference?.FeedId == first.Id &&
                session.LastSettings.App.ActiveSubscriptionId == first.Id &&
                VlessServersResolver.GetActiveServers(session.LastSettings).Select(SubscriptionEntry.RowKey).SequenceEqual(expectedRows),
                "Connect must use the supported pin from the first registration");
    }

    private static async Task CheckRetiredPinDuringSuccessfulRefreshAsync(string dir)
    {
        var storage = new ConfigStorage(dir);
        var chain = Entry("chain");
        const string uuid = "00000000-0000-4000-8000-000000000001";
        chain.Servers =
        [
            ServerUriParser.Parse($"vless://{uuid}@exit.invalid:443?security=none&detour=upstream#node"),
            ServerUriParser.Parse($"vless://{uuid}@hop.invalid:443?security=none&outbound=upstream#hop")
        ];
        var retired = Entry("retired");
        retired.Servers = [new() { Name = "node", Server = "retired.invalid", Protocol = "dns-tunnel" }];
        var other = Entry("other");
        var settings = storage.GetSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [chain, retired, other];
        settings.App.ActiveSubscriptionServer = "node";
        storage.SaveSettings(settings, storage.CurrentRevision);

        SubscriptionFetcher.Http = new RefreshHttp((_, _) => Task.FromResult(Reply(FreshBody)));
        var response = await DispatchRefreshAsync(dir, storage.CurrentRevision, other.Id);
        var saved = new ConfigStorage(dir).GetSettings();
        Assert(response.Error == null && saved.App.Subscriptions.Single(feed => feed.Id == other.Id).Servers.Single().Name == "fresh",
            "Refreshing the unrelated feed must still succeed");
        Assert(saved.App.ActiveSubscriptionId == null && saved.App.ActiveSubscriptionRow == null &&
            VlessServersResolver.HasRetiredSelection(saved) && VlessServersResolver.GetActiveServers(saved).Count == 0,
            "Refresh must not bind a supported chain that shares the retired selection name");
    }

    private static async Task CheckManualFallbackWithRetiredCacheAsync(string dir, bool mirror, bool legacyName = false)
    {
        var storage = new ConfigStorage(dir);
        var source = Entry("reject");
        var cached = source.Servers.Single();
        var retired = new VlessServerEntry { Name = "manual", Server = "retired.invalid", Protocol = "dns-tunnel" };
        source.Servers.Add(retired);
        var settings = storage.GetSettings();
        settings.App.ConfigMode = "subscribe";
        settings.Vless.ActiveServer = cached.Name;
        settings.App.ActiveSubscriptionServer = legacyName ? string.Empty : cached.Name;
        settings.App.ActiveSubscriptionId = source.Id;
        settings.App.Subscriptions = [source];
        var manual = new VlessServerEntry { Name = "manual", Server = "manual.invalid" };
        settings.Vless.Servers = mirror ? [retired, cached, manual] : [cached, manual];
        storage.SaveSettings(settings, storage.CurrentRevision);

        SubscriptionFetcher.Http = new RefreshHttp((_, _) => Task.FromResult(Reply(RejectedBody)));
        var response = await DispatchRefreshAsync(dir, storage.CurrentRevision, source.Id);
        var reopened = new ConfigStorage(dir);
        var saved = reopened.GetSettings();
        Assert(response.Error?.Code == "subscription_chain_unsupported" && saved.App.ConfigMode == "generated" &&
            saved.Vless.ActiveServer == "manual" && !VlessServersResolver.HasRetiredSelection(saved),
            "An unrelated retired row must not block the independent manual fallback");
        Assert(VlessServersResolver.GetActiveServers(saved).Single().Server == manual.Server &&
            saved.Vless.Servers.Any(row => row.Server == retired.Server) == mirror &&
            saved.Vless.Servers.All(row => row.Server != cached.Server),
            "The supported same-name manual row must connect while its retired mirror is kept for rollback");

        var subscriptions = new SubscriptionFeature(reopened).List(JsonSerializer.SerializeToElement(new { }));
        var item = JsonSerializer.SerializeToElement(subscriptions).GetProperty("items").EnumerateArray().Single();
        Assert(item.GetProperty("serverCount").GetInt32() == 0 && saved.App.Subscriptions.Single().Servers.Count == 1,
            "The retained retired row is available for rollback and does not count as a usable server");
    }

    private static async Task CheckExplicitScalarSelectAsync(string dir)
    {
        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = [Entry("available")];
        settings.Vless.Servers = [];
        settings.Vless.Server = "manual-scalar.invalid";
        settings.Vless.Uuid = "00000000-0000-4000-8000-000000000001";
        settings.Vless.Security = "none";
        storage.SaveSettings(settings, storage.CurrentRevision);
        await using var handler = new RouterBackendHandler(new RouterBackend(new FakeRouterSession(), dir));
        var dispatcher = new ProtocolDispatcher(handler);
        var listed = await dispatcher.DispatchAsync(new(1, "list", "servers.list", JsonSerializer.SerializeToElement(new { })),
            CancellationToken.None);
        using var list = JsonDocument.Parse(listed.ToUtf8Bytes());
        var manual = list.RootElement.GetProperty("result").GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("source").GetString() == "manual");
        var selected = await dispatcher.DispatchAsync(new(1, "select", "servers.select", JsonSerializer.SerializeToElement(
            new { revision = storage.CurrentRevision, id = manual.GetProperty("id").GetString() })), CancellationToken.None);
        Assert(selected.Error == null, "The scalar must be selectable by ID");

        var reopened = new ConfigStorage(dir).GetSettings();
        Assert(reopened.Vless.Servers.Count == 0 && reopened.Vless.ActiveServerRow != null,
            "The scalar-only selection must have an exact key on disk");
        VlessServersResolver.Resolve(reopened);
        Assert(VlessServersResolver.GetActiveServers(reopened).Single().Server == "manual-scalar.invalid",
            "A populated subscription must not override the selected manual scalar");
    }

    private static async Task CheckUnavailablePinAsync(string dir, bool legacy)
    {
        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        var rejected = Entry("rejected");
        var pinned = Entry("pinned");
        var row = pinned.Servers.Single();
        var key = SubscriptionEntry.RowKey(row);
        pinned.Servers = [];
        settings.App.ConfigMode = " subscribe ";
        settings.App.Subscriptions = [rejected, pinned];
        settings.App.ActiveSubscriptionId = pinned.Id;
        settings.App.ActiveSubscriptionRow = key;
        settings.App.ActiveSubscriptionServer = row.Name;
        if (!legacy) settings.App.SubscriptionPreference = new() { FeedId = pinned.Id, RowKey = key };
        settings.Vless.Servers = [new() { Name = row.Name, Server = "neighbor.invalid" },
            new() { Name = row.Name, Server = "manual.invalid" }];
        settings.Vless.AutoSelectBestServer = true;
        storage.SaveSettings(settings, storage.CurrentRevision);
        SubscriptionFetcher.Http = new RefreshHttp((_, _) => Task.FromResult(Reply(RejectedBody)));

        var response = await DispatchRefreshAsync(dir, storage.CurrentRevision, rejected.Id);
        Assert(response.Error?.Code == "subscription_chain_unsupported", "The unrelated refresh must report the rejection");
        var reopened = new ConfigStorage(dir).GetSettings();
        var preference = SubscriptionServerPreference.For(reopened.App);
        Assert(preference is { } pin && pin.FeedId == pinned.Id && pin.RowKey == key &&
            VlessServersResolver.Resolve(reopened).Count == 0 && VlessServersResolver.GetActiveServers(reopened).Count == 0,
            "An unavailable pin must survive reopening and must not connect through a manual copy or another feed");

        await using var handler = new RouterBackendHandler(new RouterBackend(new FakeRouterSession(), dir));
        var dispatcher = new ProtocolDispatcher(handler);
        var listed = await dispatcher.DispatchAsync(new(1, "list", "servers.list", JsonSerializer.SerializeToElement(new { })),
            CancellationToken.None);
        using var list = JsonDocument.Parse(listed.ToUtf8Bytes());
        var manual = list.RootElement.GetProperty("result").GetProperty("items").EnumerateArray()
            .Where(item => item.GetProperty("source").GetString() == "manual").ToArray();
        Assert(manual.Length == 2 && manual.All(item => !item.GetProperty("selected").GetBoolean()),
            "Manual rows with the same name must not look selected");
        var manualId = manual[1].GetProperty("id").GetString();
        var selected = await dispatcher.DispatchAsync(new(1, "select", "servers.select", JsonSerializer.SerializeToElement(
            new { revision = storage.CurrentRevision, id = manualId })), CancellationToken.None);
        Assert(selected.Error == null, "An explicit manual selection must still succeed");
        var explicitlySelected = new ConfigStorage(dir).GetSettings();
        VlessServersResolver.Resolve(explicitlySelected);
        Assert(SubscriptionServerPreference.For(explicitlySelected.App) == null &&
            VlessServersResolver.GetActiveServers(explicitlySelected).Single().Server == "manual.invalid",
            "The explicit ID must select the second manual route after reload");
        await using var reopenedHandler = new RouterBackendHandler(new RouterBackend(new FakeRouterSession(), dir));
        var reopenedList = await new ProtocolDispatcher(reopenedHandler).DispatchAsync(new(1, "reopen-list", "servers.list",
            JsonSerializer.SerializeToElement(new { })), CancellationToken.None);
        using var reopenedFrame = JsonDocument.Parse(reopenedList.ToUtf8Bytes());
        var selectedRow = reopenedFrame.RootElement.GetProperty("result").GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("selected").GetBoolean());
        Assert(selectedRow.GetProperty("id").GetString() == manualId, "Only the requested ID may look selected after reopening");
    }

    private static async Task CheckStaleSameUrlResultAsync(string dir, bool rejectNewer)
    {
        var storage = new ConfigStorage(dir);
        var settings = storage.GetSettings();
        var first = Entry("first");
        var second = Entry("second");
        second.Url = first.Url;
        second.Servers[0].Server = "old-alias.invalid";
        settings.App.Subscriptions = [first, second];
        storage.SaveSettings(settings, storage.CurrentRevision);
        var revision = storage.CurrentRevision;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0;
        SubscriptionFetcher.Http = new RefreshHttp(async (_, ct) =>
        {
            if (Interlocked.Increment(ref requests) != 1) return Reply(rejectNewer ? RejectedBody : FreshBody);
            started.SetResult();
            await release.Task.WaitAsync(ct);
            return Reply(rejectNewer ? FreshBody : RejectedBody);
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var older = DispatchRefreshAsync(dir, revision, first.Id, timeout.Token);
        ProtocolResponseFrame late;
        string winningRevision;
        try
        {
            await started.Task.WaitAsync(timeout.Token);
            var newer = await DispatchRefreshAsync(dir, revision, second.Id, timeout.Token);
            Assert(rejectNewer ? newer.Error?.Code == "subscription_chain_unsupported" : newer.Error == null,
                "The later refresh must persist its result before the earlier request resumes");
            winningRevision = new ConfigStorage(dir).CurrentRevision;
        }
        finally
        {
            release.TrySetResult();
            late = await older;
        }
        Assert(requests == 2 && late.Error?.Code == "conflict", "The older response must lose the on-disk revision check");
        var reopened = new ConfigStorage(dir);
        var feeds = reopened.GetSettings().App.Subscriptions;
        Assert(reopened.CurrentRevision == winningRevision && feeds.Select(s => s.Id).SequenceEqual(new[] { first.Id, second.Id })
            && feeds.All(s => s.Url == first.Url), "Neither registration nor the committed revision may change when the stale result arrives");
        if (rejectNewer)
            Assert(feeds.All(s => s.Servers.Count == 0 && s.LastServerCount == 0),
                "After both responses the committed eviction must still cover both registrations on disk");
        else
        {
            var refreshed = feeds.Single(s => s.Id == second.Id);
            Assert(refreshed.Servers.Single().Name == "fresh" && refreshed.LastServerCount == 1,
                "A stale rejection must not erase the newer usable result");
        }
    }

    private static async Task<ProtocolResponseFrame> DispatchRefreshAsync(string dir, string revision, string? id = null,
        CancellationToken ct = default)
    {
        await using var handler = new RouterBackendHandler(new RouterBackend(new FakeRouterSession(), dir));
        var parameters = id == null ? JsonSerializer.SerializeToElement(new { revision })
            : JsonSerializer.SerializeToElement(new { revision, id });
        return await new ProtocolDispatcher(handler).DispatchAsync(new(1, "refresh", "subscriptions.refresh", parameters), ct);
    }

    private static HttpResponse Reply(string body, int status = 200) =>
        new(status, new Dictionary<string, string>(), Encoding.UTF8.GetBytes(body), TimeSpan.Zero);

    private static SubscriptionEntry Entry(string id) => new()
    {
        Id = id, Name = id, Url = "https://fixture.invalid/" + id, Enabled = true,
        Servers = new() { new VlessServerEntry { Name = "cached", Server = "192.0.2.1", Port = 443 } },
        LastServerCount = 1
    };

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class RefreshHttp(Func<HttpRequest, CancellationToken, Task<HttpResponse>> send) : IHttpClient
    {
        public Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default) => send(request, ct);
        public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
