using System.Text;
using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SubscriptionFetcherCollection.Name)]
[Trait("Category", "Unit")]
public class AndroidSubscriptionRefreshTests
{
    [Fact]
    public void BatchRefreshDoesNotReuseAnEditedAddressOrRepeatTheOnlyRowAction()
    {
        var a = new SubscriptionEntry { Enabled = true, Url = "https://a.invalid/demo" };
        var b = new SubscriptionEntry { Enabled = false, Url = "https://b.invalid/demo" };
        var manual = new SubscriptionEntry { Enabled = true, Url = "", Name = "Manual" };
        SubscriptionEntry[] feeds = [manual, a, b];
        Assert.Empty(AndroidSubscriptionRefresh.BulkRefreshTargets(feeds, false));
        b.Enabled = true;
        Assert.Empty(AndroidSubscriptionRefresh.BulkRefreshTargets(feeds, true));
        Assert.Equal(new[] { a, b }, AndroidSubscriptionRefresh.BulkRefreshTargets(feeds, false));
        b.Url = " ";
        Assert.Empty(AndroidSubscriptionRefresh.BulkRefreshTargets(feeds, false));
    }

    private const string Feed = "https://fixture.invalid/feed";
    private const string ManualUri = "vless://00000000-0000-4000-8000-000000000001@manual.invalid:443?security=none#manual";
    private const string FreshUri = "vless://00000000-0000-4000-8000-000000000003@fresh.invalid:443?security=none#fresh";
    private const string OldTargetUri = "vless://00000000-0000-4000-8000-000000000001@exit.invalid:443?security=none#old%20target";
    private const string DuplicateTargetUri = "vless://00000000-0000-4000-8000-000000000002@alias.invalid:443?security=none#old%20alias";
    private const string RetiredUri = "DNS-TUNNEL://synthetic-retired-profile";
    private const string UnsupportedBody = """
        {"outbounds":[{"type":"vless","tag":"old target","server":"exit.invalid","server_port":443,
                       "uuid":"00000000-0000-4000-8000-000000000001","detour":"unavailable"}]}
        """;

    [Theory]
    [InlineData("custom", "prepare", "other", "connected", true)]
    [InlineData("custom", "prepare", "prepare", "connecting", true)]
    [InlineData("custom", "prepare", "prepare", "error", true)]
    [InlineData("custom", "prepare", "prepare", "connected", false)]
    [InlineData("custom", "stop", "other", "connected", false)]
    [InlineData("manual", "prepare", "other", "connected", false)]
    public void ClearRetiresOnlyTheMatchingPendingCustomStart(
        string mode, string command, string serviceCommand, string state, bool retire)
    {
        using var prefs = new PreferenceFile(new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.UiCommand] = command,
            [AndroidSubscriptionRefresh.ConfigMode] = mode,
            [AndroidSubscriptionRefresh.CustomJson] = "A",
            ["vpn_state_command"] = serviceCommand,
            ["vpn_state"] = state
        });
        prefs.Commit(AndroidSubscriptionRefresh.ClearCustomProfile("prepare", prefs.Read));
        Assert.Null(prefs.Read(AndroidSubscriptionRefresh.CustomJson));
        Assert.Equal(!retire, AndroidSubscriptionRefresh.IsCurrentSelection(command, prefs.Read));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectedProfileCannotBecomeSelectedOrRideAlongOnAnUnrelatedWrite(bool lateFailure)
    {
        var prefs = new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.CustomJson] = "A",
            [AndroidSubscriptionRefresh.ConfigMode] = "custom",
            [AndroidSubscriptionRefresh.UiCommand] = "current",
            [AndroidSubscriptionRefresh.SupersededSelection] = "withdrawn",
        };
        var original = new Dictionary<string, string?>(prefs);
        string? Read(string key) => prefs.GetValueOrDefault(key);
        void Apply(IReadOnlyDictionary<string, string?> updates)
        {
            foreach (var (key, value) in updates)
                if (value == null) prefs.Remove(key);
                else prefs[key] = value;
        }
        void Reject(IReadOnlyDictionary<string, string?> updates)
        {
            if (lateFailure) Apply(updates);
            throw new IOException();
        }

        Assert.Throws<IOException>(() => AndroidSubscriptionRefresh.SaveCustomProfile("B", Read,
            changes => AndroidSubscriptionRefresh.CommitUserEdit(changes, Read, Reject, Apply), JsonSerializerOptions.Default));
        Assert.Equal(original, prefs);
        Assert.Equal("A", Read(AndroidSubscriptionRefresh.CustomJson));
        prefs["theme"] = "dark";
        Assert.Equal("A", JsonSerializer.Deserialize<Dictionary<string, string>>(JsonSerializer.Serialize(prefs))![
            AndroidSubscriptionRefresh.CustomJson]);
        AndroidSubscriptionRefresh.SaveCustomProfile("B", Read,
            changes => AndroidSubscriptionRefresh.CommitUserEdit(changes, Read, Apply, Apply), JsonSerializerOptions.Default);
        Assert.Equal("B", Read(AndroidSubscriptionRefresh.CustomJson));
    }

    [Fact]
    public void LegacyCleanupOnlyRemovesAnExactUnpinnedCopyAndKeepsHopDependencies()
    {
        VlessServerEntry Row() => VlessUriParser.Parse(ManualUri);
        var tls = Row();
        tls.Tls.ServerName = "different.invalid";
        var ws = Row();
        ws.Transport.Type = "ws";
        var hop = Row();
        hop.OutboundId = "hop";
        var target = Row();
        target.DetourVia = "hop";
        var feed = new SubscriptionEntry { Url = Feed, Servers = [Row(), hop, target] };
        var prefs = new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed }),
            [AndroidSubscriptionRefresh.StandaloneServers] = JsonSerializer.Serialize(new[] { Row(), tls, ws, hop, target })
        };
        string? Prune() => AndroidSubscriptionRefresh.PruneLegacyCopies(key => prefs.GetValueOrDefault(key), JsonSerializerOptions.Default);
        Assert.Equal(JsonSerializer.Serialize(new[] { tls, ws, hop, target }), Prune());
        prefs[AndroidSubscriptionRefresh.SelectedName] = Row().Name;
        Assert.Null(Prune());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManualRegistrationCannotBeReclassifiedAsACacheButRowsRemainEditable(bool editUrl)
    {
        var manual = new SubscriptionEntry { Name = "Manual", Url = "", Servers = [VlessUriParser.Parse(ManualUri)] };
        using var prefs = new PreferenceFile(new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { manual })
        });
        bool Edit(Func<List<SubscriptionEntry>, bool> edit) =>
            AndroidSubscriptionRefresh.EditRegistrations(edit, null, prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        var before = prefs.Contents;
        Assert.False(Edit(list =>
        {
            if (editUrl) list.Single().Url = Feed;
            else list.Single().Name = "provider";
            return true;
        }));
        Assert.Equal(before, prefs.Contents);
        Assert.True(Edit(list => { list.Single().Servers.Add(VlessUriParser.Parse(FreshUri)); return true; }));
        Assert.Equal(2, prefs.Feeds.Single().Servers.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetiredManualInputFailsBeforeChangingPersistedSelection(bool retained)
    {
        var supported = VlessUriParser.Parse(FreshUri);
        var initial = new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = retained ? "subscribe" : "manual",
            [AndroidSubscriptionRefresh.UiCommand] = "connect",
            [AndroidSubscriptionRefresh.SelectedName] = supported.Name,
            [AndroidSubscriptionRefresh.ManualUri] = RetiredUri,
            [AndroidSubscriptionRefresh.StandaloneServers] = JsonSerializer.Serialize(new[] { supported })
        };
        if (retained)
        {
            var feed = new SubscriptionEntry { Url = Feed, Servers = [supported] };
            initial[AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed });
            initial[AndroidSubscriptionRefresh.SubscriptionUrl] = Feed;
            initial[AndroidSubscriptionRefresh.LegacyManualOwner] = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Feed + "\0" + RetiredUri)));
        }
        using var prefs = new PreferenceFile(initial);
        Assert.Null(prefs.Resolve());
        Assert.Throws<AndroidSubscriptionRefresh.RetiredTransportException>(() => prefs.Resolve("connect"));
        Assert.Throws<AndroidSubscriptionRefresh.RetiredTransportException>(() =>
            AndroidSubscriptionRefresh.SaveSingleServer(supported, RetiredUri, "connect", prefs.Read, prefs.Commit,
                JsonSerializerOptions.Default));
        Assert.Equal(0, prefs.CommitCount);
        Assert.Equal(RetiredUri, prefs.Read(AndroidSubscriptionRefresh.ManualUri));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetiredFeedPinSurvivesRefreshAndNeverConnectsThroughSameNameNeighbor(bool exact)
    {
        var supported = VlessUriParser.Parse(FreshUri);
        var retired = new VlessServerEntry { Protocol = "dns-tunnel", Name = supported.Name, Server = "retired.invalid" };
        var feed = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [supported, retired] };
        var initial = new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = feed.Url,
            [AndroidSubscriptionRefresh.SelectedName] = retired.Name,
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed }),
            [AndroidSubscriptionRefresh.UiCommand] = "connect"
        };
        if (exact)
        {
            initial[AndroidSubscriptionRefresh.SelectedFeedId] = feed.Id;
            initial[AndroidSubscriptionRefresh.SelectedFeedRow] = AndroidSubscriptionRefresh.RowIdentity(retired);
        }
        using var prefs = new PreferenceFile(initial);
        var refreshed = new SubscriptionEntry { Id = feed.Id, Url = feed.Url, Servers = [supported] };

        Assert.Throws<AndroidSubscriptionRefresh.RetiredTransportException>(() =>
            AndroidSubscriptionRefresh.Save(refreshed, rejected: false, "connect", prefs.Read, prefs.Commit,
                JsonSerializerOptions.Default, prefs.ImportRevision));
        Assert.Throws<AndroidSubscriptionRefresh.RetiredTransportException>(() =>
            AndroidSubscriptionRefresh.ImportProfile(new ConfigShareDocument { ConfigMode = "subscribe", Subscriptions = [refreshed] },
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default, prefs.Feeds));
        Assert.Equal(0, prefs.CommitCount);

        Assert.False(AndroidSubscriptionRefresh.Save(refreshed, rejected: false, null, prefs.Read, prefs.Commit,
            JsonSerializerOptions.Default, prefs.ImportRevision));
        Assert.Null(prefs.Resolve());
        Assert.Throws<AndroidSubscriptionRefresh.RetiredTransportException>(() => prefs.Resolve("connect"));
        Assert.Equal(1, prefs.CommitCount);
        Assert.Equal(retired.Name, prefs.Read(AndroidSubscriptionRefresh.SelectedName));
        Assert.Equal(AndroidSubscriptionRefresh.RowIdentity(retired), prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
        Assert.Equal(2, Assert.Single(prefs.Feeds).Servers.Count);

        Assert.True(AndroidSubscriptionRefresh.SaveFeedSelection(feed, supported, "connect", prefs.Feeds,
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        Assert.Equal(supported.Server, prefs.Resolve("connect")?.Server);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("superseded-command", false)]
    [InlineData(null, true)]
    public void OtherFeedRefreshBindsRetiredLegacyPinBeforePublishingSameNameRow(string? selectingCommand, bool staleManualOwner)
    {
        var supported = VlessUriParser.Parse(FreshUri);
        var retired = new VlessServerEntry { Protocol = "dns-tunnel", Name = supported.Name, Server = "retired.invalid" };
        var a = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [retired] };
        var b = new SubscriptionEntry { Id = "b", Url = Feed + "/b", Servers = [VlessUriParser.Parse(ManualUri)] };
        var refreshedB = new SubscriptionEntry { Id = b.Id, Url = b.Url, Servers = [supported] };
        var initial = new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = b.Url,
            [AndroidSubscriptionRefresh.SelectedName] = retired.Name,
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { a, b }),
            [AndroidSubscriptionRefresh.UiCommand] = "connect"
        };
        if (staleManualOwner)
        {
            initial[AndroidSubscriptionRefresh.ManualUri] = OldTargetUri;
            initial[AndroidSubscriptionRefresh.LegacyManualOwner] = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(a.Url + "\0" + OldTargetUri)));
        }
        using var prefs = new PreferenceFile(initial);

        Assert.Equal(a.Id, AndroidSubscriptionRefresh.FindFeedRow(prefs.Feeds, prefs.Read)?.Feed.Id);
        Assert.False(AndroidSubscriptionRefresh.Save(refreshedB, rejected: false, selectingCommand, prefs.Read, prefs.Commit,
            JsonSerializerOptions.Default, prefs.ImportRevision));

        Assert.Equal(1, prefs.CommitCount);
        Assert.Equal(a.Id, prefs.Read(AndroidSubscriptionRefresh.SelectedFeedId));
        Assert.Equal(a.Url, prefs.Read(AndroidSubscriptionRefresh.SubscriptionUrl));
        Assert.Equal(AndroidSubscriptionRefresh.RowIdentity(retired), prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
        Assert.Null(AndroidSubscriptionRefresh.ReadRetainedManual(prefs.Read));
        Assert.Equal(supported.Server, Assert.Single(prefs.Feeds.Single(feed => feed.Id == b.Id).Servers).Server);
        Assert.True(AndroidSubscriptionRefresh.IsCurrentSelection("connect", prefs.Read));
        Assert.Throws<AndroidSubscriptionRefresh.RetiredTransportException>(() => prefs.Resolve("connect"));

        Assert.True(AndroidSubscriptionRefresh.Save(refreshedB, rejected: false, "connect", prefs.Read, prefs.Commit,
            JsonSerializerOptions.Default, prefs.ImportRevision));
        Assert.Equal(b.Id, prefs.Read(AndroidSubscriptionRefresh.SelectedFeedId));
        Assert.Equal(supported.Server, prefs.Resolve("connect")?.Server);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://")]
    [InlineData(FreshUri)]
    [InlineData(Feed + "\n" + Feed)]
    [InlineData(Feed + " " + Feed)]
    public void RegistrationRequiresASingleWebAddress(string? invalid)
    {
        Assert.False(AndroidSubscriptionRefresh.IsSubscriptionUrl(invalid));
        Assert.Null(AndroidSubscriptionRefresh.SubscriptionHost(invalid));
        Assert.True(AndroidSubscriptionRefresh.IsSubscriptionUrl(Feed));
        Assert.True(AndroidSubscriptionRefresh.IsSubscriptionUrl(Feed.Replace("https:", "HTTP:")));
    }

    [Fact]
    public void CollapsedSubscriptionShowsOnlyTheHostOfTheSavedAddress()
    {
        var link = new UriBuilder(Feed) { UserName = "demo", Port = 8443, Query = "page=2", Fragment = "lab" };
        Assert.Equal("fixture.invalid", AndroidSubscriptionRefresh.SubscriptionHost(link.Uri.AbsoluteUri));
    }

    [Theory]
    [InlineData(503)]
    [InlineData(200)]
    public async Task FirstFailedDownloadIsRetryableAcrossRestartsButCannotStartByItself(int status)
    {
        var entry = new SubscriptionEntry { Url = Feed, Enabled = false };
        using var prefs = new PreferenceFile(new());
        Assert.True(prefs.Add(entry, asDraft: true));
        Assert.Equal(0, await ReimportAsync(entry, prefs, "", status));
        Assert.Equal(1, prefs.CommitCount);

        using var reopened = new PreferenceFile(prefs.Reload());
        Assert.Equal(entry.Id, reopened.Read(AndroidSubscriptionRefresh.PendingInputId));
        Assert.Equal(Feed, reopened.RetryInput);
        Assert.Empty(reopened.SimpleInput);
        Assert.Null(reopened.Resolve());
        Assert.Equal(Feed, reopened.SubscriptionToRefresh(reopened.RetryInput!));
        Assert.Equal(1, await ReimportAsync(entry, reopened, FreshUri));
        Assert.True(Assert.Single(reopened.Feeds).Enabled);
        Assert.Null(reopened.Read(AndroidSubscriptionRefresh.PendingInputId));
        Assert.Null(reopened.RetryInput);
        Assert.Equal(Feed, reopened.SimpleInput);
        Assert.Equal("fresh.invalid", reopened.Resolve()?.Server);
    }

    [Fact]
    public async Task AdvancedAddBindsFirstSourceBeforeFetchAndLeavesItSelectedOnLaterAdds()
    {
        var entry = new SubscriptionEntry { Url = Feed };
        using var prefs = new PreferenceFile(new());
        Assert.True(prefs.Add(entry));
        Assert.Equal(0, await ReimportAsync(entry, prefs, "", 503, command: null));
        Assert.Equal(entry.Id, AndroidSubscriptionRefresh.ActiveSubscription(prefs.Read, () => prefs.Feeds)?.Id);
        Assert.Equal(Feed, prefs.SubscriptionToRefresh(prefs.SimpleInput));
        Assert.Null(prefs.RetryInput);
        Assert.Equal(1, await ReimportAsync(entry, prefs, FreshUri, command: null));
        Assert.True(prefs.Add(new SubscriptionEntry { Url = Feed + "/second", Servers = [VlessUriParser.Parse(ManualUri)] }));
        Assert.Equal(Feed, prefs.SimpleInput);
        Assert.Equal("fresh.invalid", prefs.Resolve()?.Server);
        Assert.Equal(2, prefs.Feeds.Count);
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("enable-disable")]
    [InlineData("replace-url")]
    [InlineData("reset")]
    [InlineData("import")]
    [InlineData("other-source")]
    [InlineData("rejected")]
    public void SupersededDraftDoesNotReappear(string action)
    {
        var draft = new SubscriptionEntry { Url = Feed, Enabled = false };
        using var prefs = new PreferenceFile(new());
        Assert.True(prefs.Add(draft, asDraft: true));
        Assert.Equal(Feed, prefs.RetryInput);
        switch (action)
        {
            case "remove":
                Assert.True(prefs.Change(feeds => feeds.RemoveAll(feed => feed.Id == draft.Id) == 1));
                Assert.Throws<InvalidOperationException>(() => prefs.SaveRefresh(draft, false));
                Assert.Empty(prefs.Feeds);
                break;
            case "enable-disable":
                Assert.True(prefs.Change(feeds => { feeds[0].Enabled = true; return true; }));
                Assert.True(prefs.Change(feeds => { feeds[0].Enabled = false; return true; }));
                Assert.Null(prefs.Resolve());
                break;
            case "replace-url":
                Assert.True(prefs.Change(feeds => { feeds[0].Url += "/changed"; return true; }));
                Assert.Throws<InvalidOperationException>(() => prefs.SaveRefresh(draft, false));
                break;
            case "reset":
                AndroidSubscriptionRefresh.ResetServerSelection([], prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
                Assert.Equal(Feed, Assert.Single(prefs.Feeds).Url);
                break;
            case "import":
                AndroidSubscriptionRefresh.ImportProfile(new ConfigShareDocument
                {
                    ConfigMode = "subscribe", Subscriptions = [draft]
                }, prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
                break;
            case "other-source":
                Assert.True(prefs.Add(new SubscriptionEntry { Url = Feed + "/other" }));
                Assert.Equal(Feed + "/other", prefs.SimpleInput);
                Assert.False(AndroidSubscriptionRefresh.IsCurrentSelection("qr-command", prefs.Read));
                break;
            case "rejected":
                draft.CacheRejected = true;
                prefs.SaveRefresh(draft, rejected: true);
                break;
        }
        Assert.Null(prefs.Read(AndroidSubscriptionRefresh.PendingInputId));
        Assert.Null(prefs.RetryInput);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithdrawnDownloadCannotSelectAnOldAddressAndDoesNotSuppressRejection(bool rejected)
    {
        var entry = new SubscriptionEntry { Url = Feed, Enabled = false, Servers = [VlessUriParser.Parse(OldTargetUri)] };
        using var prefs = new PreferenceFile(new());
        Assert.True(prefs.Add(entry, asDraft: true));
        var result = new SubscriptionEntry
        {
            Id = entry.Id, Url = Feed, CacheRejected = rejected,
            Servers = rejected ? [] : [VlessUriParser.Parse(FreshUri)]
        };
        Assert.False(AndroidSubscriptionRefresh.Save(result, rejected, "qr-command", prefs.Read, prefs.Commit,
            JsonSerializerOptions.Default, prefs.ImportRevision, selectionWithdrawn: true));
        Assert.Empty(prefs.SimpleInput);
        var stored = Assert.Single(prefs.Feeds);
        Assert.False(stored.Enabled);
        Assert.Null(prefs.Resolve());
        Assert.Equal(rejected, stored.CacheRejected);
        if (rejected) Assert.Empty(stored.Servers);
        else Assert.Equal("fresh.invalid", Assert.Single(stored.Servers).Server);
    }

    [Fact]
    public async Task RegistrationEditReadsLatestLegacyCacheAndDoesNotResurrectDeletedSources()
    {
        var old = VlessUriParser.Parse(OldTargetUri);
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.SubscriptionUrl] = Feed,
            [AndroidSubscriptionRefresh.StandaloneServers] = JsonSerializer.Serialize(new[] { old })
        });
        var neighbor = new SubscriptionEntry { Url = Feed + "/neighbor" };
        Assert.True(prefs.Add(neighbor));
        var legacy = prefs.Feeds.Single(feed => feed.Url == Feed);
        Assert.Equal(old.Server, Assert.Single(legacy.Servers).Server);
        Assert.Equal(1, await ReimportAsync(legacy, prefs, FreshUri, command: null));
        Assert.True(prefs.Change(feeds => feeds.RemoveAll(feed => feed.Id == neighbor.Id) == 1));
        var before = prefs.Contents;
        Assert.False(prefs.Change(feeds => feeds.RemoveAll(feed => feed.Id == neighbor.Id) == 1));
        Assert.Equal(before, prefs.Contents);
        Assert.Equal("fresh.invalid", Assert.Single(Assert.Single(prefs.Feeds).Servers).Server);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{")]
    public void EditNeverTreatsDamagedRegistrationsAsAnEmptyList(string damaged)
    {
        using var prefs = new PreferenceFile(new() { [AndroidSubscriptionRefresh.Subscriptions] = damaged });
        Assert.ThrowsAny<JsonException>(() => prefs.Add(new SubscriptionEntry { Url = Feed }));
        Assert.Equal(0, prefs.CommitCount);
        Assert.Equal(damaged, prefs.Read(AndroidSubscriptionRefresh.Subscriptions));
    }

    [Fact]
    public void FailedCommitCannotReportASavedDraft()
    {
        using var prefs = new PreferenceFile(new());
        var draft = new SubscriptionEntry { Url = Feed, Enabled = false };
        Assert.Throws<IOException>(() => AndroidSubscriptionRefresh.EditRegistrations(
            feeds => { feeds.Add(draft); return true; }, draft.Id, prefs.Read,
            changes =>
            {
                Assert.Equal(draft.Id, changes[AndroidSubscriptionRefresh.PendingInputId]);
                Assert.Contains(AndroidSubscriptionRefresh.Subscriptions, changes.Keys);
                throw new IOException();
            }, JsonSerializerOptions.Default));
        Assert.Null(prefs.RetryInput);
        Assert.Empty(prefs.Feeds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetServerSelectionInvalidatesReservedStartAndStaleFeedRefresh(bool legacyCache)
    {
        var supported = VlessUriParser.Parse(FreshUri);
        var retired = new VlessServerEntry { Protocol = "dns-tunnel", Name = supported.Name, Server = "retired.invalid" };
        var active = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [supported] };
        var old = new SubscriptionEntry { Id = "old", Url = Feed + "/old", Servers = [retired] };
        var initial = new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = active.Url,
            [AndroidSubscriptionRefresh.SelectedName] = supported.Name,
            [AndroidSubscriptionRefresh.UiCommand] = "tile",
            [AndroidSubscriptionRefresh.ImportRevision] = "before-reset",
        };
        if (legacyCache)
            initial[AndroidSubscriptionRefresh.StandaloneServers] = JsonSerializer.Serialize(active.Servers);
        else
        {
            initial[AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { active, old });
            initial[AndroidSubscriptionRefresh.SelectedFeedId] = active.Id;
            initial[AndroidSubscriptionRefresh.SelectedFeedRow] = AndroidSubscriptionRefresh.RowIdentity(supported);
        }
        using var prefs = new PreferenceFile(initial);

        AndroidSubscriptionRefresh.ResetServerSelection(prefs.Standalone, prefs.Read, prefs.Commit, JsonSerializerOptions.Default);

        Assert.Equal(1, prefs.CommitCount);
        Assert.False(AndroidSubscriptionRefresh.IsCurrentSelection("tile", prefs.Read));
        Assert.Null(prefs.Read(AndroidSubscriptionRefresh.SelectedName));
        Assert.Null(prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
        Assert.Null(prefs.Read(AndroidSubscriptionRefresh.SubscriptionUrl));
        Assert.Empty(prefs.Standalone);
        Assert.Equal(supported.Server, Assert.Single(prefs.Feeds.Single(feed => feed.Url == Feed).Servers).Server);
        if (!legacyCache) Assert.Equal(retired.Server, Assert.Single(prefs.Feeds.Single(feed => feed.Id == old.Id).Servers).Server);
        Assert.Throws<InvalidOperationException>(() => AndroidSubscriptionRefresh.Save(active, rejected: false,
            selectingCommand: null, prefs.Read, prefs.Commit, JsonSerializerOptions.Default, "before-reset"));
    }

    [Fact]
    public void MixedImportKeepsSupportedRowWithLeftoverDnsResolverField()
    {
        var retired = new VlessServerEntry { Protocol = "dns-tunnel", Server = "retired.invalid", Name = "retired" };
        var supported = VlessUriParser.Parse(FreshUri);
        supported.DnsResolvers = ["192.0.2.53"];
        var feed = new SubscriptionEntry { Url = Feed, Servers = [retired, supported] };
        using var prefs = new PreferenceFile(new());

        AndroidSubscriptionRefresh.ImportProfile(new ConfigShareDocument { ConfigMode = "subscribe", Subscriptions = [feed] },
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "connect" });

        var resolved = Assert.IsType<VlessServerEntry>(prefs.Resolve("connect"));
        Assert.Equal(supported.Server, resolved.Server);
        Assert.Equal(supported.Server, Assert.Single(prefs.Prepare(resolved).Servers).Server);
        Assert.Equal(supported.Server, Assert.Single(AndroidSubscriptionRefresh.EnabledFeedExits(prefs.Feeds)).Row.Server);
        Assert.Equal(2, Assert.Single(prefs.Feeds).Servers.Count);
    }

    [Theory]
    [InlineData(200, false, false)]
    [InlineData(503, false, false)]
    [InlineData(200, true, false)]
    [InlineData(200, false, true)]
    public async Task ColdConnect_refreshes_the_active_registration_before_resolving_the_exact_pin(
        int status, bool rejected, bool superseded)
    {
        var first = VlessUriParser.Parse(OldTargetUri);
        var secondUri = FreshUri.Replace("#fresh", "#old%20target", StringComparison.Ordinal);
        var second = VlessUriParser.Parse(secondUri);
        var feed = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [first, second] };
        var other = new SubscriptionEntry { Id = "other", Url = Feed, Servers = [first] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { other, feed }),
        });
        prefs.Select(feed, second);
        const string command = "connect";
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = command });
        var active = Assert.IsType<SubscriptionEntry>(AndroidSubscriptionRefresh.ActiveSubscription(prefs.Read, () => prefs.Feeds));
        Assert.Equal(feed.Id, active.Id);

        var body = rejected ? UnsupportedBody : $"{secondUri}\n{OldTargetUri}";
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = superseded ? new OrderedHttp(_ => reply.Task) : new FakeHttpClient().Setup(Feed, body, status);
        try
        {
            var refresh = AndroidSubscriptionRefresh.RefreshAsync(active, prefs.ImportRevision, (updated, reject, revision) =>
                AndroidSubscriptionRefresh.Save(updated, reject, null, prefs.Read, prefs.Commit,
                    JsonSerializerOptions.Default, revision));
            if (superseded)
            {
                prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "stop" });
                reply.SetResult(body);
            }
            if (rejected)
                await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => refresh);
            else
                Assert.Equal(status == 200 ? 2 : 0, await refresh);
        }
        finally
        {
            reply.TrySetResult(body);
            SubscriptionFetcher.Http = previous;
        }

        Assert.Equal(rejected || superseded ? null : second.Server, prefs.Resolve(command)?.Server);
        if (!rejected && !superseded)
        {
            var cache = prefs.Feeds.Single(f => f.Id == active.Id);
            Assert.Equal(status == 200 ? second.Server : first.Server, cache.Servers[0].Server);
        }
    }

    [Theory]
    [InlineData("all-rejected", true)]
    [InlineData("all-rejected", false)]
    [InlineData("mixed", true)]
    [InlineData("mixed", false)]
    [InlineData("transient", true)]
    public async Task ColdConnectSecurityRejectionEvictsLegacyProjectionsWithoutRebindingPins(string result, bool exact)
    {
        const string command = "connect";
        var old = VlessUriParser.Parse(OldTargetUri);
        var feed = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [old] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = Feed,
            [AndroidSubscriptionRefresh.SelectedName] = old.Name!,
            [AndroidSubscriptionRefresh.UiCommand] = command,
            [AndroidSubscriptionRefresh.StandaloneServers] = JsonSerializer.Serialize(new[] { old }),
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed })
        });
        if (exact)
        {
            prefs.Select(feed, old);
            prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "new-connect" });
        }
        var connect = exact ? "new-connect" : command;
        var pending = exact ? Assert.IsType<VlessServerEntry>(prefs.Resolve(connect)) : null;
        var answer = OldTargetUri.Replace("#", "&encryption=synthetic-cipher#", StringComparison.Ordinal);
        if (result == "mixed") answer += "\n" + FreshUri.Replace("#fresh", "#old%20target", StringComparison.Ordinal);
        var http = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(Feed, answer, statusCode: result == "transient" ? 503 : 200);
        try
        {
            var active = Assert.IsType<SubscriptionEntry>(AndroidSubscriptionRefresh.ActiveSubscription(prefs.Read, () => prefs.Feeds));
            var refresh = AndroidSubscriptionRefresh.RefreshAsync(active, prefs.ImportRevision, (updated, rejected, revision) =>
                AndroidSubscriptionRefresh.Save(updated, rejected, null, prefs.Read, prefs.Commit, JsonSerializerOptions.Default, revision));
            if (result == "all-rejected")
                Assert.Equal("VLESS encryption", (await Assert.ThrowsAsync<UnsupportedServerOptionException>(() => refresh)).Option);
            else
                Assert.Equal(result == "mixed" ? 1 : 0, await refresh);

            var saved = Assert.Single(prefs.Feeds);
            if (result == "transient")
            {
                Assert.Equal(old.Server, prefs.GeneratePrimary(Assert.IsType<VlessServerEntry>(prefs.Resolve(connect))));
                Assert.False(saved.CacheRejected);
                return;
            }

            Assert.True(saved.CacheRejected);
            Assert.Empty(prefs.Standalone);
            Assert.Null(prefs.Resolve(connect));
            Assert.Equal(AndroidSubscriptionRefresh.RowIdentity(old), prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
            if (pending != null) Assert.Throws<InvalidOperationException>(() => prefs.Prepare(pending));
            if (result == "mixed")
            {
                var sibling = Assert.Single(saved.Servers);
                Assert.Equal(old.Name, sibling.Name);
                prefs.Select(saved, sibling);
                prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "supported-connect" });
                Assert.Equal("fresh.invalid", prefs.GeneratePrimary(Assert.IsType<VlessServerEntry>(prefs.Resolve("supported-connect"))));
            }
            else
            {
                Assert.Empty(saved.Servers);
                Assert.Null(prefs.Read(AndroidSubscriptionRefresh.SelectedName));
            }
        }
        finally { SubscriptionFetcher.Http = http; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ColdConnect_keeps_an_unavailable_legacy_pin_instead_of_using_its_same_name_neighbor(bool exact)
    {
        var pinned = VlessUriParser.Parse(OldTargetUri);
        var replacement = VlessUriParser.Parse(FreshUri);
        replacement.Name = pinned.Name;
        var saved = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [pinned] };
        var initial = new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = saved.Url,
            [AndroidSubscriptionRefresh.SelectedName] = pinned.Name,
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { saved }),
        };
        if (exact)
        {
            initial[AndroidSubscriptionRefresh.SelectedFeedId] = saved.Id;
            initial[AndroidSubscriptionRefresh.SelectedFeedRow] = AndroidSubscriptionRefresh.RowIdentity(pinned);
        }
        using var prefs = new PreferenceFile(initial);
        var refreshed = new SubscriptionEntry { Id = saved.Id, Url = saved.Url, Servers = [replacement] };

        AndroidSubscriptionRefresh.Save(refreshed, false, null, prefs.Read, prefs.Commit,
            JsonSerializerOptions.Default, prefs.ImportRevision, legacyPin: true);

        var home = AndroidSimpleHomeSources.Read([], prefs.Feeds, prefs.Read, JsonSerializerOptions.Default, legacyPin: true);
        Assert.False(home.AutoPickSelected);
        Assert.Null(prefs.Resolve("qr-command"));
        Assert.Equal(AndroidSubscriptionRefresh.RowIdentity(pinned), prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
    }

    [Fact]
    public void BulkPasteRejectsARepeatedRouteOrAConflictWithoutPartialRows()
    {
        var source = new SubscriptionEntry { Name = "Manual", Servers = [VlessUriParser.Parse(ManualUri)] };
        var first = VlessUriParser.Parse(FreshUri);
        var duplicate = VlessUriParser.Parse(ManualUri.Replace("#manual", "#alias"));
        Assert.Equal(AndroidQuickAdd.Error.Duplicate, AndroidQuickAdd.Append([source], source, [first, duplicate]));
        Assert.Single(source.Servers);
        var dependent = VlessUriParser.Parse(OldTargetUri);
        dependent.DetourVia = "another-hop";
        Assert.Equal(AndroidQuickAdd.Error.MissingHop, AndroidQuickAdd.Append([source], source, [first, dependent]));
        Assert.Single(source.Servers);
        Assert.Null(AndroidQuickAdd.Append([source], source, [first, VlessUriParser.Parse(OldTargetUri)]));
        Assert.Equal(3, source.Servers.Count);
        Assert.Equal(3, source.LastServerCount);
    }

    [Fact]
    public void EditingAFeedRequiresTheSameRegistrationAndDoesNotExposeAUrlAsItsName()
    {
        var source = new SubscriptionEntry { Name = Feed, Url = Feed, Servers = [VlessUriParser.Parse(ManualUri)] };
        var draft = new AndroidSubscriptionEditor(source, "first");
        Assert.Equal(new Uri(Feed).Host, draft.Name);
        Assert.False(draft.Changed);
        draft.Url = "https://new.invalid/private";
        Assert.True(draft.ChangesAddress);
        Assert.Equal(AndroidSubscriptionEditor.Failure.Changed, draft.Save([source], "other"));
        Assert.Equal(Feed, source.Url);
        source.Name = "Changed in another window";
        Assert.Equal(AndroidSubscriptionEditor.Failure.Changed, draft.Save([source], "first"));
        source.Name = Feed;
        Assert.Null(draft.Save([source], "first"));
        Assert.Equal("new.invalid", source.Name);
        Assert.False(draft.Current([source], "first"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EditedAddressCannotShadowAnExistingSourceEvenWhenDisabled(bool enabled)
    {
        var source = new SubscriptionEntry { Url = Feed, Name = "Working" };
        var other = new SubscriptionEntry { Url = "https://other.invalid/private", Enabled = enabled };
        var draft = new AndroidSubscriptionEditor(source, null) { Url = other.Url, Name = "New" };
        Assert.Equal(enabled ? AndroidSubscriptionEditor.Failure.Duplicate : AndroidSubscriptionEditor.Failure.Disabled,
            draft.Save([source, other], null));
        Assert.Equal(Feed, source.Url);
        Assert.Equal("Working", source.Name);
        draft.Url = "file:///test";
        Assert.Equal(AndroidSubscriptionEditor.Failure.Invalid, draft.Save([source, other], null));
        draft.Url = source.Url;
        Assert.Null(draft.Save([source, other], null));
        Assert.Equal("New", source.Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuickAddBindsTheFirstManualExitAndNeverDownloadsTheManualList(bool emptyListExists)
    {
        using var prefs = new PreferenceFile(new());
        if (emptyListExists) Assert.True(prefs.Add(new SubscriptionEntry { Name = "Manual" }));
        var item = Assert.IsType<AndroidQuickAdd>(AndroidQuickAdd.Parse(ManualUri, out _));
        Assert.True(prefs.Change(feeds => item.AddTo(feeds, out _) == null));
        var manual = Assert.Single(prefs.Feeds);
        Assert.True(AndroidSubscriptionRefresh.IsManualServerList(manual));
        Assert.Single(manual.Servers);
        Assert.Empty(prefs.Standalone);
        Assert.False(AndroidSubscriptionRefresh.ShouldRefreshOnConnect(manual, default, DateTimeOffset.UtcNow));
        var home = AndroidSimpleHomeSources.Read([], prefs.Feeds, prefs.Read, JsonSerializerOptions.Default);
        Assert.Equal("manual.invalid", home.Server?.Server);
        Assert.False(home.AutoPickSelected);
        Assert.False(home.HasRefreshableSubscriptions);
        Assert.Equal(manual.Id, home.Selected?.Feed.Id);
        Assert.Equal("qr-command", prefs.Read(AndroidSubscriptionRefresh.UiCommand));
        Assert.Equal("manual.invalid", prefs.Resolve()?.Server);
        var before = prefs.Contents;
        var alias = Assert.IsType<AndroidQuickAdd>(AndroidQuickAdd.Parse(ManualUri.Replace("#manual", "#alias"), out _));
        Assert.False(prefs.Change(feeds => alias.AddTo(feeds, out _) == null));
        Assert.Equal(before, prefs.Contents);
    }

    [Fact]
    public void ResetKeepsManualAndProviderListsUntilExplicitListRemoval()
    {
        var manual = new SubscriptionEntry { Name = "Manual", Url = "", Servers = [VlessUriParser.Parse(ManualUri)] };
        var provider = new SubscriptionEntry { Url = Feed, Servers = [VlessUriParser.Parse(FreshUri)] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { manual, provider }),
            [AndroidSubscriptionRefresh.StandaloneServers] = JsonSerializer.Serialize(new[] { VlessUriParser.Parse(OldTargetUri) }),
            [AndroidSubscriptionRefresh.CustomJson] = "{}"
        });
        AndroidSubscriptionRefresh.ResetServerSelection(prefs.Standalone, prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        Assert.Null(prefs.Read(AndroidSubscriptionRefresh.CustomJson));
        Assert.Empty(prefs.Standalone);
        var kept = Assert.Single(prefs.Feeds, AndroidSubscriptionRefresh.IsManualServerList);
        Assert.Equal("manual.invalid", Assert.Single(kept.Servers).Server);
        Assert.True(prefs.Change(rows => rows.RemoveAll(s => s.Id == kept.Id && s.Url == kept.Url) == 1));
        Assert.Equal("fresh.invalid", Assert.Single(Assert.Single(prefs.Feeds).Servers).Server);
    }

    [Theory]
    [InlineData(ManualUri, true)]
    [InlineData(ManualUri, false)]
    [InlineData(Feed, true)]
    [InlineData(Feed, false)]
    public void QuickAddReplacesOnlyAnEmptyFirstCustomProfile(string input, bool clear)
    {
        const string custom = """{"outbounds":[{"type":"socks","server":"fixture.invalid","server_port":1080}]}""";
        using var prefs = new PreferenceFile(new());
        AndroidSubscriptionRefresh.SaveCustomProfile(custom, prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        if (clear) prefs.Commit(AndroidSubscriptionRefresh.ClearCustomProfile(null, prefs.Read));
        var item = Assert.IsType<AndroidQuickAdd>(AndroidQuickAdd.Parse(input, out _));
        Assert.True(prefs.Change(feeds => item.AddTo(feeds, out _) == null));

        var home = AndroidSimpleHomeSources.Read(prefs.Standalone, prefs.Feeds, prefs.Read, JsonSerializerOptions.Default);
        Assert.False(home.EmptyCustomProfile);
        Assert.Equal("qr-command", prefs.Read(AndroidSubscriptionRefresh.UiCommand));
        Assert.Single(prefs.Feeds);
        if (!clear)
        {
            Assert.Equal("custom", home.Mode);
            Assert.Equal(custom, prefs.Read(AndroidSubscriptionRefresh.CustomJson));
            Assert.Null(home.Server);
            Assert.Null(home.Selected);
            return;
        }

        Assert.Equal("subscribe", home.Mode);
        Assert.Null(prefs.Read(AndroidSubscriptionRefresh.CustomJson));
        Assert.Equal(Assert.Single(prefs.Feeds).Id, prefs.Read(AndroidSubscriptionRefresh.SelectedFeedId));
        if (input == Feed) Assert.Equal(Feed, prefs.SimpleInput);
        else Assert.Equal("manual.invalid", home.Server?.Server);
    }

    [Fact]
    public void ClearingCustomDoesNotActivateAnExistingRouteOrHideItFromThePicker()
    {
        using var prefs = new PreferenceFile(new());
        Assert.True(prefs.Add(new SubscriptionEntry { Url = Feed, Servers = [VlessUriParser.Parse(OldTargetUri)] }));
        AndroidSubscriptionRefresh.SaveCustomProfile("{}", prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        prefs.Commit(AndroidSubscriptionRefresh.ClearCustomProfile(null, prefs.Read));
        var item = Assert.IsType<AndroidQuickAdd>(AndroidQuickAdd.Parse(ManualUri, out _));
        Assert.True(prefs.Change(feeds => item.AddTo(feeds, out _) == null));
        var home = AndroidSimpleHomeSources.Read(prefs.Standalone, prefs.Feeds, prefs.Read, JsonSerializerOptions.Default);
        Assert.True(home.EmptyCustomProfile);
        Assert.Null(home.Server);
        Assert.Null(home.Selected);
        Assert.Equal(2, home.Rows.Count);
        Assert.Null(prefs.Resolve());

        var selected = home.Rows.Single(row => row.Row.Server == "manual.invalid");
        prefs.Select(selected.Feed, selected.Row);
        Assert.Equal("manual.invalid", prefs.Resolve()?.Server);
    }

    [Fact]
    public void QuickAddGeneratedNameUsesOnlyTheHostAndFollowsProviderChanges()
    {
        var feeds = new List<SubscriptionEntry>();
        var item = new AndroidQuickAdd("https://fixture.invalid/path?example=abc", []);
        Assert.Null(item.AddTo(feeds, out var saved));
        Assert.NotNull(saved);
        Assert.Equal("fixture.invalid", saved.Name);
        var draft = new AndroidSubscriptionEditor(saved, "before") { Url = "https://next.invalid/new" };
        Assert.Null(draft.Save(feeds, "before"));
        Assert.Equal("next.invalid", saved.Name);
        Assert.Equal(AndroidQuickAdd.Error.Invalid, new AndroidQuickAdd("not a url", []).AddTo(feeds, out _));
        Assert.Single(feeds);
    }

    [Fact]
    public void QuickAddPreservesActiveChoiceAndKeepsSameNameExitsDistinct()
    {
        using var prefs = new PreferenceFile(new());
        var active = new SubscriptionEntry { Url = Feed, Servers = [VlessUriParser.Parse(OldTargetUri)] };
        Assert.True(prefs.Add(active));
        prefs.Select(active, active.Servers[0]);
        var previous = prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow);
        foreach (var input in new[] { ManualUri, FreshUri.Replace("#fresh", "#manual"), Feed + "/other" })
        {
            var item = Assert.IsType<AndroidQuickAdd>(AndroidQuickAdd.Parse(input, out _));
            Assert.True(prefs.Change(feeds => item.AddTo(feeds, out _) == null));
            Assert.Equal(previous, prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
            Assert.Equal("exit.invalid", prefs.Resolve()?.Server);
        }
        Assert.Equal(3, prefs.Feeds.Count);
        Assert.Equal(2, prefs.Feeds.Single(AndroidSubscriptionRefresh.IsManualServerList).Servers.Count);
        Assert.Equal("qr-command", prefs.Read(AndroidSubscriptionRefresh.UiCommand));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuickAddCannotDuplicateOrReenableASavedFeed(bool enabled)
    {
        using var prefs = new PreferenceFile(new());
        var item = Assert.IsType<AndroidQuickAdd>(AndroidQuickAdd.Parse(Feed, out _));
        Assert.True(prefs.Add(new SubscriptionEntry { Url = Feed, Enabled = enabled }));
        var before = prefs.Contents;
        AndroidQuickAdd.Error? error = null;
        Assert.False(prefs.Change(feeds => (error = item.AddTo(feeds, out _)) == null));
        Assert.Equal(enabled ? AndroidQuickAdd.Error.Duplicate : AndroidQuickAdd.Error.Disabled, error);
        Assert.Equal(before, prefs.Contents);
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("https://bad host.invalid")]
    [InlineData("not a link")]
    [InlineData(RetiredUri)]
    [InlineData("naive+https://example.invalid")]
    [InlineData(ManualUri + "\n" + FreshUri)]
    public void QuickAddRejectsInvalidOrIncompleteInput(string text) =>
        Assert.Null(AndroidQuickAdd.Parse(text, out _));

    [Fact]
    public void ColdConnect_does_not_reuse_a_freshness_timestamp_from_an_earlier_app_process()
    {
        var opened = DateTimeOffset.UtcNow;
        var feed = new SubscriptionEntry { Servers = [VlessUriParser.Parse(OldTargetUri)] };

        feed.LastRefreshedAt = opened.AddSeconds(-1);
        Assert.True(AndroidSubscriptionRefresh.ShouldRefreshOnConnect(feed, opened, opened));
        feed.LastRefreshedAt = opened;
        Assert.False(AndroidSubscriptionRefresh.ShouldRefreshOnConnect(feed, opened, opened.AddMinutes(1)));
        Assert.True(AndroidSubscriptionRefresh.ShouldRefreshOnConnect(feed, opened, opened.AddMinutes(5)));
        feed.Servers.Clear();
        Assert.True(AndroidSubscriptionRefresh.ShouldRefreshOnConnect(feed, opened, opened.AddMinutes(1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoSelect_for_connect_publishes_only_for_the_owning_command(bool superseded)
    {
        var old = VlessUriParser.Parse(OldTargetUri);
        var winner = VlessUriParser.Parse(FreshUri);
        var feed = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [old, winner] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.ConfigMode] = "subscribe",
            [AndroidSubscriptionRefresh.SubscriptionUrl] = feed.Url,
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed }),
        });
        const string command = "qr-command";
        if (superseded)
            prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "stop" });

        var saved = AndroidSubscriptionRefresh.SaveFeedSelection(feed, winner, command, prefs.Feeds, prefs.Read,
            prefs.Commit, JsonSerializerOptions.Default, requireVerifiedSource: true);

        Assert.Equal(!superseded, saved);
        Assert.Equal(superseded ? null : winner.Server, prefs.Resolve(command)?.Server);
        Assert.Equal(!superseded, AndroidSubscriptionRefresh.HasAutoPickedRow(prefs.Read));
    }

    [Theory]
    [InlineData(null, true, true, true)]
    [InlineData(null, false, true, false)]
    [InlineData("subscribe", true, true, true)]
    [InlineData("subscribe", true, false, false)]
    [InlineData("subscribe", false, true, false)]
    [InlineData("manual", true, true, false)]
    [InlineData("custom", true, true, false)]
    public void AdvancedLanding_UsesTheEnabledSavedSourceWithoutRebinding(
        string? mode, bool enabled, bool saved, bool expected)
    {
        var feed = new SubscriptionEntry { Id = "feed", Url = Feed, Enabled = enabled };
        var initial = new Dictionary<string, string>
        {
            [AndroidSubscriptionRefresh.SelectedFeedId] = feed.Id,
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed }),
        };
        if (mode != null) initial[AndroidSubscriptionRefresh.ConfigMode] = mode;
        if (saved) initial[AndroidSubscriptionRefresh.SubscriptionUrl] = feed.Url;
        using var prefs = new PreferenceFile(initial);
        var original = prefs.Contents;

        Assert.Equal(expected, AndroidSubscriptionRefresh.HasActiveSubscription(prefs.Read, () => prefs.Feeds));
        Assert.Equal(original, prefs.Contents);
        Assert.Equal(0, prefs.CommitCount);
    }

    [Fact]
    public void GroupedSubscriptionExits_RetainProviderAndRowIdentityAndLeaveHopsInCache()
    {
        var everyday = new VlessServerEntry { Name = "same", Server = "first.invalid", Protocol = "vless" };
        var preferred = new VlessServerEntry { Name = "same", Server = "second.invalid", Protocol = "vless" };
        var fallback = new VlessServerEntry { Name = "same", Server = "third.invalid", Protocol = "shadowsocks" };
        var hop = new VlessServerEntry { Name = "same", Server = "hop.invalid", Protocol = "turnrelay", OutboundId = "hop" };
        preferred.DetourVia = hop.OutboundId;
        var first = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [fallback, everyday] };
        var second = new SubscriptionEntry { Id = "b", Url = Feed, Servers = [hop, preferred] };
        var hidden = new SubscriptionEntry { Id = "c", Enabled = false, Servers = [new() { Protocol = "tuic" }] };
        var feeds = new List<SubscriptionEntry> { first, second, hidden };
        var prefs = new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.SubscriptionUrl] = second.Url,
            [AndroidSubscriptionRefresh.SelectedFeedId] = second.Id,
            [AndroidSubscriptionRefresh.SelectedFeedRow] = AndroidSubscriptionRefresh.RowIdentity(preferred),
        };

        var groups = ProtocolGroups.Group(AndroidSubscriptionRefresh.EnabledFeedExits(feeds), row => row.Row);
        Assert.Equal(new[] { ProtocolGroup.Daily, ProtocolGroup.Fallback }, groups.Select(group => group.Key));
        Assert.Equal(new[] { everyday, preferred }, groups[0].Select(row => row.Row));
        Assert.Equal(new[] { first, second }, groups[0].Select(row => row.Feed));
        Assert.Same(fallback, Assert.Single(groups[1]).Row);
        Assert.Contains(hop, second.Servers);

        var choice = Assert.IsType<AndroidSubscriptionRefresh.FeedRow>(
            AndroidSubscriptionRefresh.FindFeedRow(feeds, key => prefs.GetValueOrDefault(key)));
        Assert.Null(choice.In(first));
        Assert.Same(preferred, choice.In(second));
    }

    [Fact]
    public void HopOnlyHint_AppliesOnlyToOneEnabledFeedContainingValidHops()
    {
        var hop = new VlessServerEntry { Server = "hop.invalid", Protocol = "turnrelay" };
        var missingEndpoint = new VlessServerEntry { Protocol = "turnrelay" };
        var exit = new VlessServerEntry { Server = "exit.invalid", Protocol = "vless" };
        var hopOnly = new SubscriptionEntry { Servers = [hop] };
        var disabled = new SubscriptionEntry { Enabled = false, Servers = [hop] };
        var empty = new SubscriptionEntry();
        var mixed = new SubscriptionEntry { Servers = [hop, exit] };
        var malformed = new SubscriptionEntry { Servers = [hop, missingEndpoint] };

        Assert.True(AndroidSubscriptionRefresh.HasSingleHopOnlyFeed([hopOnly]));
        Assert.False(AndroidSubscriptionRefresh.HasSingleHopOnlyFeed([disabled]));
        Assert.False(AndroidSubscriptionRefresh.HasSingleHopOnlyFeed([empty]));
        Assert.False(AndroidSubscriptionRefresh.HasSingleHopOnlyFeed([mixed]));
        Assert.False(AndroidSubscriptionRefresh.HasSingleHopOnlyFeed([malformed]));
        Assert.False(AndroidSubscriptionRefresh.HasSingleHopOnlyFeed([hopOnly, disabled]));
        Assert.False(AndroidSubscriptionRefresh.HasSingleHopOnlyFeed([hopOnly, empty]));
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(200, true)]
    [InlineData(503, false)]
    [InlineData(503, true)]
    public async Task QrReimport_EvictsRejectedCacheButKeepsUsableDataOnNetworkFailure(int status, bool manualSelected)
    {
        var oldTarget = VlessUriParser.Parse(OldTargetUri);
        var aliasTarget = VlessUriParser.Parse(DuplicateTargetUri);
        var manual = VlessUriParser.Parse(ManualUri);
        var feed = new SubscriptionEntry { Id = "feed", Url = Feed, UserInfo = "first quota", Servers = [oldTarget], LastServerCount = 1 };
        var other = new SubscriptionEntry
        {
            Id = "other", Url = "https://fixture.invalid/FEED", Enabled = false, UserInfo = "offline quota",
            Servers = [new() { Name = "other server", Server = "other.invalid" }], LastServerCount = 1
        };
        var duplicate = new SubscriptionEntry
        {
            Id = "duplicate", Name = "second registration", Url = Feed, Enabled = !manualSelected, UserInfo = "second quota",
            Servers = [oldTarget, aliasTarget], LastServerCount = 2
        };
        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { feed, other, duplicate }),
            ["servers_json"] = JsonSerializer.Serialize(new[] { oldTarget, aliasTarget, manual }),
            ["selected_server_name"] = manualSelected ? manual.Name : oldTarget.Name,
            ["config_mode"] = manualSelected ? "manual" : "subscribe",
            [manualSelected ? "vless_uri" : "subscription_url"] = manualSelected ? ManualUri : Feed,
            ["theme"] = "light"
        });
        var before = prefs.Contents;
        var detached = JsonSerializer.Deserialize<List<SubscriptionEntry>>(prefs.Read("subscriptions_json")!)![0];
        Task<int> Refresh() => ReimportAsync(detached, prefs, UnsupportedBody, status);

        if (status == 503)
        {
            Assert.Equal(0, await Refresh());
            Assert.Equal(0, prefs.CommitCount);
            Assert.Equal(before, prefs.Contents);
            return;
        }

        await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(Refresh);
        Assert.Equal(1, prefs.CommitCount);
        var saved = prefs.Reload();
        var feeds = JsonSerializer.Deserialize<List<SubscriptionEntry>>(saved["subscriptions_json"])!;
        Assert.Empty(feeds[0].Servers);
        Assert.Equal(0, feeds[0].LastServerCount);
        Assert.Equal(feed.UserInfo, feeds[0].UserInfo);
        Assert.NotNull(feeds[0].LastRefreshedAt);
        Assert.Equal(JsonSerializer.Serialize(other), JsonSerializer.Serialize(feeds[1]));
        var savedDuplicate = Assert.Single(feeds, s => s.Id == duplicate.Id);
        Assert.Empty(savedDuplicate.Servers);
        Assert.Equal(0, savedDuplicate.LastServerCount);
        Assert.Equal(feeds[0].LastRefreshedAt, savedDuplicate.LastRefreshedAt);
        Assert.Equal(duplicate.Name, savedDuplicate.Name);
        Assert.Equal(duplicate.Enabled, savedDuplicate.Enabled);
        Assert.Equal(duplicate.UserInfo, savedDuplicate.UserInfo);
        var standalone = JsonSerializer.Deserialize<List<VlessServerEntry>>(saved["servers_json"])!;
        Assert.Equal(manual.Server, Assert.Single(standalone).Server);
        Assert.Equal("light", saved["theme"]);
        if (manualSelected)
        {
            Assert.Equal(manual.Name, saved["selected_server_name"]);
            Assert.Equal(ManualUri, saved["vless_uri"]);
            Assert.Equal("manual", saved["config_mode"]);
        }
        else
        {
            Assert.NotEqual(oldTarget.Name, saved.GetValueOrDefault("selected_server_name"));
            Assert.Equal(Feed, saved["subscription_url"]);
        }
    }

    [Fact]
    public void SaveServerLinks_KeepsTheHopAndSelectsTheChainedTarget()
    {
        var hop = new VlessServerEntry
        {
            Name = "relay",
            Protocol = "turnrelay",
            Server = "203.0.113.20",
            Port = 53492,
            OutboundId = "turnrelay-hop-1",
            TurnRelay = new TurnRelayConfig
            {
                TurnServer = "192.0.2.10:3478",
                TurnUsername = "user",
                TurnPassword = "secret",
                Password = "exit-secret",
                ServerFingerprint = new string('a', 64),
                Connections = 2,
                Mode = "dtls",
            },
        };
        const string targetUri =
            "vless://00000000-0000-4000-8000-000000000001@exit.invalid:443?security=none" +
            "&outbound=target-1&detour=turnrelay-hop-1#exit";
        var target = VlessUriParser.Parse(targetUri);

        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[]
            {
                new SubscriptionEntry { Url = Feed, Servers = [VlessUriParser.Parse(targetUri)] }
            })
        });
        var saved = AndroidSubscriptionRefresh.SaveServerLinks(
            new[] { hop, target }, targetUri, "qr-command",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default);

        Assert.True(saved);
        Assert.Equal(2, prefs.Standalone.Count);
        Assert.Equal("exit", prefs.Read(AndroidSubscriptionRefresh.SelectedName));
        Assert.Equal(targetUri, prefs.Read(AndroidSubscriptionRefresh.ManualUri));
        Assert.Equal("manual", prefs.Read(AndroidSubscriptionRefresh.ConfigMode));

        var resolved = Assert.IsType<VlessServerEntry>(prefs.Resolve("qr-command"));
        var config = prefs.Prepare(resolved);
        Assert.Contains(config.Servers, row => row.IsTurnRelay && row.OutboundId == "turnrelay-hop-1");

        prefs.Commit(new Dictionary<string, string?>
        {
            ["servers_json"] = JsonSerializer.Serialize(new[] { hop })
        });
        Assert.Null(prefs.Resolve("qr-command"));
    }

    [Fact]
    public async Task QrReimport_LegacySubscriptionCannotReloadItsFlattenedStandaloneCache()
    {
        var old = VlessUriParser.Parse(OldTargetUri);
        using var prefs = new PreferenceFile(new()
        {
            ["subscription_url"] = Feed,
            ["servers_json"] = JsonSerializer.Serialize(new[] { old }),
            ["selected_server_name"] = old.Name,
            ["vless_uri"] = OldTargetUri,
            ["config_mode"] = "subscribe"
        });
        // The old single-feed format did not persist an ID.
        var legacy = new SubscriptionEntry { Url = Feed, Servers = [old] };
        await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => ReimportAsync(legacy, prefs, UnsupportedBody));

        var saved = prefs.Reload();
        Assert.Empty(JsonSerializer.Deserialize<List<VlessServerEntry>>(saved["servers_json"])!);
        var registered = Assert.Single(JsonSerializer.Deserialize<List<SubscriptionEntry>>(saved["subscriptions_json"])!);
        Assert.Equal(Feed, registered.Url);
        Assert.Empty(registered.Servers);
        Assert.False(saved.ContainsKey("selected_server_name"));
        Assert.False(saved.ContainsKey("vless_uri"));
    }

    [Fact]
    public async Task ValidQrImport_SelectsTheSubscriptionAndKeepsTheSavedCustomConfig()
    {
        var feed = new SubscriptionEntry { Id = "feed", Url = Feed, Enabled = false };
        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { feed }),
            ["config_mode"] = "custom",
            ["custom_config_name"] = "previous config"
        });

        Assert.Equal(1, await ReimportAsync(feed, prefs, FreshUri));

        var saved = prefs.Reload();
        Assert.Equal("subscribe", saved["config_mode"]);
        Assert.Equal("fresh", saved["selected_server_name"]);
        Assert.Equal(Feed, saved["subscription_url"]);
        Assert.Equal("previous config", saved["custom_config_name"]);
        var registered = Assert.Single(JsonSerializer.Deserialize<List<SubscriptionEntry>>(saved["subscriptions_json"])!);
        Assert.True(registered.Enabled);
        Assert.Equal("fresh.invalid", Assert.Single(registered.Servers).Server);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QrRejection_PreservesProfilesWithIndependentOwners(bool otherEnabled)
    {
        var shared = VlessUriParser.Parse(OldTargetUri);
        var manual = VlessUriParser.Parse(ManualUri);
        var retired = VlessUriParser.Parse(DuplicateTargetUri);
        var first = new SubscriptionEntry { Id = "first", Url = Feed, Servers = [shared] };
        var duplicate = new SubscriptionEntry { Id = "second", Url = Feed, Servers = [manual, retired] };
        var other = new SubscriptionEntry { Id = "other", Url = "https://fixture.invalid/FEED", Enabled = otherEnabled, Servers = [shared] };
        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { first, duplicate, other }),
            ["servers_json"] = JsonSerializer.Serialize(new[] { shared, manual, retired }),
            ["subscription_url"] = Feed,
            ["selected_server_name"] = manual.Name,
            ["vless_uri"] = ManualUri,
            ["config_mode"] = "manual"
        });

        await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => ReimportAsync(first, prefs, UnsupportedBody));

        var saved = prefs.Reload();
        var feeds = JsonSerializer.Deserialize<List<SubscriptionEntry>>(saved["subscriptions_json"])!;
        Assert.Empty(feeds[0].Servers);
        Assert.Empty(feeds[1].Servers);
        Assert.Equal(JsonSerializer.Serialize(other), JsonSerializer.Serialize(feeds[2]));
        Assert.Equal(JsonSerializer.Serialize(new[] { shared, manual }), saved["servers_json"]);
        Assert.Equal(manual.Name, saved["selected_server_name"]);
        Assert.Equal(ManualUri, saved["vless_uri"]);
        Assert.Equal("manual", saved["config_mode"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentRefreshes_DuplicateRegistrationsCommitInRequestOrder(bool rejectFirst)
    {
        var first = new SubscriptionEntry { Id = "first", Url = Feed, Servers = [VlessUriParser.Parse(OldTargetUri)] };
        var second = new SubscriptionEntry { Id = "second", Url = Feed, Servers = [VlessUriParser.Parse(DuplicateTargetUri)] };
        var manual = VlessUriParser.Parse(ManualUri);
        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { first, second }),
            ["servers_json"] = JsonSerializer.Serialize(new[] { first.Servers[0], second.Servers[0], manual }),
            ["subscription_url"] = Feed,
            ["selected_server_name"] = second.Servers[0].Name
        });
        List<SubscriptionEntry> Reopen() => JsonSerializer.Deserialize<List<SubscriptionEntry>>(prefs.Read("subscriptions_json")!)!;
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCommitVisible = false;
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = new OrderedHttp(async requestNumber =>
        {
            if (requestNumber == 1)
            {
                firstStarted.SetResult();
                await releaseFirst.Task;
            }
            else
            {
                var snapshot = Reopen();
                firstCommitVisible = rejectFirst ? snapshot.All(s => s.Servers.Count == 0)
                    : snapshot[0].Servers.Single().Name == "fresh";
            }
            var reject = requestNumber == 1 ? rejectFirst : !rejectFirst;
            return reject ? UnsupportedBody : FreshUri;
        });
        try
        {
            Task<int> Refresh(SubscriptionEntry entry) => AndroidSubscriptionRefresh.RefreshAsync(entry, prefs.ImportRevision, (updated, rejected, revision) =>
                AndroidSubscriptionRefresh.Save(updated, rejected, null, prefs.Read, prefs.Commit, JsonSerializerOptions.Default, revision));

            var earlier = Refresh(first);
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var later = Refresh(second);
            releaseFirst.SetResult();
            var rejected = rejectFirst ? earlier : later;
            var accepted = rejectFirst ? later : earlier;
            await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => rejected);
            Assert.Equal(1, await accepted);
            Assert.True(firstCommitVisible);
            Assert.Equal(2, prefs.CommitCount);

            var saved = Reopen();
            Assert.Empty(saved[0].Servers);
            if (rejectFirst)
                Assert.Equal("fresh.invalid", Assert.Single(saved[1].Servers).Server);
            else
                Assert.Empty(saved[1].Servers);
            Assert.Null(prefs.Read("selected_server_name"));
            var standalone = JsonSerializer.Deserialize<List<VlessServerEntry>>(prefs.Read("servers_json")!)!;
            Assert.Equal(manual.Server, Assert.Single(standalone).Server);
        }
        finally
        {
            releaseFirst.TrySetResult();
            SubscriptionFetcher.Http = previous;
        }
    }

    [Theory]
    [InlineData("free", false)]
    [InlineData("free", true)]
    [InlineData("subscription", false)]
    [InlineData("subscription", true)]
    [InlineData("disconnect", false)]
    [InlineData("disconnect", true)]
    public async Task SelectingRefresh_CannotReplaceNewerCommandAfterPreferencesReopen(string later, bool reject)
    {
        var old = VlessUriParser.Parse(OldTargetUri);
        var manual = VlessUriParser.Parse(ManualUri);
        var feed = new SubscriptionEntry { Id = "first", Url = Feed, Enabled = false, Servers = [old] };
        var second = new SubscriptionEntry { Id = "second", Url = "https://fixture.invalid/other", Enabled = false };
        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { feed, second }),
            ["servers_json"] = JsonSerializer.Serialize(new[] { old, manual }),
            ["config_mode"] = "manual",
            ["vless_uri"] = ManualUri,
            ["selected_server_name"] = manual.Name,
        });
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = new OrderedHttp(async request =>
        {
            if (request != 1) return FreshUri.Replace("fresh", "second");
            firstStarted.SetResult();
            await release.Task;
            return reject ? UnsupportedBody : FreshUri;
        });

        var selectionResult = true;
        Task<int> EarlyRefresh() => AndroidSubscriptionRefresh.RefreshAsync(feed, prefs.ImportRevision, (row, rejected, revision) =>
            selectionResult = AndroidSubscriptionRefresh.Save(row, rejected, "qr-command",
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default, revision));
        var early = EarlyRefresh();
        try
        {
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "newer" });
            if (later == "free")
            {
                var uri = ManualUri.Replace("manual", "free");
                Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(VlessUriParser.Parse(uri), uri, "newer",
                    prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
            }
            else if (later == "subscription")
            {
                bool selected = false;
                var secondCount = await AndroidSubscriptionRefresh.RefreshAsync(second, prefs.ImportRevision, (row, rejected, revision) =>
                    selected = AndroidSubscriptionRefresh.Save(row, rejected, "newer", prefs.Read, prefs.Commit,
                        JsonSerializerOptions.Default, revision)).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                Assert.True(selected);
                Assert.Equal(1, secondCount);
            }
            var selectedState = prefs.Reload();
            release.SetResult();
            if (reject) await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => early);
            else Assert.Equal(1, await early);

            var reopened = prefs.Reload();
            foreach (var key in new[] { "vpn_ui_command", "selected_server_name", "vless_uri", "subscription_url", "config_mode" })
                Assert.Equal(selectedState.GetValueOrDefault(key), reopened.GetValueOrDefault(key));
            Assert.False(selectionResult);
            var saved = JsonSerializer.Deserialize<List<SubscriptionEntry>>(reopened["subscriptions_json"])!;
            Assert.False(saved[0].Enabled);
            if (reject) Assert.Empty(saved[0].Servers);
            else Assert.Equal("fresh.invalid", Assert.Single(saved[0].Servers).Server);
            Assert.Equal(later == "subscription", saved[1].Enabled);
            if (later == "subscription") Assert.Equal("second.invalid", Assert.Single(saved[1].Servers).Server);
            var standalone = JsonSerializer.Deserialize<List<VlessServerEntry>>(reopened["servers_json"])!;
            Assert.DoesNotContain(standalone, row => row.Server == old.Server);
            Assert.Contains(standalone, row => row.Server == manual.Server);

            var before = prefs.Contents;
            Assert.False(AndroidSubscriptionRefresh.SaveSingleServer(old, OldTargetUri, "qr-command",
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
            Assert.Equal(before, prefs.Contents);
        }
        finally
        {
            release.TrySetResult();
            try { await early; }
            catch (UnsupportedSubscriptionChainException) { }
            finally { SubscriptionFetcher.Http = previous; }
        }
    }

    [Fact]
    public void SimpleConnect_UnchangedPaddedFreeUriKeepsTheSelectedServerWithAnotherSubscription()
    {
        var other = new SubscriptionEntry { Url = Feed, Enabled = true, Servers = [ServerUriParser.Parse(OldTargetUri)] };
        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { other }),
            ["subscription_url"] = Feed,
            ["selected_server_name"] = other.Servers[0].Name,
            ["config_mode"] = "subscribe"
        });
        const string raw = " " + FreshUri + "\t";
        Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(raw), raw, "qr-command",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));

        var reopened = prefs.Reload();
        var saved = reopened["vless_uri"];
        Assert.Equal(raw, saved);
        Assert.False(AndroidSubscriptionRefresh.HasServerInputEdit(FreshUri, saved));
        Assert.False(AndroidSubscriptionRefresh.HasServerInputEdit(raw, FreshUri));
        Assert.True(AndroidSubscriptionRefresh.HasServerInputEdit(OldTargetUri, saved));
        var selected = Assert.Single(JsonSerializer.Deserialize<List<VlessServerEntry>>(reopened["servers_json"])!,
            row => row.Name == reopened["selected_server_name"]);
        Assert.True(selected.UseAsSingleOutbound);
        Assert.Equal("fresh.invalid", selected.Server);
        Assert.Equal("manual", reopened["config_mode"]);
        var retained = Assert.Single(JsonSerializer.Deserialize<List<SubscriptionEntry>>(reopened["subscriptions_json"])!);
        Assert.True(retained.Enabled);
        Assert.Equal(other.Servers[0].Server, Assert.Single(retained.Servers).Server);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManualEditResolvesTheTypedServerAfterReopenWithAnotherFeedEnabled(bool legacyScalar)
    {
        var feed = new SubscriptionEntry { Url = Feed, Enabled = true, Servers = [ServerUriParser.Parse(OldTargetUri)] };
        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { feed }),
            ["config_mode"] = "manual",
            ["vless_uri"] = ManualUri
        });
        if (!legacyScalar)
        {
            Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(FreshUri), FreshUri, "qr-command",
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
            Assert.True(AndroidSubscriptionRefresh.HasServerInputEdit(ManualUri, prefs.Read("vless_uri")));
            Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(ManualUri), ManualUri, "qr-command",
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
            var accepted = prefs.Contents;
            Assert.False(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(FreshUri), FreshUri, "obsolete",
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
            Assert.Equal(accepted, prefs.Contents);
        }

        else
        {
            // The old Simple summary saved this unrelated name immediately after the manual edit.
            prefs.Commit(new Dictionary<string, string?> { ["selected_server_name"] = feed.Servers[0].Name });
        }
        var active = prefs.Resolve();
        Assert.NotNull(active);
        Assert.Equal(ServerUriParser.Parse(ManualUri).Server, active.Server);
        Assert.True(active.UseAsSingleOutbound);
        var afterMigration = prefs.Contents;
        Assert.Equal(active.Server, prefs.Resolve()?.Server);
        Assert.Equal(afterMigration, prefs.Contents);
        Assert.Equal(active.Name, prefs.Read("selected_server_name"));
        var feeds = prefs.Feeds;
        Assert.True(Assert.Single(feeds).Enabled);
        Assert.Equal("exit.invalid", Assert.Single(feeds[0].Servers).Server);
    }

    [Fact]
    public void SharedManualProfileReplacesSelectionBeforeTheNextConnect()
    {
        using var prefs = new PreferenceFile(new());
        Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(FreshUri), FreshUri, "qr-command",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        var snapshot = ConfigShareDocument.TryParse(ConfigShareDocument.Serialize(new ConfigShareDocument
        {
            ConfigMode = "manual", ManualVlessUri = ManualUri
        })).Document!;
        AndroidSubscriptionRefresh.ImportProfile(snapshot, prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        Assert.False(AndroidSubscriptionRefresh.HasServerInputEdit(ManualUri, prefs.Read("vless_uri")));
        Assert.False(AndroidSubscriptionRefresh.IsCurrentSelection("qr-command", prefs.Read));
        Assert.Equal("qr-command", prefs.Read(AndroidSubscriptionRefresh.UiCommand));
        var chosen = prefs.Resolve();
        Assert.NotNull(chosen);
        Assert.True(chosen.UseAsSingleOutbound);
        Assert.Equal("manual.invalid", chosen.Server);
        var beforeFailure = prefs.Contents;
        Assert.False(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(FreshUri), FreshUri, "qr-command",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        snapshot.ManualVlessUri = "invalid";
        Assert.Throws<FormatException>(() => AndroidSubscriptionRefresh.ImportProfile(snapshot, prefs.Read, prefs.Commit,
            JsonSerializerOptions.Default));
        Assert.Equal(beforeFailure, prefs.Contents);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectedFeedOwnsItsDisplayNameAfterReopen(bool useRefresh)
    {
        var manual = ServerUriParser.Parse(ManualUri);
        var a = ServerUriParser.Parse(OldTargetUri);
        var b = ServerUriParser.Parse(FreshUri);
        a.Name = b.Name = manual.Name;
        var feed = new SubscriptionEntry { Url = Feed, Id = "feed", Servers = [b] };
        var other = new SubscriptionEntry { Url = Feed, Id = "other", Servers = [a] };
        using var prefs = new PreferenceFile(new()
        {
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { other, feed })
        });
        Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(manual, ManualUri, "qr-command",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        if (useRefresh)
            Assert.True(AndroidSubscriptionRefresh.Save(feed, false, "qr-command", prefs.Read, prefs.Commit,
                JsonSerializerOptions.Default, prefs.ImportRevision));
        else
            Assert.True(AndroidSubscriptionRefresh.SaveFeedSelection(feed, b, null, prefs.Feeds, prefs.Read, prefs.Commit,
                JsonSerializerOptions.Default));
        var chosen = prefs.Resolve();
        Assert.NotNull(chosen);
        Assert.Equal("fresh.invalid", chosen.Server);
        Assert.Equal(feed.Id, prefs.Read(AndroidSubscriptionRefresh.SelectedFeedId));
        var config = prefs.Prepare(chosen);
        Assert.Equal(3, config.GetActiveServers().Count);
        Assert.Equal("fresh.invalid", config.GetActiveServers()[0].Server);

        // Old clients saved only the subscription URL. A retained manual row cannot shadow that source.
        other.Url += "/other";
        prefs.Commit(new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.SelectedFeedId] = null,
            [AndroidSubscriptionRefresh.SelectedFeedRow] = null,
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { other, feed })
        });
        Assert.Equal("fresh.invalid", prefs.Resolve()?.Server);
    }

    [Fact]
    public void LegacyPickerNameOverridesAnOlderUrlOnlyWhenUnambiguous()
    {
        var a = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [ServerUriParser.Parse(OldTargetUri)] };
        var b = new SubscriptionEntry { Id = "b", Url = Feed + "/b", Servers = [ServerUriParser.Parse(FreshUri)] };
        using var prefs = new PreferenceFile(new()
        {
            ["subscription_url"] = a.Url, ["selected_server_name"] = b.Servers[0].Name,
            ["subscriptions_json"] = JsonSerializer.Serialize(new[] { a, b })
        });
        Assert.Equal(b.Url, prefs.SimpleInput);
        Assert.Equal("fresh.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
        Assert.Equal(b.Id, prefs.Read(AndroidSubscriptionRefresh.SelectedFeedId));
        Assert.Equal(b.Url, prefs.Read("subscription_url"));

        a.Servers[0].Name = b.Servers[0].Name;
        prefs.Commit(new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.SelectedFeedId] = null, [AndroidSubscriptionRefresh.SelectedFeedRow] = null,
            ["subscription_url"] = a.Url, ["subscriptions_json"] = JsonSerializer.Serialize(new[] { a, b })
        });
        Assert.Equal("exit.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("disable")]
    [InlineData("change-url")]
    [InlineData("remove-last")]
    public void RegistrationEditReconcilesSelectionAndUnchangedSimpleInput(string edit)
    {
        var a = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [ServerUriParser.Parse(OldTargetUri)] };
        var b = new SubscriptionEntry { Id = "b", Url = Feed + "/b", Enabled = edit != "remove-last", Servers = [ServerUriParser.Parse(FreshUri)] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { a, b }) });
        prefs.Select(a, a.Servers[0]);
        var displayed = prefs.SimpleInput;
        var pending = prefs.Resolve()!;
        var next = prefs.Feeds;
        if (edit == "change-url") next[0].Url = Feed + "/edited";
        else if (edit == "disable") next[0].Enabled = false;
        else next.RemoveAt(0);
        prefs.Edit(next);

        var savedInput = prefs.SimpleInput;
        var expectedUrl = edit == "change-url" ? next[0].Url : edit == "remove-last" ? string.Empty : b.Url;
        Assert.Equal(expectedUrl, savedInput);
        var rebound = AndroidSubscriptionRefresh.RebindSimpleInput(displayed, displayed, savedInput);
        Assert.Equal(expectedUrl, rebound);
        Assert.False(AndroidSubscriptionRefresh.HasServerInputEdit(rebound, savedInput));
        Assert.Equal(edit == "change-url" ? expectedUrl : null, prefs.SubscriptionToRefresh(rebound));
        Assert.Equal(b.Servers[0].Server, prefs.Feeds.Single(f => f.Id == "b").Servers.Single().Server);
        Assert.Throws<InvalidOperationException>(() => prefs.GeneratePrimary(pending));
        if (edit == "change-url" || edit == "remove-last")
        {
            Assert.Null(prefs.Resolve());
            Assert.Null(prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
            if (edit == "change-url") Assert.Empty(prefs.Feeds.Single(f => f.Id == "a").Servers);
        }
        else Assert.Equal("fresh.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
    }

    [Theory]
    [InlineData("reject")]
    [InlineData("remove-feed")]
    [InlineData("remove-row")]
    public async Task GenerationRejectsRetiredSourceEvenWhenAnotherFeedHasTheIdenticalRow(string change)
    {
        var row = ServerUriParser.Parse(OldTargetUri);
        var replacement = ServerUriParser.Parse(FreshUri);
        replacement.Name = row.Name;
        var a = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [row, replacement] };
        var b = new SubscriptionEntry { Id = "b", Url = Feed + "/b", Servers = [row] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { a, b }) });
        prefs.Select(a, row);
        var pending = prefs.Resolve()!;
        if (change == "reject")
            await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => ReimportAsync(a, prefs, UnsupportedBody));
        else if (change == "remove-feed")
            prefs.Edit(prefs.Feeds.Where(f => f.Id == b.Id).ToList());
        else
        {
            var next = prefs.Feeds;
            next[0].Servers.RemoveAt(0);
            prefs.Edit(next);
            Assert.Equal("fresh.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
        }
        Assert.Throws<InvalidOperationException>(() => prefs.GeneratePrimary(pending));
        Assert.Equal(row.Server, prefs.Feeds.Single(f => f.Id == b.Id).Servers.Single().Server);
    }

    [Theory]
    [InlineData(false, false, "a")]
    [InlineData(true, false, "a")]
    [InlineData(false, true, "a")]
    [InlineData(true, true, "a")]
    [InlineData(false, false, null)]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    [InlineData(true, true, null)]
    public async Task PageRefreshRetiringTheResolvedRowCancelsDispatch(bool autoSelect, bool rejected, string? storedId)
    {
        var row = ServerUriParser.Parse(OldTargetUri);
        var a = new SubscriptionEntry { Id = storedId!, Url = Feed, Servers = [row] };
        var b = new SubscriptionEntry { Id = "b", Url = Feed + "/b", Servers = [ServerUriParser.Parse(ManualUri)] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { a, b }) });
        prefs.Select(a, row);
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "connect" });
        var selected = prefs.Resolve("connect")!;
        var candidate = autoSelect ? prefs.Prepare(selected) : new VlessConfig { Servers = [selected] };
        Assert.Contains("exit.invalid", PreferenceFile.GenerateMembers(candidate));

        // The old configuration already exists when the non-selecting page refresh completes.
        if (rejected)
            await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => ReimportAsync(a, prefs, UnsupportedBody, command: null));
        else
            Assert.Equal(1, await ReimportAsync(a, prefs, FreshUri, command: null));
        Assert.False(AndroidSubscriptionRefresh.IsCurrentSelection("connect", prefs.Read));
        Assert.DoesNotContain(prefs.Feeds.Single(f => f.Id == a.Id).Servers, s => s.Server == "exit.invalid");
    }

    [Theory]
    [InlineData("unchanged")]
    [InlineData("unrelated")]
    [InlineData("new-command")]
    [InlineData("established")]
    public async Task PageRefreshLeavesUnaffectedCommandInPlace(string scenario)
    {
        var row = ServerUriParser.Parse(OldTargetUri);
        var a = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [row] };
        var b = new SubscriptionEntry { Id = "b", Url = Feed + "/b", Servers = [ServerUriParser.Parse(ManualUri)] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { a, b }) });
        var selection = scenario == "unrelated" ? b : a;
        prefs.Select(selection, selection.Servers[0]);
        var command = "connect";
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = command });
        Assert.NotNull(prefs.Resolve(command));
        if (scenario == "new-command")
        {
            command = "next";
            prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = command });
        }
        if (scenario == "established")
            prefs.Commit(new Dictionary<string, string?> { ["vpn_state_command"] = command, ["vpn_state"] = "connected" });
        Assert.Equal(1, await ReimportAsync(a, prefs, scenario == "unchanged" ? OldTargetUri : FreshUri, command: null));
        Assert.True(AndroidSubscriptionRefresh.IsCurrentSelection(command, prefs.Read));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConnectionReportRequiresAnExactGeneratedProxyLeaf(bool usePool)
    {
        var row = ServerUriParser.Parse(OldTargetUri);
        row.Server = "8.8.8.8";
        var sibling = ServerUriParser.Parse(DuplicateTargetUri);
        sibling.Server = "1.1.1.1";
        var primary = new SubscriptionEntry
        {
            Id = "primary", Url = "https://ninitux.com/sub/test-only", Servers = [row, sibling],
            LastRefreshedAt = DateTimeOffset.UtcNow
        };
        ReportSubscriptionOrigin.Shared.Remember(primary);
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { primary })
        });
        prefs.Select(primary, row);
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "connect" });
        var observed = new List<ConnectionReportTarget?>();
        var (config, sources) = prefs.PrepareConnect("connect", usePool, observed.Add);
        var proxy = config.Outbounds.Single(outbound => outbound.Tag == "proxy");
        var target = Assert.Single(observed);
        if (usePool)
        {
            Assert.Equal("urltest", proxy.Type);
            Assert.Null(target);
        }
        else
        {
            Assert.Equal(row.Server, proxy.Server);
            Assert.Equal(ConnectionReportTarget.TryCreate(primary.Url, row, false), Assert.IsType<ConnectionReportTarget>(target));
        }
        Assert.Equal(sources, prefs.PrepareConnect("connect", usePool, _ => throw new IOException()).Sources);
        Assert.True(prefs.SavePrepared("connect", sources));
    }

    [Theory]
    [InlineData("paired")]
    [InlineData("selector")]
    [InlineData("wrong-leaf")]
    [InlineData("duplicate-feed")]
    [InlineData("duplicate-row")]
    [InlineData("disabled")]
    [InlineData("rejected")]
    [InlineData("third-party")]
    [InlineData("unbound")]
    [InlineData("unverified-cache")]
    public void ConnectionReportSkipsAmbiguousOrIneligibleOrigins(string reason)
    {
        var row = ServerUriParser.Parse(OldTargetUri);
        row.Server = "8.8.8.8";
        var feed = new SubscriptionEntry
        {
            Id = "primary", Url = reason == "third-party" ? Feed : "https://ninitux.com/sub/test-only", Servers = [row],
            LastRefreshedAt = reason == "unverified-cache" ? DateTimeOffset.UnixEpoch : DateTimeOffset.UtcNow
        };
        if (reason != "unverified-cache") ReportSubscriptionOrigin.Shared.Remember(feed);
        var feeds = new List<SubscriptionEntry> { feed };
        string? Read(string key) => key switch
        {
            AndroidSubscriptionRefresh.SubscriptionUrl => feed.Url,
            AndroidSubscriptionRefresh.SelectedFeedId => feed.Id,
            AndroidSubscriptionRefresh.SelectedFeedRow => AndroidSubscriptionRefresh.RowIdentity(row),
            _ => null
        };
        if (reason != "unbound")
            Assert.Same(row, AndroidSubscriptionRefresh.ResolveActiveServer([], feeds, "subscribe", Read, null, JsonSerializerOptions.Default));
        var proxy = ConfigGenerator.BuildVlessOutbound(row, "proxy");
        if (reason == "paired") row.DirectIpv6 = "2001:db8::1";
        if (reason == "selector") proxy.Type = "selector";
        if (reason == "wrong-leaf") proxy.SourceServer = ServerUriParser.Parse(FreshUri);
        if (reason == "duplicate-feed") feeds.Add(feed);
        if (reason == "duplicate-row") feed.Servers.Add(row);
        if (reason == "disabled") feed.Enabled = false;
        if (reason == "rejected") feed.CacheRejected = true;
        var observed = new List<ConnectionReportTarget?>();
        var describe = AndroidSubscriptionRefresh.CaptureSources(row, feeds, Read, observed.Add);
        describe(new SingBoxConfig { Outbounds = [proxy] });
        Assert.Null(Assert.Single(observed));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void RevocationFollowsTheRowsEmittedByThePreparedPool(bool crossFeed, bool emitted)
    {
        const string command = "connect";
        var selected = ServerUriParser.Parse(OldTargetUri);
        var sibling = ServerUriParser.Parse(DuplicateTargetUri);
        if (!emitted) sibling.Protocol = "trojan";
        var primary = new SubscriptionEntry { Id = "primary", Url = Feed, Servers = [selected] };
        var affected = crossFeed
            ? new SubscriptionEntry { Id = "secondary", Url = Feed + "/other", Servers = [sibling] }
            : primary;
        if (!crossFeed) primary.Servers.Add(sibling);
        var feeds = crossFeed ? new[] { primary, affected } : new[] { primary };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(feeds)
        });
        prefs.Select(primary, selected);
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = command });
        var (config, sources) = prefs.PrepareConnect(command, usePool: true);
        Assert.Equal(emitted, config.Outbounds.Any(outbound => outbound.Server == sibling.Server));
        var sourceKeys = sources.Split('\n');
        Assert.Equal(emitted ? 2 : 1, sourceKeys.Length);
        Assert.All(sourceKeys, key => Assert.Matches("^[0-9A-F]{64}:[0-9A-F]{64}$", key));
        Assert.True(prefs.SavePrepared(command, sources));
        prefs.SaveLastGood(sources, "working");
        prefs.Commit(new Dictionary<string, string?>
        {
            ["vpn_state"] = "connected",
            ["vpn_state_command"] = "previous"
        });

        var supported = ServerUriParser.Parse(FreshUri);
        var refreshed = new SubscriptionEntry
        {
            Id = affected.Id, Url = affected.Url, CacheRejected = true,
            Servers = crossFeed ? [supported] : [selected, supported]
        };
        var before = prefs.CommitCount;
        prefs.SaveRefresh(refreshed, rejected: true);

        Assert.Equal(before + 1, prefs.CommitCount);
        Assert.Equal(!emitted, AndroidSubscriptionRefresh.IsCurrentSelection(command, prefs.Read));
        Assert.Equal(emitted ? null : "working", prefs.Read(AndroidSubscriptionRefresh.LastGoodConfig));
        Assert.Equal(emitted ? null : "revision", prefs.Read(AndroidSubscriptionRefresh.LastGoodRevision));
        Assert.Equal("connected", prefs.Read("vpn_state"));
        Assert.Equal("previous", prefs.Read("vpn_state_command"));
        Assert.Equal(AndroidSubscriptionRefresh.RowIdentity(selected), prefs.Read(AndroidSubscriptionRefresh.SelectedFeedRow));
        Assert.Contains(prefs.Feeds.Single(feed => feed.Id == affected.Id).Servers, row => row.Server == supported.Server);

        if (emitted)
        {
            prefs.Select(primary, selected);
            prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "new-connect" });
            var (newConfig, newSources) = prefs.PrepareConnect("new-connect", usePool: true);
            Assert.DoesNotContain(newConfig.Outbounds, outbound => outbound.Server == sibling.Server);
            Assert.True(prefs.SavePrepared("new-connect", newSources));
            prefs.SaveLastGood(newSources, "new-working");
            Assert.Equal("new-working", prefs.Read(AndroidSubscriptionRefresh.LastGoodConfig));
        }
    }

    [Fact]
    public void RejectionBetweenPoolGenerationAndDispatchRefusesTheStaleJson()
    {
        var selected = ServerUriParser.Parse(OldTargetUri);
        var sibling = ServerUriParser.Parse(DuplicateTargetUri);
        var first = new SubscriptionEntry { Id = "primary", Url = Feed, Servers = [selected] };
        var second = new SubscriptionEntry { Id = "secondary", Url = Feed + "/other", Servers = [sibling] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { first, second })
        });
        prefs.Select(first, selected);
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "connect" });
        var (_, sources) = prefs.PrepareConnect("connect", usePool: true);
        second.Servers = [];
        prefs.SaveRefresh(second, rejected: true);

        Assert.True(AndroidSubscriptionRefresh.IsCurrentSelection("connect", prefs.Read));
        Assert.Throws<InvalidOperationException>(() => prefs.SavePrepared("connect", sources));
        Assert.Null(prefs.Read(AndroidSubscriptionRefresh.PreparedCommand));
        var (_, currentSources) = prefs.PrepareConnect("connect", usePool: true);
        Assert.True(prefs.SavePrepared("connect", currentSources));
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("custom")]
    [InlineData("manual")]
    [InlineData("supported")]
    public async Task LastGoodRevocationPreservesIndependentProfilesAndTransientFailures(string kind)
    {
        var previous = ServerUriParser.Parse(OldTargetUri);
        var supported = ServerUriParser.Parse(FreshUri);
        var feed = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [previous, supported] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed })
        });
        string? sources = null;
        if (kind == "supported")
        {
            prefs.Select(feed, supported);
            prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "supported-connect" });
            sources = prefs.PrepareConnect("supported-connect", usePool: false).Sources;
            Assert.NotEmpty(sources);
        }
        else if (kind == "manual")
        {
            Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(previous, OldTargetUri, "qr-command",
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
            sources = prefs.PrepareConnect("qr-command", usePool: false).Sources;
            Assert.Empty(sources);
        }
        else if (kind == "custom")
        {
            AndroidSubscriptionRefresh.SaveCustomProfile("custom-fixture", prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
            sources = string.Empty;
        }
        prefs.SaveLastGood(sources, "working");
        var rejectedUri = OldTargetUri.Replace("#", "&encryption=synthetic-cipher#", StringComparison.Ordinal);
        Assert.Equal(0, await ReimportAsync(feed, prefs, rejectedUri, status: 503, command: null));
        Assert.Equal("working", prefs.Read(AndroidSubscriptionRefresh.LastGoodConfig));
        Assert.Equal(1, await ReimportAsync(feed, prefs, rejectedUri + "\n" + FreshUri, command: null));

        Assert.Equal(kind == "legacy" ? null : "working", prefs.Read(AndroidSubscriptionRefresh.LastGoodConfig));
        Assert.True(Assert.Single(prefs.Feeds).CacheRejected);
        if (kind == "manual") Assert.Equal(OldTargetUri, prefs.Read(AndroidSubscriptionRefresh.ManualUri));
        if (kind == "custom") Assert.Equal("custom-fixture", prefs.Read(AndroidSubscriptionRefresh.CustomJson));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ColdConnectAwaitsAuthoritativePersistenceBeforeResolutionAndHandoff(bool transient)
    {
        const string command = "connect";
        var old = ServerUriParser.Parse(OldTargetUri);
        var feed = new SubscriptionEntry { Id = "active", Url = Feed, Servers = [old] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed })
        });
        prefs.Select(feed, old);
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = command });
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = new OrderedHttp(_ =>
        {
            requested.TrySetResult();
            return response.Task;
        }, transient ? 503 : 200);
        var resolutions = 0;
        var handoffs = 0;
        string? error = null;
        async Task<string?> Prepare()
        {
            try
            {
                await AndroidSubscriptionRefresh.RefreshAsync(feed, prefs.ImportRevision, (updated, rejected, _) =>
                    prefs.SaveRefresh(updated, rejected));
                return null;
            }
            catch (UnsupportedServerOptionException ex) { return ex.Option; }
        }
        async Task Connect()
        {
            var row = await AndroidSubscriptionRefresh.PrepareAndResolveAsync(Prepare,
                () => AndroidSubscriptionRefresh.IsCurrentSelection(command, prefs.Read),
                () =>
                {
                    resolutions++;
                    Assert.False(Assert.Single(prefs.Feeds).CacheRejected);
                    return prefs.Resolve(command);
                }, message => error = message);
            if (row == null) return;
            handoffs++;
            Assert.Equal(old.Server, prefs.GeneratePrimary(row));
        }

        var connect = Connect();
        try
        {
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, resolutions);
            Assert.Equal(0, handoffs);
            response.SetResult(OldTargetUri.Replace("#", "&encryption=synthetic-cipher#", StringComparison.Ordinal));
            await connect;
            Assert.Equal(!transient, Assert.Single(prefs.Feeds).CacheRejected);
            Assert.Equal(transient ? 1 : 0, resolutions);
            Assert.Equal(transient ? 1 : 0, handoffs);
            Assert.Equal(transient ? null : "VLESS encryption", error);
        }
        finally
        {
            response.TrySetResult(string.Empty);
            SubscriptionFetcher.Http = http;
        }
    }

    [Theory]
    [InlineData("shared", false)]
    [InlineData("shared", true)]
    [InlineData(null, false)]
    [InlineData(null, true)]
    public async Task RefreshUsesTheUrlToDistinguishRegistrationsWithTheSameId(string? storedId, bool rejected)
    {
        var first = new SubscriptionEntry { Id = storedId!, Url = Feed, Servers = [ServerUriParser.Parse(OldTargetUri)] };
        var second = new SubscriptionEntry { Id = storedId!, Url = Feed + "/b", Servers = [ServerUriParser.Parse(ManualUri)] };
        second.Servers[0].Name = first.Servers[0].Name;
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { first, second }) });
        prefs.Select(second, second.Servers[0]);
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "connect" });
        var selected = prefs.Resolve("connect")!;
        Assert.Equal("manual.invalid", selected.Server);

        if (rejected)
            await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => ReimportAsync(first, prefs, UnsupportedBody, command: null));
        else
            Assert.Equal(1, await ReimportAsync(first, prefs, FreshUri, command: null));
        Assert.True(AndroidSubscriptionRefresh.IsCurrentSelection("connect", prefs.Read));
        Assert.Equal("manual.invalid", prefs.GeneratePrimary(selected));

        Assert.Equal(1, await ReimportAsync(second, prefs, FreshUri, command: null));
        Assert.False(AndroidSubscriptionRefresh.IsCurrentSelection("connect", prefs.Read));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingNativeRouteSurvivesOnlyAnEquivalentRefresh(bool changeUpstream)
    {
        const string body = """
            {"outbounds":[
              {"type":"vless","tag":"target","server":"exit.invalid","server_port":443,"uuid":"00000000-0000-4000-8000-000000000001","detour":"hop"},
              {"type":"vless","tag":"hop","server":"via.invalid","server_port":8443,"uuid":"00000000-0000-4000-8000-000000000002"}
            ]}
            """;
        var feed = new SubscriptionEntry { Id = "chain", Url = Feed };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { feed }) });
        Assert.Equal(2, await ReimportAsync(feed, prefs, body));
        var cached = Assert.Single(prefs.Feeds);
        prefs.Select(cached, cached.Servers.Single(row => !string.IsNullOrEmpty(row.DetourVia)));
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "connect" });
        var pending = prefs.Resolve("connect")!;
        void CheckGeneratedChain()
        {
            var generated = PreferenceFile.Generate(prefs.Prepare(pending));
            var proxy = generated.Outbounds.Single(row => row.Tag == "proxy");
            Assert.Equal("exit.invalid", proxy.Server);
            Assert.Equal("chain-entry", proxy.Detour);
            var hop = generated.Outbounds.Single(row => row.Tag == proxy.Detour);
            Assert.Equal("via.invalid", hop.Server);
            Assert.Equal(8443, hop.ServerPort);
        }
        CheckGeneratedChain();
        Assert.Equal(2, await ReimportAsync(feed, prefs, changeUpstream ? body.Replace("8443", "9443") : body, command: null));
        var rows = Assert.Single(prefs.Feeds).Servers;
        var refreshed = rows.Single(row => !string.IsNullOrEmpty(row.DetourVia));
        Assert.NotEqual(pending.OutboundId, refreshed.OutboundId);
        Assert.NotEqual(pending.DetourVia, refreshed.DetourVia);
        Assert.Equal(rows.Single(row => row.Server == "via.invalid").OutboundId, refreshed.DetourVia);
        Assert.Equal(!changeUpstream, AndroidSubscriptionRefresh.IsCurrentSelection("connect", prefs.Read));
        if (changeUpstream)
            Assert.Throws<InvalidOperationException>(() => prefs.Prepare(pending));
        else
            CheckGeneratedChain();
    }

    [Fact]
    public void EditingLegacyUrlRemovesRetiredMembersFromTheWholeGeneratedGroup()
    {
        var rows = new[] { ServerUriParser.Parse(OldTargetUri), ServerUriParser.Parse(DuplicateTargetUri) };
        using var prefs = new PreferenceFile(new()
        {
            ["subscription_url"] = Feed, ["servers_json"] = JsonSerializer.Serialize(rows)
        });
        List<SubscriptionEntry> ReadLegacy() => [AndroidSubscriptionRefresh.LegacyFeed(Feed, prefs.Standalone)];
        var edited = ReadLegacy();
        edited[0].Url += "/new";
        AndroidSubscriptionRefresh.SaveRegistrations(ReadLegacy(), edited, "subscribe", prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        Assert.Empty(prefs.Standalone);
        var refreshed = Assert.Single(prefs.Feeds);
        refreshed.Servers = [ServerUriParser.Parse(FreshUri), ServerUriParser.Parse(ManualUri)];
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "new-feed" });
        Assert.True(AndroidSubscriptionRefresh.Save(refreshed, false, "new-feed", prefs.Read, prefs.Commit, JsonSerializerOptions.Default, null));
        var members = PreferenceFile.GenerateMembers(prefs.Prepare(prefs.Resolve()!));
        Assert.Equal(new[] { "fresh.invalid", "manual.invalid" }, members);
    }

    [Fact]
    public void VerifiedSelectionRequiresTheSameEnabledRegistrationAndRow()
    {
        var original = ServerUriParser.Parse(OldTargetUri);
        var verified = ServerUriParser.Parse(FreshUri);
        var feed = new SubscriptionEntry { Id = "verified-feed", Url = Feed, Enabled = true, Servers = [original, verified] };
        using var prefs = new PreferenceFile(new() { [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed }) });
        prefs.Select(feed, original);
        var before = prefs.CommitCount;
        var live = Assert.Single(prefs.Feeds);
        bool CommitVerified() => AndroidSubscriptionRefresh.SaveFeedSelection(feed, verified, null, [live],
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default, requireVerifiedSource: true);

        live.Enabled = false;
        Assert.False(CommitVerified());
        live.Enabled = true;
        live.Url += "/changed";
        Assert.False(CommitVerified());
        live.Url = feed.Url;
        live.Servers.RemoveAt(1);
        Assert.False(CommitVerified());
        Assert.Equal(before, prefs.CommitCount);
        Assert.Equal(original.Name, AndroidSubscriptionRefresh.FindFeedRow(prefs.Feeds, prefs.Read)?.Row.Name);

        live.Servers.Add(verified);
        Assert.True(CommitVerified());
        Assert.Equal(before + 1, prefs.CommitCount);
        Assert.Equal(verified.Name, AndroidSubscriptionRefresh.FindFeedRow(prefs.Feeds, prefs.Read)?.Row.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VerifiedSelectionChecksCacheGenerationEvenWhenRefreshReturnsIdenticalRows(bool refresh)
    {
        var original = ServerUriParser.Parse(OldTargetUri);
        var verified = ServerUriParser.Parse(FreshUri);
        verified.Name = original.Name;
        var feed = new SubscriptionEntry
        {
            Id = "verified-feed", Url = Feed, Enabled = true, Servers = [original, verified],
            LastRefreshedAt = DateTimeOffset.UnixEpoch.AddDays(1)
        };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed })
        });
        prefs.Select(feed, original);

        if (refresh)
        {
            var updated = Assert.Single(prefs.Feeds);
            updated.LastRefreshedAt = feed.LastRefreshedAt!.Value.AddMinutes(1);
            AndroidSubscriptionRefresh.Save(updated, false, null, prefs.Read, prefs.Commit,
                JsonSerializerOptions.Default, prefs.ImportRevision);
            Assert.Equal(updated.LastRefreshedAt, Assert.Single(prefs.Feeds).LastRefreshedAt);
        }

        var before = prefs.Contents;
        var commits = prefs.CommitCount;
        Assert.Equal(!refresh, AndroidSubscriptionRefresh.SaveFeedSelection(feed, verified, null, prefs.Feeds,
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default, requireVerifiedSource: true));
        Assert.Equal(commits + (refresh ? 0 : 1), prefs.CommitCount);
        if (refresh)
        {
            Assert.Equal(before, prefs.Contents);
            Assert.Equal(original.Server, prefs.Resolve()?.Server);
            prefs.Select(feed, verified);
        }
        Assert.Equal(verified.Server, prefs.Resolve()?.Server);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VerifiedSelectionCanBeRejectedAtPublicationAfterStaging(bool invalidate)
    {
        var original = ServerUriParser.Parse(OldTargetUri);
        var verified = ServerUriParser.Parse(FreshUri);
        var feed = new SubscriptionEntry { Id = "verified-feed", Url = Feed, Enabled = true, Servers = [original, verified] };
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.Subscriptions] = JsonSerializer.Serialize(new[] { feed })
        });
        prefs.Select(feed, original);
        var before = prefs.Contents;
        var commits = prefs.CommitCount;
        var staged = false;

        var published = AndroidSubscriptionRefresh.TrySaveFeedSelection(feed, verified, null, prefs.Feeds, prefs.Read, changes =>
        {
            staged = true;
            Assert.Equal(AndroidSubscriptionRefresh.RowIdentity(verified), changes[AndroidSubscriptionRefresh.SelectedFeedRow]);
            Assert.NotNull(changes[AndroidSubscriptionRefresh.Subscriptions]);
            Assert.Equal(before, prefs.Contents);
            if (invalidate) return false;
            prefs.Commit(changes);
            return true;
        }, JsonSerializerOptions.Default, requireVerifiedSource: true);

        Assert.True(staged);
        Assert.Equal(!invalidate, published);
        Assert.Equal(commits + (invalidate ? 0 : 1), prefs.CommitCount);
        if (invalidate) Assert.Equal(before, prefs.Contents);
        Assert.Equal(invalidate ? original.Name : verified.Name,
            AndroidSubscriptionRefresh.FindFeedRow(prefs.Feeds, prefs.Read)?.Row.Name);
    }

    [Fact]
    public void AutoPickSource_IdenticalReimportInvalidatesMeasurementAndCannotReplaceSelection()
    {
        var selected = ServerUriParser.Parse(OldTargetUri);
        var candidate = ServerUriParser.Parse(FreshUri);
        var feed = new SubscriptionEntry
        {
            Id = "verified-feed", Url = Feed, Servers = [candidate, selected],
            LastRefreshedAt = DateTimeOffset.UnixEpoch.AddDays(1)
        };
        var document = new ConfigShareDocument { ConfigMode = "subscribe", Subscriptions = [feed] };
        using var prefs = new PreferenceFile(new());
        void Import() => AndroidSubscriptionRefresh.ImportProfile(document, prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        AndroidSubscriptionRefresh.AutoPickSource ReadSource() =>
            AndroidSubscriptionRefresh.ReadAutoPickSource(prefs.Read, () => prefs.Feeds, "off");
        Import();
        prefs.Select(feed, selected);
        var measurement = ReadSource();
        Assert.Equal(AndroidSubscriptionRefresh.RowIdentity(selected), measurement.RowKey);

        Import();

        var reimported = ReadSource();
        Assert.NotEqual(measurement, reimported);
        Assert.Equal(measurement with { Revision = reimported.Revision }, reimported);
        var commits = prefs.CommitCount;
        var published = AndroidSubscriptionRefresh.TrySaveFeedSelection(feed, candidate, null, prefs.Feeds, prefs.Read,
            changes =>
            {
                if (measurement != ReadSource()) return false;
                prefs.Commit(changes);
                return true;
            }, JsonSerializerOptions.Default, requireVerifiedSource: true);
        Assert.False(published);
        Assert.Equal(commits, prefs.CommitCount);
        Assert.Equal(selected.Server, prefs.Resolve()?.Server);
    }

    [Fact]
    public void UnnamedExplicitSelectionOwnsTheIndicatorAndGeneratedOutbound()
    {
        var first = ServerUriParser.Parse(OldTargetUri);
        var second = ServerUriParser.Parse(FreshUri);
        first.Name = second.Name = string.Empty;
        var a = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [first, second] };
        var b = new SubscriptionEntry { Id = "b", Url = Feed, Servers = [second] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { b, a }) });
        prefs.Select(a, second);
        var reopened = prefs.Feeds;
        var indicator = AndroidSubscriptionRefresh.FindFeedRow(reopened, prefs.Read)!;
        Assert.Null(indicator.In(reopened[0]));
        Assert.Same(reopened[1].Servers[1], indicator.In(reopened[1]));
        Assert.Equal("fresh.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
    }

    [Fact]
    public void RepeatedRefreshCannotReplaceAnUnavailableDnsttSelection()
    {
        var selected = new VlessServerEntry
        {
            Name = "DNSTT", Protocol = "dnstt", Server = "8.8.8.8", Port = 53,
            OutboundId = "dnstt:node", Dnstt = new DnsttProfile { Domain = "tunnel.example.invalid" }
        };
        var original = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [selected] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { original }) });
        prefs.Select(original, selected);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var refreshed = new SubscriptionEntry { Id = original.Id, Url = Feed, Servers = [ServerUriParser.Parse(FreshUri)] };
            Assert.False(AndroidSubscriptionRefresh.Save(refreshed, false, null, prefs.Read, prefs.Commit,
                JsonSerializerOptions.Default, prefs.ImportRevision));
            Assert.Null(AndroidSubscriptionRefresh.FindFeedRow(prefs.Feeds, prefs.Read));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateRefreshCannotReplaceImportedRegistrationWithSameIdAndUrl(bool reject)
    {
        var a = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [ServerUriParser.Parse(OldTargetUri)] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { a }) });
        prefs.Select(a, a.Servers[0]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = new OrderedHttp(_ => { started.SetResult(); return reply.Task; });
        var refresh = AndroidSubscriptionRefresh.RefreshAsync(a, prefs.ImportRevision, (updated, rejected, revision) =>
            AndroidSubscriptionRefresh.Save(updated, rejected, null, prefs.Read, prefs.Commit, JsonSerializerOptions.Default, revision));
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var imported = new SubscriptionEntry { Id = a.Id, Url = a.Url, Servers = [ServerUriParser.Parse(FreshUri)] };
            var payload = ConfigShareDocument.Serialize(new ConfigShareDocument { ConfigMode = "subscribe", Subscriptions = [imported] });
            AndroidSubscriptionRefresh.ImportProfile(ConfigShareDocument.TryParse(payload).Document!,
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
            var importedFile = prefs.Contents;
            reply.SetResult(reject ? UnsupportedBody : DuplicateTargetUri);
            await Assert.ThrowsAsync<InvalidOperationException>(() => refresh);
            Assert.Equal(importedFile, prefs.Contents);
            Assert.Equal("fresh.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
        }
        finally
        {
            reply.TrySetResult(FreshUri);
            try { await refresh; }
            catch (InvalidOperationException) { }
            finally { SubscriptionFetcher.Http = previous; }
        }
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "next-qr" });
        Assert.Equal(1, await ReimportAsync(a, prefs, OldTargetUri, command: "next-qr"));
        Assert.Equal("exit.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
    }

    [Fact]
    public void CustomSaveFromFeedRebindsHomeAndKeepsCustomOnFirstConnectAndReopen()
    {
        var a = new SubscriptionEntry { Id = "a", Url = Feed, Servers = [ServerUriParser.Parse(OldTargetUri)] };
        var b = new SubscriptionEntry { Id = "b", Url = Feed + "/b", Servers = [ServerUriParser.Parse(FreshUri)] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { a, b }) });
        prefs.Select(a, a.Servers[0]);
        var feedInput = prefs.SimpleInput;
        var registrations = prefs.Read("subscriptions_json");
        const string raw = """{"outbounds":[{"type":"socks","tag":"proxy","server":"custom.invalid","server_port":1080}]}""";
        Assert.True(CustomConfigInjector.Validate(raw).IsValid);
        AndroidSubscriptionRefresh.SaveCustomProfile(raw, prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        var afterSave = AndroidSubscriptionRefresh.RebindSimpleInput(feedInput, null, prefs.SimpleInput);
        Assert.Equal(string.Empty, afterSave);
        var homeInput = AndroidSubscriptionRefresh.RebindSimpleInput(afterSave, prefs.SimpleInput, prefs.SimpleInput);
        var reopenedInput = AndroidSubscriptionRefresh.RebindSimpleInput(null, null, prefs.SimpleInput);
        foreach (var input in new[] { homeInput, reopenedInput })
        {
            Assert.Equal(string.Empty, input);
            Assert.False(AndroidSubscriptionRefresh.HasServerInputEdit(input, prefs.SimpleInput));
            Assert.Null(prefs.SubscriptionToRefresh(input));
        }
        Assert.Equal(string.Empty, AndroidSubscriptionRefresh.RebindSimpleInput(feedInput, feedInput, prefs.SimpleInput));
        Assert.Null(prefs.Read("subscription_url"));
        Assert.Null(prefs.Resolve());
        Assert.Equal("custom", prefs.Read("config_mode"));
        Assert.Equal(registrations, prefs.Read("subscriptions_json"));
        Assert.Equal(raw, prefs.Read("custom_config_json"));
        var settings = new AppSettings();
        settings.App.BypassRussianTraffic = false;
        settings.App.RoutingMode = "full";
        using var generated = JsonDocument.Parse(CustomConfigInjector.Inject(prefs.Read("custom_config_json")!, [], settings));
        var outbound = generated.RootElement.GetProperty("outbounds").EnumerateArray().Single(o => o.GetProperty("tag").GetString() == "proxy");
        Assert.Equal("custom.invalid", outbound.GetProperty("server").GetString());
        Assert.Equal(FreshUri, AndroidSubscriptionRefresh.RebindSimpleInput(FreshUri, feedInput, prefs.SimpleInput));
    }

    [Fact]
    public void RetypingPreviousSimpleUriAfterManualListPickUsesTheTypedServer()
    {
        var row = ServerUriParser.Parse(FreshUri);
        var manual = new SubscriptionEntry { Name = "Manual", Url = string.Empty, Servers = [row] };
        var feed = new SubscriptionEntry { Url = Feed, Servers = [ServerUriParser.Parse(OldTargetUri)] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { manual, feed }) });
        Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(ManualUri), ManualUri, "qr-command",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        prefs.Select(manual, row);
        Assert.Equal("fresh.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
        var openManualList = prefs.Feeds.Single(f => f.Id == manual.Id);
        var selected = AndroidSubscriptionRefresh.FindFeedRow(prefs.Feeds, prefs.Read);
        Assert.Same(openManualList.Servers.Single(), selected?.In(openManualList));
        Assert.Null(selected?.In(feed));
        var input = AndroidSubscriptionRefresh.RebindSimpleInput(ManualUri, null, prefs.SimpleInput);
        Assert.Empty(input);
        input = AndroidSubscriptionRefresh.RebindSimpleInput(ManualUri, input, prefs.SimpleInput);
        Assert.Equal(ManualUri, input);
        Assert.Null(prefs.SubscriptionToRefresh(input));
        Assert.True(AndroidSubscriptionRefresh.HasServerInputEdit(input, prefs.SimpleInput));
        prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "new-connect" });
        Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(input), input, "new-connect",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        Assert.Equal("manual.invalid", prefs.GeneratePrimary(prefs.Resolve()!));
        Assert.Equal(ManualUri, prefs.SimpleInput);
        Assert.True(prefs.Feeds.Single(f => f.Id == feed.Id).Enabled);
    }

    [Fact]
    public void EditingAnIndependentRegistrationKeepsTheSavedFreeProfile()
    {
        var other = new SubscriptionEntry { Url = Feed, Servers = [ServerUriParser.Parse(FreshUri)] };
        using var prefs = new PreferenceFile(new() { ["subscriptions_json"] = JsonSerializer.Serialize(new[] { other }) });
        Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(ServerUriParser.Parse(ManualUri), ManualUri, "qr-command",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        var before = prefs.Reload();
        var next = prefs.Feeds;
        next[0].Url += "/edited";
        prefs.Edit(next);
        foreach (var key in new[] { "selected_server_name", "config_mode", "vless_uri", "servers_json" })
            Assert.Equal(before[key], prefs.Read(key));
        Assert.Equal(ManualUri, prefs.SimpleInput);
        Assert.True(prefs.Resolve()!.UseAsSingleOutbound);
    }

    [Fact]
    public void CustomSavePreservesTheSingleFeedLegacyLayoutAsARegistration()
    {
        var old = ServerUriParser.Parse(OldTargetUri);
        using var prefs = new PreferenceFile(new()
        {
            ["subscription_url"] = Feed, ["servers_json"] = JsonSerializer.Serialize(new[] { old })
        });
        AndroidSubscriptionRefresh.SaveCustomProfile("{}", prefs.Read, prefs.Commit, JsonSerializerOptions.Default);
        var feed = Assert.Single(prefs.Feeds);
        Assert.Equal(Feed, feed.Url);
        Assert.Equal(old.Server, Assert.Single(feed.Servers).Server);
        Assert.Null(prefs.Resolve());
        Assert.Null(prefs.SubscriptionToRefresh(prefs.SimpleInput));
    }

    [Fact]
    public async Task LaterFreeSelection_PreservesLegacyFeedOwnershipForRejection()
    {
        var old = VlessUriParser.Parse(OldTargetUri);
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.UiCommand] = "free-command",
            ["subscription_url"] = Feed,
            ["servers_json"] = JsonSerializer.Serialize(new[] { old }),
            ["selected_server_name"] = old.Name,
            ["config_mode"] = "subscribe",
        });
        var feed = new SubscriptionEntry { Id = "legacy-default", Url = Feed, Servers = [old] };
        Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(VlessUriParser.Parse(ManualUri), ManualUri, "free-command",
            prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => ReimportAsync(feed, prefs, UnsupportedBody));
        var reopened = prefs.Reload();
        var legacy = Assert.Single(JsonSerializer.Deserialize<List<SubscriptionEntry>>(reopened["subscriptions_json"])!);
        Assert.Equal(Feed, legacy.Url);
        Assert.Empty(legacy.Servers);
        var selected = Assert.Single(JsonSerializer.Deserialize<List<VlessServerEntry>>(reopened["servers_json"])!);
        Assert.Equal(selected.Name, reopened["selected_server_name"]);
        Assert.Equal(ManualUri, reopened["vless_uri"]);
        Assert.Equal("manual", reopened["config_mode"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SupersededSuccess_LeavesLegacySelectionUntilAConfirmedRejection(bool switchToFree, bool migrateOldDuplicate)
    {
        var old = VlessUriParser.Parse(OldTargetUri);
        using var prefs = new PreferenceFile(new()
        {
            [AndroidSubscriptionRefresh.UiCommand] = "stop",
            ["subscription_url"] = Feed,
            ["servers_json"] = JsonSerializer.Serialize(new[] { old }),
            ["selected_server_name"] = old.Name,
            ["vless_uri"] = OldTargetUri,
            ["config_mode"] = "subscribe",
        });
        var feed = new SubscriptionEntry { Id = "legacy-default", Url = Feed };
        Assert.Equal(1, await ReimportAsync(feed, prefs, FreshUri));
        var saved = prefs.Reload();
        Assert.Equal(old.Name, saved["selected_server_name"]);
        Assert.Equal(OldTargetUri, saved["vless_uri"]);
        Assert.Equal(old.Server, AndroidSubscriptionRefresh.ReadRetainedManual(prefs.Read)?.Server);
        Assert.Empty(JsonSerializer.Deserialize<List<VlessServerEntry>>(saved["servers_json"])!);
        if (switchToFree)
        {
            if (migrateOldDuplicate) prefs.Commit(new Dictionary<string, string?>
            {
                ["servers_json"] = JsonSerializer.Serialize(new[] { old })
            });
            prefs.Commit(new Dictionary<string, string?> { [AndroidSubscriptionRefresh.UiCommand] = "free" });
            Assert.True(AndroidSubscriptionRefresh.SaveSingleServer(VlessUriParser.Parse(ManualUri), ManualUri, "free",
                prefs.Read, prefs.Commit, JsonSerializerOptions.Default));
        }
        await Assert.ThrowsAsync<UnsupportedSubscriptionChainException>(() => ReimportAsync(feed, prefs, UnsupportedBody));
        var reopened = prefs.Reload();
        Assert.Null(AndroidSubscriptionRefresh.ReadRetainedManual(prefs.Read));
        var standalone = JsonSerializer.Deserialize<List<VlessServerEntry>>(reopened["servers_json"])!;
        if (switchToFree)
        {
            Assert.Equal(VlessUriParser.Parse(ManualUri).Server, Assert.Single(standalone).Server);
            Assert.Equal(standalone[0].Name, reopened["selected_server_name"]);
            Assert.Equal(ManualUri, reopened["vless_uri"]);
            Assert.Equal("manual", reopened["config_mode"]);
        }
        else
        {
            Assert.Equal("stop", reopened[AndroidSubscriptionRefresh.UiCommand]);
            Assert.False(reopened.ContainsKey("selected_server_name"));
            Assert.False(reopened.ContainsKey("vless_uri"));
            Assert.Empty(standalone);
        }
    }

    private sealed class OrderedHttp(Func<int, Task<string>> reply, int status = 200) : IHttpClient
    {
        private int _requests;

        public async Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken ct = default)
        {
            var body = await reply(Interlocked.Increment(ref _requests));
            return new HttpResponse(status, new Dictionary<string, string>(), Encoding.UTF8.GetBytes(body), TimeSpan.Zero);
        }

        public Task<IHttpStreamingResponse> SendStreamingAsync(HttpRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static async Task<int> ReimportAsync(SubscriptionEntry entry, PreferenceFile prefs, string body, int status = 200,
        string? command = "qr-command")
    {
        var previous = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(entry.Url, body, status);
        try
        {
            return await AndroidSubscriptionRefresh.RefreshAsync(entry, prefs.ImportRevision, (updated, rejected, revision) =>
                AndroidSubscriptionRefresh.Save(updated, rejected, command, prefs.Read, prefs.Commit, JsonSerializerOptions.Default, revision));
        }
        finally
        {
            SubscriptionFetcher.Http = previous;
        }
    }

    // Models the Android preference boundary. Every read reopens the file.
    private sealed class PreferenceFile : IDisposable
    {
        private readonly string _path = Path.GetTempFileName();

        public PreferenceFile(Dictionary<string, string> initial)
        {
            initial.TryAdd(AndroidSubscriptionRefresh.UiCommand, "qr-command");
            File.WriteAllText(_path, JsonSerializer.Serialize(initial));
        }

        public List<SubscriptionEntry> Feeds => JsonSerializer.Deserialize<List<SubscriptionEntry>>(Read("subscriptions_json") ?? "[]")!;
        public List<VlessServerEntry> Standalone => JsonSerializer.Deserialize<List<VlessServerEntry>>(Read("servers_json") ?? "[]")!;
        public string? ImportRevision => Read(AndroidSubscriptionRefresh.ImportRevision);
        private string Mode => AndroidSubscriptionRefresh.ReadMode(Read);
        public void Select(SubscriptionEntry source, VlessServerEntry row) =>
            Assert.True(AndroidSubscriptionRefresh.SaveFeedSelection(source, row, null, Feeds, Read, Commit, JsonSerializerOptions.Default));
        public void Edit(List<SubscriptionEntry> next) => AndroidSubscriptionRefresh.SaveRegistrations(Feeds, next,
            Mode, Read, Commit, JsonSerializerOptions.Default);
        public bool Change(Func<List<SubscriptionEntry>, bool> edit, string? draftId = null) =>
            AndroidSubscriptionRefresh.EditRegistrations(edit, draftId, Read, Commit, JsonSerializerOptions.Default);
        public bool Add(SubscriptionEntry entry, bool asDraft = false) =>
            Change(feeds => { feeds.Add(entry); return true; }, asDraft ? entry.Id : null);
        public string? RetryInput =>
            AndroidSubscriptionRefresh.RetryInput(Read(AndroidSubscriptionRefresh.PendingInputId), Feeds);
        public string SimpleInput => AndroidSubscriptionRefresh.SavedServerInput(Mode, Read, () => Feeds);
        public string? SubscriptionToRefresh(string input) =>
            AndroidSubscriptionRefresh.SubscriptionToRefresh(input, Mode, Read, () => Feeds);
        public VlessConfig Prepare(VlessServerEntry selected)
        {
            var config = new VlessConfig();
            AndroidSubscriptionRefresh.PreparePool(config, selected, Standalone, Feeds, Mode, Read, JsonSerializerOptions.Default);
            return config;
        }

        public (SingBoxConfig Config, string Sources) PrepareConnect(string command, bool usePool,
            Action<ConnectionReportTarget?>? captureTarget = null)
        {
            var selected = Assert.IsType<VlessServerEntry>(Resolve(command));
            var feeds = Feeds;
            var config = new VlessConfig();
            AndroidSubscriptionRefresh.PreparePool(config, selected, Standalone, feeds, Mode, Read,
                JsonSerializerOptions.Default, autoSelect: usePool);
            var describe = AndroidSubscriptionRefresh.CaptureSources(config.Servers[0], feeds, Read, captureTarget);
            var generated = Generate(config);
            return (generated, describe(generated));
        }
        public void SaveRefresh(SubscriptionEntry feed, bool rejected) => AndroidSubscriptionRefresh.Save(
            feed, rejected, null, Read, Commit, JsonSerializerOptions.Default, ImportRevision);
        public bool SavePrepared(string command, string sources) =>
            AndroidSubscriptionRefresh.SavePreparedConnect(command, sources, () => Feeds, Read, Commit);
        public void SaveLastGood(string? sources, string config) => Commit(new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.LastGoodConfig] = config,
            [AndroidSubscriptionRefresh.LastGoodSources] = sources,
            [AndroidSubscriptionRefresh.LastGoodRevision] = "revision",
        });
        public string? GeneratePrimary(VlessServerEntry selected) => GenerateMembers(Prepare(selected)).First();

        public static SingBoxConfig Generate(VlessConfig prepared)
        {
            var settings = new AppSettings { Vless = prepared };
            settings.App.BypassRussianTraffic = false;
            settings.App.RoutingMode = "full";
            return ConfigGenerator.Generate(new Profile { Name = "AndroidDefault" }, [], settings,
                strictDnsOverride: false, isServerAlive: null, resolveRuleSet: (_, _) => null);
        }

        public static List<string?> GenerateMembers(VlessConfig prepared)
        {
            var config = Generate(prepared);
            var proxy = config.Outbounds.Single(row => row.Tag == "proxy");
            return proxy.Type == "urltest"
                ? proxy.Outbounds!.Select(tag => config.Outbounds.Single(row => row.Tag == tag).Server).ToList()
                : [proxy.Server];
        }
        public VlessServerEntry? Resolve() => AndroidSubscriptionRefresh.ResolveActiveServer(Standalone, Feeds,
            Mode, Read, Commit, JsonSerializerOptions.Default);
        public VlessServerEntry? Resolve(string command) => AndroidSubscriptionRefresh.ResolveForConnect(command, Standalone, Feeds,
            Mode, Read, Commit, JsonSerializerOptions.Default);

        public string Contents => File.ReadAllText(_path);
        public int CommitCount { get; private set; }
        public Dictionary<string, string> Reload() => JsonSerializer.Deserialize<Dictionary<string, string>>(Contents)!;
        public string? Read(string key) => Reload().GetValueOrDefault(key);

        public void Commit(IReadOnlyDictionary<string, string?> changes)
        {
            var values = Reload();
            foreach (var (key, value) in changes)
            {
                if (value is null) values.Remove(key);
                else values[key] = value;
            }
            File.WriteAllText(_path, JsonSerializer.Serialize(values));
            CommitCount++;
        }

        public void Dispose() => File.Delete(_path);
    }
}
