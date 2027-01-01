using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AndroidQuickAdd = VPNRouter.Android.AndroidQuickAdd;
using AndroidSubscriptionRefresh = VPNRouter.Android.AndroidSubscriptionRefresh;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection("SingBoxFeaturesSerial")]
public sealed class TurnRelayUriParserTests : IDisposable
{
    private readonly bool? _previous;

    public TurnRelayUriParserTests()
    {
        SingBoxFeatures.ResetForTests();
        _previous = SingBoxFeatures.OverrideTurnRelay;
        SingBoxFeatures.OverrideTurnRelay = true;
    }

    public void Dispose()
    {
        SingBoxFeatures.OverrideTurnRelay = _previous;
        SingBoxFeatures.ResetForTests();
    }

    private static readonly string Fingerprint = new('a', 64);

    private static string Link(
        string id = "turnrelay-relay-1",
        string name = "Relay one",
        Dictionary<string, object?>? overrides = null)
    {
        var payload = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["provider"] = "static",
            ["server_type"] = "exit",
            ["server"] = "203.0.113.20",
            ["server_port"] = 53492,
            ["turn_server"] = "192.0.2.10:3478",
            ["turn_username"] = "user",
            ["turn_password"] = "secret",
            ["password"] = "exit-secret",
            ["server_fingerprint"] = Fingerprint,
            ["connections"] = 2,
            ["mode"] = "dtls",
            ["udp"] = true,
        };
        if (overrides != null)
            foreach (var pair in overrides)
            {
                if (pair.Value is null) payload.Remove(pair.Key);
                else payload[pair.Key] = pair.Value;
            }
        return BuildLink(payload, name);
    }

    private static string BuildLink(Dictionary<string, object?> payload, string name)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        var encoded = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"turnrelay://{encoded}#{Uri.EscapeDataString(name)}";
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoLinkPaste_SelectsTheExitInEitherOrder(bool hopFirst)
    {
        const string exit = "vless://00000000-0000-4000-8000-000000000001@exit.invalid:443" +
            "?security=none&outbound=exit-1&detour=turnrelay-relay-1#Exit";
        var hop = Link();
        var pair = ServerUriParser.ParseTurnRelayPair(
            hopFirst ? $"{hop}\r\n{exit}" : $"{exit}\n{hop}", out var targetUri);

        Assert.NotNull(pair);
        Assert.Collection(pair, entry => Assert.True(entry.IsTurnRelay), entry => Assert.False(entry.IsTurnRelay));
        Assert.Equal(exit, targetUri);
        Assert.Equal(pair[0].OutboundId, pair[1].DetourVia);
        Assert.Null(ServerUriParser.ParseTurnRelayPair(
            $"{hop}\n{exit.Replace("detour=turnrelay-relay-1", "detour=other", StringComparison.Ordinal)}", out _));
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task DesktopPairSharesOnlyAnIdenticalUpstream()
    {
        var exit = $"vless://{Guid.NewGuid()}@exit.invalid:443?security=none&outbound=exit-1&detour=turnrelay-relay-1#Exit";
        var second = exit.Replace("exit.invalid", "second.invalid").Replace("exit-1", "exit-2");
        var store = new InMemorySettingsStore();
        using var vm = new VPNRouter.App.ViewModels.MainWindowViewModel(store);
        Assert.Null(await vm.SaveSimpleLinkAsync($"{Link()}\n{exit}", () => true));
        Assert.Null(await vm.SaveSimpleLinkAsync($"{second}\n{Link()}", () => true));
        var writes = store.SaveCount;
        Assert.Equal(3, vm.Servers.Count);
        Assert.Single(vm.Servers, row => row.SourceEntry.IsTurnRelay);
        Assert.Equal("second.invalid", vm.SelectedServer?.Server);
        // A pasted exit alone must not silently bind to an older hop with the same ID.
        Assert.NotNull(await vm.SaveSimpleLinkAsync(exit, () => true));
        Assert.Equal(3, vm.Servers.Count);
        var other = Link(overrides: new() { ["server"] = "203.0.113.42" });
        Assert.NotNull(await vm.SaveSimpleLinkAsync($"{other}\n{exit}", () => true));
        Assert.Equal(writes, store.SaveCount);
        Assert.Equal("second.invalid", vm.SelectedServer?.Server);
    }

    [Fact]
    public void QuickAddStoresOneSharedHopAndRejectsAnAmbiguousReplacement()
    {
        var exit = $"vless://{Guid.NewGuid()}@exit.invalid:443?security=none&outbound=exit-1&detour=turnrelay-relay-1#Exit";
        var second = exit.Replace("exit.invalid", "second.invalid").Replace("exit-1", "exit-2");
        var feeds = new List<SubscriptionEntry>();
        AndroidQuickAdd Add(string text) =>
            Assert.IsType<AndroidQuickAdd>(AndroidQuickAdd.Parse(text, out _));
        Assert.Null(AndroidQuickAdd.Parse(exit, out _));
        Assert.Null(Add($"{Link()}\n{exit}").AddTo(feeds, out _));
        Assert.Null(Add($"{second}\n{Link()}").AddTo(feeds, out _));
        Assert.Equal(AndroidQuickAdd.Error.Duplicate, Add($"{exit}\n{Link()}").AddTo(feeds, out _));
        var other = Link(overrides: new() { ["server"] = "203.0.113.42" });
        Assert.Equal(AndroidQuickAdd.Error.ConflictingHop, Add($"{exit}\n{other}").AddTo(feeds, out _));
        var manual = Assert.Single(feeds);
        Assert.Equal(3, manual.Servers.Count);
        Assert.Single(manual.Servers, row => row.IsTurnRelay);
        Assert.Equal(2, AndroidSubscriptionRefresh.EnabledFeedExits(feeds).Count());
    }

    [Fact]
    public void RejectedPairDoesNotLeaveTheHopOrTheTargetInTheStoredSelection()
    {
        const string exit = "vless://00000000-0000-4000-8000-000000000001@exit.invalid:443" +
            "?security=none&outbound=exit-1&detour=turnrelay-relay-1#Exit";
        var pair = ServerUriParser.ParseTurnRelayPair($"{Link()}\n{exit}", out var uri);
        Assert.NotNull(pair);
        var prefs = new Dictionary<string, string?>
        {
            [AndroidSubscriptionRefresh.UiCommand] = "add",
            [AndroidSubscriptionRefresh.SelectedName] = "before"
        };
        var before = new Dictionary<string, string?>(prefs);
        string? Read(string key) => prefs.GetValueOrDefault(key);
        void Apply(IReadOnlyDictionary<string, string?> values)
        {
            foreach (var (key, value) in values)
                if (value == null) prefs.Remove(key);
                else prefs[key] = value;
        }
        Assert.Throws<IOException>(() => AndroidSubscriptionRefresh.SaveServerLinks(pair, uri, "add",
            Read, changes => AndroidSubscriptionRefresh.CommitUserEdit(changes, Read,
                values => { Apply(values); throw new IOException(); }, Apply), JsonSerializerOptions.Default));
        Assert.Equal(before, prefs);
    }

    [Fact]
    public void Parse_RejectsTheKnownPlaceholderAddress()
    {
        var uri = Link(overrides: new() { ["server"] = PlaceholderDefense.KnownFingerprints.First(f => f.Server != null).Server });
        Assert.Throws<PlaceholderConfigException>(() => ServerUriParser.Parse(uri));
    }

    [Fact]
    public void Parse_DefaultsAndIdentity_MatchLockedContract()
    {
        var uri = Link(overrides: new Dictionary<string, object?>
        {
            ["provider"] = null,
            ["server_type"] = null,
            ["connections"] = 0,
            ["mode"] = null,
            ["udp"] = null,
            ["server_fingerprint"] = Fingerprint.ToUpperInvariant(),
        });

        var entry = ServerUriParser.Parse(uri);

        Assert.Equal("turnrelay", entry.Protocol);
        Assert.Equal("Relay one", entry.Name);
        Assert.Equal("turnrelay-relay-1", entry.OutboundId);
        Assert.True(entry.IsTurnRelay);
        Assert.Equal("203.0.113.20", entry.Server);
        Assert.Equal(53492, entry.Port);
        Assert.Equal(TurnRelayConfig.DefaultProvider, entry.TurnRelay!.Provider);
        Assert.Equal(TurnRelayConfig.DefaultServerType, entry.TurnRelay.ServerType);
        Assert.Equal(TurnRelayConfig.DefaultConnections, entry.TurnRelay.Connections);
        Assert.Equal(TurnRelayConfig.DefaultMode, entry.TurnRelay.Mode);
        Assert.True(entry.TurnRelay.Udp);
        Assert.Equal(Fingerprint, entry.TurnRelay.ServerFingerprint);
        Assert.Equal("192.0.2.10:3478", entry.TurnRelay.TurnServer);
        Assert.Equal("exit-secret", entry.TurnRelay.Password);
        Assert.True(ServerUriParser.IsSupportedScheme(uri));
    }

    [Fact]
    public void Parse_ExplicitValues_ArePreserved()
    {
        var entry = ServerUriParser.Parse(Link());

        Assert.Equal("static", entry.TurnRelay!.Provider);
        Assert.Equal("exit", entry.TurnRelay.ServerType);
        Assert.Equal(2, entry.TurnRelay.Connections);
        Assert.Equal("dtls", entry.TurnRelay.Mode);
        Assert.Equal("user", entry.TurnRelay.TurnUsername);
        Assert.Equal("secret", entry.TurnRelay.TurnPassword);
        Assert.Equal(Fingerprint, entry.TurnRelay.ServerFingerprint);
    }

    [Theory]
    [InlineData("provider", "other")]
    [InlineData("server_type", "entry")]
    [InlineData("mode", "tcp")]
    [InlineData("connections", 61)]
    [InlineData("connections", -1)]
    [InlineData("server", "relay.example.test")]
    [InlineData("server", "0.0.0.0")]
    [InlineData("server", "::")]
    [InlineData("server_port", 0)]
    [InlineData("server_port", 70000)]
    [InlineData("turn_server", "192.0.2.10")]
    [InlineData("turn_server", "192.0.2.10:0")]
    [InlineData("turn_username", "")]
    [InlineData("turn_password", "")]
    [InlineData("password", "")]
    [InlineData("server_fingerprint", "abcd")]
    [InlineData("server_fingerprint", "g" + "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("udp", "yes")]
    public void Parse_RejectsInvalidFields(string field, object value)
    {
        var uri = Link(overrides: new Dictionary<string, object?> { [field] = value });
        Assert.Throws<FormatException>(() => ServerUriParser.Parse(uri));
    }

    [Fact]
    public void Parse_RejectsDuplicateKeys()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["id"] = "turnrelay-a",
            ["server"] = "203.0.113.20",
            ["server_port"] = 443,
        });
        var text = Encoding.UTF8.GetString(json).Insert(
            json.Length - 1,
            ",\"server\":\"203.0.113.21\"");
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(text))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        Assert.Throws<FormatException>(() => ServerUriParser.Parse($"turnrelay://{encoded}#Relay"));
    }

    [Fact]
    public void Parse_RejectsControlCharactersInDisplayName()
    {
        var uri = Link(name: "Relay\u0007Name");
        Assert.Throws<FormatException>(() => ServerUriParser.Parse(uri));
    }

    [Theory]
    [InlineData("bad id")]
    [InlineData("bad/id")]
    [InlineData("")]
    public void Parse_RejectsInvalidOutboundId(string id)
    {
        var uri = Link(id: id);
        Assert.Throws<FormatException>(() => ServerUriParser.Parse(uri));
    }

    [Fact]
    public void Parse_RejectsOversizedPayload()
    {
        var payload = new string('a', 8200);
        Assert.Throws<FormatException>(() =>
            ServerUriParser.Parse($"turnrelay://{payload}#Relay"));
    }

    [Fact]
    public void Parse_RequiresTurnRelayCapability()
    {
        SingBoxFeatures.OverrideTurnRelay = false;
        Assert.False(ServerUriParser.IsSupportedScheme(Link()));
        Assert.Throws<FormatException>(() => ServerUriParser.Parse(Link()));
    }

    [Fact]
    public void ChainOutput_EmitsTurnRelayAsChainEntry_AndVlessTargetAsProxy()
    {
        var hop = ServerUriParser.Parse(Link());
        var target = new VlessServerEntry
        {
            Name = "Exit",
            Protocol = "vless",
            Server = "exit.example.test",
            Port = 443,
            Uuid = "11111111-1111-1111-1111-111111111111",
            Security = "tls",
            OutboundId = "vless-target-1",
            DetourVia = hop.OutboundId,
        };
        var settings = Settings(hop, target);

        var config = ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, Array.Empty<string>(), settings);

        Assert.Equal(4, config.Outbounds.Count);
        var proxy = Assert.Single(config.Outbounds, o => o.Tag == "proxy");
        Assert.Equal("vless", proxy.Type);
        Assert.Equal("chain-entry", proxy.Detour);

        var entry = Assert.Single(config.Outbounds, o => o.Tag == "chain-entry");
        Assert.Equal("turnrelay", entry.Type);
        Assert.Equal("203.0.113.20", entry.Server);
        Assert.Equal(53492, entry.ServerPort);
        Assert.Equal("static", entry.TurnRelayProvider);
        Assert.Equal("exit", entry.TurnRelayServerType);
        Assert.Equal("192.0.2.10:3478", entry.TurnServer);
        Assert.Equal("user", entry.TurnUsername);
        Assert.Equal("secret", entry.TurnPassword);
        Assert.Equal("exit-secret", entry.Password);
        Assert.Equal(Fingerprint, entry.TurnRelayServerFingerprint);
        Assert.Equal(2, entry.TurnRelayConnections);
        Assert.Equal("dtls", entry.TurnRelayMode);
        Assert.True(entry.TurnRelayUdp);
        Assert.Equal("local-dns", entry.DomainResolver!.Server);
        Assert.Equal("prefer_ipv4", entry.DomainResolver.Strategy);
        Assert.Same(hop, entry.SourceServer);

        Assert.DoesNotContain(config.Outbounds, o => o.Type == "turnrelay" && o.Tag != "chain-entry");
    }

    [Fact]
    public void StandaloneTurnRelaySelection_FailsClosed()
    {
        var hop = ServerUriParser.Parse(Link());
        var settings = Settings(hop, null, active: hop.Name);

        Assert.Throws<InvalidOperationException>(() => ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, Array.Empty<string>(), settings));
    }

    [Fact]
    public void VlessConfig_ExcludesTurnRelayHopFromPools()
    {
        var hop = ServerUriParser.Parse(Link());
        var plain = new VlessServerEntry
        {
            Name = "Plain", Protocol = "vless", Server = "edge.example.test", Port = 443,
            Uuid = "11111111-1111-1111-1111-111111111111",
        };
        var config = new VlessConfig
        {
            AutoSelectBestServer = true,
            Servers = [hop, plain],
            ActiveServer = plain.Name,
        };

        var active = config.GetActiveServers();
        Assert.DoesNotContain(active, server => server.IsTurnRelay);
        Assert.False(SubscriptionServerPreference.CanAutoSelect(hop));
        Assert.True(SubscriptionChainSelection.IsUsableChainUpstream(hop));
        Assert.False(SubscriptionChainSelection.IsUsableChainTarget(hop));
    }

    [Theory]
    [InlineData(false, false, "detour-v1, vmess-v1, hy2-spki-v1")]
    [InlineData(true, false, "detour-v1, dnstt-v1, vmess-v1, hy2-spki-v1")]
    [InlineData(false, true, "detour-v1, turnrelay-v1, vmess-v1, hy2-spki-v1")]
    [InlineData(true, true, "detour-v1, dnstt-v1, turnrelay-v1, vmess-v1, hy2-spki-v1")]
    public async Task SubscriptionHeaders_AdvertiseTurnRelayOnlyOverHttps(
        bool dnstt, bool turnrelay, string expected)
    {
        var previousHttp = SubscriptionFetcher.Http;
        var fake = new FakeHttpClient().Setup("https://provider.example/api", string.Empty);
        SubscriptionFetcher.Http = fake;
        SingBoxFeatures.OverrideDnstt = dnstt;
        SingBoxFeatures.OverrideTurnRelay = turnrelay;
        SingBoxFeatures.OverrideTrustTunnel = false;
        SingBoxFeatures.OverrideMieru = false;
        try
        {
            await SubscriptionFetcher.FetchAsync(
                "https://provider.example/api", ct: TestContext.Current.CancellationToken);
            Assert.Equal(expected, Assert.Single(fake.SentRequests).Headers!["X-VPNRouter-Capabilities"]);
        }
        finally { SubscriptionFetcher.Http = previousHttp; }
    }

    [Theory]
    [InlineData("http", "http", false)]
    [InlineData("https", "http", false)]
    [InlineData("https", "https", true)]
    public async Task Fetch_ImportsTurnRelayOnlyOverHttps(string sourceScheme, string finalScheme, bool expected)
    {
        var source = $"{sourceScheme}://provider.example/api";
        var response = new HttpResponse(200, new Dictionary<string, string>(), Encoding.UTF8.GetBytes(Link()), TimeSpan.Zero)
        {
            FinalUri = new Uri($"{finalScheme}://provider.example/api")
        };
        var previousHttp = SubscriptionFetcher.Http;
        SubscriptionFetcher.Http = new FakeHttpClient().Setup(source, response);
        try
        {
            var entries = await SubscriptionFetcher.FetchAsync(source, ct: TestContext.Current.CancellationToken);
            Assert.Equal(expected, entries.Any(row => row.IsTurnRelay));
        }
        finally { SubscriptionFetcher.Http = previousHttp; }
    }

    [Fact]
    public void Diagnostics_RedactTurnRelayProfile()
    {
        var uri = Link();
        Assert.Equal("turnrelay://[redacted]", CanaryPolicy.RedactUrl(uri));
        var redacted = VPNRouter.Core.Services.Diagnostics.DiagnosticsRedactor.RedactLogText(
            $"turn_username=user turn_password=secret turnPassword=camel-value uri={uri}");
        Assert.DoesNotContain("secret", redacted);
        Assert.DoesNotContain("camel-value", redacted);
        Assert.DoesNotContain("turnrelay-relay-1", redacted);
    }

    private static AppSettings Settings(VlessServerEntry hop, VlessServerEntry? target, string? active = null) => new()
    {
        App = new AppConfig { LogLevel = "info", RoutingMode = "full", BypassRussianTraffic = false },
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" },
        SingBox = new SingBoxSettings(),
        Tun = new TunSettings(),
        Vless = new VlessConfig
        {
            ActiveServer = active ?? target?.Name ?? hop.Name,
            Servers = target == null ? [hop] : [hop, target],
        },
    };
}
