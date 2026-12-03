#nullable enable
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

[Collection("SingBoxFeaturesSerial")]
public sealed class VlessSubscriptionMatrixTests : IDisposable
{
    private const string Address = "203.0.113.25";
    private const int Port = 10443;
    private const string Uuid = "00000000-0000-4000-8000-000000000001";
    private const string PublicKey = "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA";
    private const string ShortId = "0123abcd";
    private const string Sni = "edge.example.com";
    private const string Host = "http.example.com";
    private const string Flow = "xtls-rprx-vision";
    private record Case(string Name, string Transport, bool Reality, string? Alpn,
        bool Vision = false, string? Mode = null);

    private static readonly Case[] Cases =
    [
        new("tcp-tls", "tcp", false, "http/1.1"),
        new("tcp-reality", "tcp", true, null),
        new("vision-reality", "tcp", true, null, Vision: true),
        new("grpc-tls", "grpc", false, "h2"),
        new("grpc-reality", "grpc", true, null),
        new("ws-tls", "ws", false, "http/1.1"),
        new("upgrade-tls", "httpupgrade", false, "http/1.1"),
        new("xhttp-packet-tls", "xhttp", false, "h2", Mode: "packet-up"),
        new("xhttp-up-tls", "xhttp", false, "h2", Mode: "stream-up"),
        new("xhttp-one-tls", "xhttp", false, "h2", Mode: "stream-one"),
        new("xhttp-one-reality", "xhttp", true, "h2", Mode: "stream-one")
    ];

    public VlessSubscriptionMatrixTests() => SingBoxFeatures.OverrideXhttp = true;

    public void Dispose() => SingBoxFeatures.ResetForTests();

    [Theory]
    [InlineData("uri")]
    [InlineData("sing-box")]
    [InlineData("clash")]
    public void ImportAndGenerate_PreservesAllDistinctTestedProfiles(string source)
    {
        // Every row shares address, port and UUID. Only actual identical options are duplicates.
        var input = Cases.Append(Cases[0] with { Name = "duplicate" }).ToArray();
        var body = source switch
        {
            "uri" => string.Join('\n', input.Select(Link)),
            "sing-box" => new JsonObject { ["outbounds"] = new JsonArray(input.Select(JsonOutbound).ToArray()) }.ToJsonString(),
            "clash" => "proxies:\n" + string.Concat(input.Select(YamlProxy)),
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };
        var profiles = SubscriptionFetcher.ParseBody(body);
        Assert.Equal(11, profiles.Count);
        Assert.DoesNotContain(profiles, p => p.Name == "duplicate");
        var feed = new SubscriptionEntry
        {
            Id = "matrix", Url = "https://subscription.example.com/fixture", Enabled = true, Servers = profiles
        };
        foreach (var row in Cases)
        {
            var profile = Assert.Single(profiles.Where(p => p.Name == row.Name));
            var app = Select(feed, profile);
            Assert.Same(profile, Assert.Single(VlessServersResolver.GetActiveServers(app)));

            using var normal = JsonDocument.Parse(Generate(app));
            using var verify = JsonDocument.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(profile, new VerificationProxy(1080)));
            var outbound = Proxy(normal.RootElement);
            AssertOutbound(row, outbound);
            Assert.False(outbound.TryGetProperty("packet_encoding", out _));
            AssertOutbound(row, Proxy(verify.RootElement));
        }
    }

    [Fact]
    public void ImportVless_KeepsRowsThatDifferOnlyBySniOrPacketEncoding()
    {
        var row = Cases.Single(c => c.Name == "tcp-tls");
        var input = string.Join('\n',
            Link(row),
            Link(row with { Name = "other-sni" }).Replace(Sni, "other.example.com", StringComparison.Ordinal),
            AddQuery(Link(row with { Name = "packet-encoding" }), "packetEncoding", ""));

        var profiles = SubscriptionFetcher.ParseBody(input);
        Assert.Equal(3, profiles.Count);
        Assert.Equal("other.example.com", Assert.Single(profiles, p => p.Name == "other-sni").Tls.ServerName);
        Assert.Equal("", Assert.Single(profiles, p => p.Name == "packet-encoding").PacketEncoding);
    }

    [Fact]
    public async Task PinnedCoreAcceptsRegularAndDeepVerificationConfigs()
    {
        var runtime = Environment.GetEnvironmentVariable("VPNCTL_TEST_CORE")
            ?? Environment.GetEnvironmentVariable("VPNROUTER_TEST_VERIFIER_RUNTIME");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(runtime), "Requires the pinned sing-box runtime");
        Assert.True(File.Exists(runtime));
        var runner = new ProcessRunner();

        foreach (var row in Cases)
        {
            var entry = VlessUriParser.Parse(Link(row));
            var feed = new SubscriptionEntry { Id = "matrix-core", Enabled = true, Servers = [entry] };
            var probe = VlessDeepVerifier.BuildSingleOutboundConfig(entry, new VerificationProxy(1080));
            foreach (var config in new[] { Generate(Select(feed, entry)), probe })
            {
                var result = await runner.RunAsync(new ProcessRequest(runtime!, ["check", "-c", "stdin"],
                    StdinInput: config, Timeout: TimeSpan.FromSeconds(15)), TestContext.Current.CancellationToken);
                Assert.False(result.TimedOut, $"Core validation timed out for {row.Name}");
                Assert.True(result.ExitCode == 0, $"Pinned core rejected {row.Name}: {result.Stderr}");
            }
        }
    }

    [Theory]
    [InlineData("uri")]
    [InlineData("sing-box")]
    [InlineData("clash")]
    public void ImportCustomTlsCertificate_PreservesTrustWithoutEnablingInsecureTls(string input)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={Sni}", ecdsa, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        var pem = certificate.ExportCertificatePem();
        var row = Cases.Single(c => c.Name == "grpc-tls");
        var outbound = JsonOutbound(row);
        outbound["tls"]!["certificate"] = new JsonArray(pem);
        var body = input switch
        {
            "uri" => AddQuery(Link(row), "certificate", pem),
            "sing-box" => new JsonObject { ["outbounds"] = new JsonArray(outbound) }.ToJsonString(),
            "clash" => "proxies:\n" + YamlProxy(row) + "    certificate: |\n" +
                string.Concat(pem.ReplaceLineEndings("\n").Split('\n').Select(line => $"      {line}\n")),
            _ => throw new ArgumentOutOfRangeException(nameof(input))
        };

        var profile = Assert.Single(SubscriptionFetcher.ParseBody(body));
        foreach (var proxy in BothOutbounds(profile))
        {
            var tls = proxy.GetProperty("tls");
            Assert.False(tls.TryGetProperty("insecure", out var insecure) && insecure.GetBoolean());
            var values = ReadStrings(tls, "certificate");
            Assert.Equal(pem.ReplaceLineEndings("\n").Trim(),
                string.Join('\n', values).ReplaceLineEndings("\n").Trim());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportTlsPins_PreservesEachPublicKeyDigest(bool nativeJson)
    {
        var pins = new[]
        {
            Convert.ToBase64String(SHA256.HashData("first synthetic public key"u8)),
            Convert.ToBase64String(SHA256.HashData("second synthetic public key"u8))
        };
        var row = Cases.Single(c => c.Name == "tcp-tls");
        var outbound = JsonOutbound(row);
        var pinArray = new JsonArray();
        foreach (var pin in pins) pinArray.Add(pin);
        outbound["tls"]!["certificate_public_key_sha256"] = pinArray;
        var body = nativeJson
            ? new JsonObject { ["outbounds"] = new JsonArray(outbound) }.ToJsonString()
            : pins.Aggregate(Link(row), (link, pin) => AddQuery(link, "certificate_public_key_sha256", pin));

        var profile = Assert.Single(SubscriptionFetcher.ParseBody(body));
        foreach (var proxy in BothOutbounds(profile))
        {
            var tls = proxy.GetProperty("tls");
            Assert.False(tls.TryGetProperty("insecure", out var insecure) && insecure.GetBoolean());
            Assert.Equal(pins, ReadStrings(tls, "certificate_public_key_sha256"));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("packetaddr")]
    [InlineData("xudp")]
    public void ImportVlessPacketEncoding_PreservesExplicitValueInBothOutbounds(string packetEncoding)
    {
        var row = Cases.Single(c => c.Name == "tcp-tls");
        var outbound = JsonOutbound(row);
        outbound["packet_encoding"] = packetEncoding;
        foreach (var body in new[]
        {
            AddQuery(Link(row), "packetEncoding", packetEncoding),
            new JsonObject { ["outbounds"] = new JsonArray(outbound) }.ToJsonString(),
            $"proxies:\n{YamlProxy(row)}    packet-encoding: '{packetEncoding}'\n"
        })
        {
            var profile = Assert.Single(SubscriptionFetcher.ParseBody(body));
            foreach (var proxy in BothOutbounds(profile))
                Assert.Equal(packetEncoding, proxy.GetProperty("packet_encoding").GetString());
        }
    }

    [Theory]
    [InlineData("tcp-tls")]
    [InlineData("tcp-reality")]
    public void ImportExplicitFragmentOptions_DoesNotReplaceFalseWithImplicitDefaults(string profileName)
    {
        var row = Cases.Single(c => c.Name == profileName);
        var outbound = JsonOutbound(row);
        outbound["tls"]!["record_fragment"] = false;
        outbound["tls"]!["fragment"] = true;
        outbound["tls"]!["fragment_fallback_delay"] = "750ms";
        var link = AddQuery(AddQuery(AddQuery(Link(row), "record_fragment", "false"),
            "fragment", "true"), "fragment_fallback_delay", "750ms");
        foreach (var body in new[] { link, new JsonObject { ["outbounds"] = new JsonArray(outbound) }.ToJsonString() })
        {
            var profile = Assert.Single(SubscriptionFetcher.ParseBody(body));
            foreach (var proxy in BothOutbounds(profile))
            {
                var tls = proxy.GetProperty("tls");
                Assert.False(tls.GetProperty("record_fragment").GetBoolean());
                Assert.True(tls.GetProperty("fragment").GetBoolean());
                Assert.Equal("750ms", tls.GetProperty("fragment_fallback_delay").GetString());
            }
        }
    }

    [Fact]
    public void SavedSubscription_PreservesNewOptionsAndLegacyRowKeyAfterReopen()
    {
        var legacy = VlessUriParser.Parse(Link(Cases.Single(c => c.Name == "tcp-reality")));
        var newer = VlessUriParser.Parse(AddQuery(AddQuery(Link(Cases.Single(c => c.Name == "xhttp-one-reality")),
            "record_fragment", "false"), "packetEncoding", ""));
        var oldKey = SubscriptionEntry.RowKey(legacy);
        var newKey = SubscriptionEntry.RowKey(newer);
        var feed = new SubscriptionEntry
        {
            Id = "matrix-save", Url = "https://subscription.example.com/fixture", Enabled = true,
            Servers = [legacy, newer]
        };
        var path = Path.GetTempFileName();
        try
        {
            SettingsLoader.Save(Select(feed, newer), path);
            var settings = SettingsLoader.Load(path);
            var reopened = Assert.Single(settings.App.Subscriptions).Servers;
            var reopenedLegacy = Assert.Single(reopened.Where(p => p.Name == legacy.Name));
            Assert.Equal(oldKey, SubscriptionEntry.RowKey(reopenedLegacy));
            AssertLegacyJson(reopenedLegacy);

            var selected = Assert.Single(VlessServersResolver.GetActiveServers(settings));
            Assert.Equal(newKey, SubscriptionEntry.RowKey(selected));
            Assert.Equal("xhttp-one-reality", selected.Name);
            Assert.Equal("stream-one", selected.Transport.Mode);
            Assert.Equal("h2", selected.Tls.Alpn);
            Assert.False(selected.Tls.RecordFragment);
            Assert.Equal("", selected.PacketEncoding);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void AssertLegacyJson(VlessServerEntry legacy)
    {
        var json = JsonSerializer.SerializeToElement(legacy, AppJsonContext.Default.VlessServerEntry);
        Assert.False(json.TryGetProperty(nameof(VlessServerEntry.PacketEncoding), out _));
        var tls = json.GetProperty(nameof(VlessServerEntry.Tls));
        Assert.False(tls.TryGetProperty(nameof(VlessTlsConfig.RecordFragment), out _));
        Assert.False(tls.TryGetProperty(nameof(VlessTlsConfig.Fragment), out _));
        Assert.False(tls.TryGetProperty(nameof(VlessTlsConfig.FragmentFallbackDelay), out _));
        Assert.False(tls.TryGetProperty(nameof(VlessTlsConfig.Certificate), out _));
        Assert.False(tls.TryGetProperty(nameof(VlessTlsConfig.CertificatePublicKeySha256), out _));
    }

    private static AppSettings Select(SubscriptionEntry feed, VlessServerEntry profile) => new()
    {
        App = new AppConfig
        {
            ConfigMode = "subscribe", RoutingMode = "full", Subscriptions = [feed],
            BypassRussianTraffic = false, BlockAds = false,
            SubscriptionPreference = new SubscriptionServerPreference
            {
                FeedId = feed.Id, RowKey = SubscriptionEntry.RowKey(profile)
            }
        },
        Dns = new DnsSettings { VpnDns = "https://1.1.1.1/dns-query" }
    };

    private static string Generate(AppSettings settings)
    {
        VlessServersResolver.Resolve(settings);
        return ConfigGenerator.Serialize(ConfigGenerator.Generate(
            new Profile { Name = "matrix", DnsMode = "vpn_only" }, [], settings));
    }

    private static JsonElement[] BothOutbounds(VlessServerEntry profile)
    {
        var feed = new SubscriptionEntry { Id = "matrix-options", Enabled = true, Servers = [profile] };
        using var normal = JsonDocument.Parse(Generate(Select(feed, profile)));
        using var verify = JsonDocument.Parse(VlessDeepVerifier.BuildSingleOutboundConfig(profile, new VerificationProxy(1080)));
        return [Proxy(normal.RootElement).Clone(), Proxy(verify.RootElement).Clone()];
    }

    private static string[] ReadStrings(JsonElement value, string property) =>
        value.GetProperty(property).EnumerateArray().Select(x => x.GetString()!).ToArray();

    private static string AddQuery(string link, string name, string value) =>
        link.Insert(link.IndexOf('#'), $"&{name}={Uri.EscapeDataString(value)}");

    private static JsonElement Proxy(JsonElement config) =>
        Assert.Single(config.GetProperty("outbounds").EnumerateArray().Where(o =>
            o.GetProperty("tag").GetString() == "proxy" && o.GetProperty("type").GetString() == "vless"));

    private static void AssertOutbound(Case row, JsonElement outbound)
    {
        Assert.Equal(Address, outbound.GetProperty("server").GetString());
        Assert.Equal(Port, outbound.GetProperty("server_port").GetInt32());
        Assert.Equal(Uuid, outbound.GetProperty("uuid").GetString());
        if (row.Vision) Assert.Equal(Flow, outbound.GetProperty("flow").GetString());
        else Assert.False(outbound.TryGetProperty("flow", out var flow) && flow.ValueKind != JsonValueKind.Null);
        var tls = outbound.GetProperty("tls");
        Assert.True(tls.GetProperty("enabled").GetBoolean());
        Assert.Equal(Sni, tls.GetProperty("server_name").GetString());
        if (row.Alpn is not null)
            Assert.Equal(row.Alpn, Assert.Single(tls.GetProperty("alpn").EnumerateArray()).GetString());
        if (row.Reality)
        {
            var reality = tls.GetProperty("reality");
            Assert.True(reality.GetProperty("enabled").GetBoolean());
            Assert.Equal(PublicKey, reality.GetProperty("public_key").GetString());
            Assert.Equal(ShortId, reality.GetProperty("short_id").GetString());
            Assert.Equal("chrome", tls.GetProperty("utls").GetProperty("fingerprint").GetString());
        }
        else Assert.False(tls.TryGetProperty("reality", out var plainReality) && plainReality.ValueKind != JsonValueKind.Null);

        if (row.Transport == "tcp")
        {
            Assert.False(outbound.TryGetProperty("transport", out _));
            return;
        }
        var transport = outbound.GetProperty("transport");
        Assert.Equal(row.Transport, transport.GetProperty("type").GetString());
        if (row.Transport == "grpc")
        {
            Assert.Equal("matrix-service", transport.GetProperty("service_name").GetString());
            Assert.False(transport.TryGetProperty("path", out _));
            return;
        }
        Assert.Equal("/" + row.Transport, transport.GetProperty("path").GetString());
        if (row.Transport == "ws")
            Assert.Equal(Host, transport.GetProperty("headers").GetProperty("Host").GetString());
        else
            Assert.Equal(Host, transport.GetProperty("host").GetString());
        if (row.Mode is not null)
        {
            Assert.Equal(row.Mode, transport.GetProperty("mode").GetString());
            Assert.Equal("100-1000", transport.GetProperty("x_padding_bytes").GetString());
            Assert.True(transport.GetProperty("no_grpc_header").GetBoolean());
        }
    }

    private static string Link(Case row)
    {
        var q = new Dictionary<string, string>
        {
            ["encryption"] = "none", ["type"] = row.Transport, ["security"] = row.Reality ? "reality" : "tls", ["sni"] = Sni
        };
        if (row.Alpn is not null) q["alpn"] = row.Alpn;
        if (row.Reality)
        {
            q["pbk"] = PublicKey; q["sid"] = ShortId; q["fp"] = "chrome"; q["spx"] = "/spider";
        }
        if (row.Vision) q["flow"] = Flow;
        if (row.Transport == "grpc") q["serviceName"] = "matrix-service";
        else if (row.Transport != "tcp")
        {
            q["path"] = "/" + row.Transport; q["host"] = Host;
        }
        if (row.Mode is not null)
        {
            q["mode"] = row.Mode; q["x_padding_bytes"] = "100-1000"; q["no_grpc_header"] = "1";
        }

        return $"vless://{Uuid}@{Address}:{Port}?" +
            string.Join("&", q.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}")) +
            "#" + row.Name;
    }

    private static JsonNode JsonOutbound(Case row)
    {
        var tls = new JsonObject { ["enabled"] = true, ["server_name"] = Sni };
        if (row.Alpn is not null) tls["alpn"] = new JsonArray(row.Alpn);
        if (row.Reality)
        {
            tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = "chrome" };
            tls["reality"] = new JsonObject { ["enabled"] = true, ["public_key"] = PublicKey, ["short_id"] = ShortId };
        }
        var outbound = new JsonObject
        {
            ["tag"] = row.Name, ["type"] = "vless", ["server"] = Address, ["server_port"] = Port,
            ["uuid"] = Uuid, ["tls"] = tls
        };
        if (row.Vision) outbound["flow"] = Flow;
        if (row.Transport == "tcp") return outbound;
        var tr = new JsonObject { ["type"] = row.Transport };
        if (row.Transport == "grpc") tr["service_name"] = "matrix-service";
        else
        {
            tr["path"] = "/" + row.Transport;
            if (row.Transport == "ws") tr["headers"] = new JsonObject { ["Host"] = Host };
            else tr["host"] = Host;
        }
        if (row.Mode is not null)
        {
            tr["mode"] = row.Mode; tr["x_padding_bytes"] = "100-1000"; tr["no_grpc_header"] = true;
        }
        outbound["transport"] = tr;
        return outbound;
    }

    private static string YamlProxy(Case row)
    {
        var network = row.Transport == "httpupgrade" ? "ws" : row.Transport;
        var p = $"  - name: {row.Name}\n    type: vless\n    server: {Address}\n    port: {Port}\n" +
                $"    uuid: {Uuid}\n    tls: true\n    servername: {Sni}\n    network: {network}\n";
        if (row.Alpn is not null) p += $"    alpn: ['{row.Alpn}']\n";
        if (row.Reality)
            p += $"    client-fingerprint: chrome\n    reality-opts: {{public-key: {PublicKey}, short-id: '0123abcd'}}\n";
        if (row.Vision) p += $"    flow: {Flow}\n";
        if (row.Transport == "grpc") p += "    grpc-opts: {grpc-service-name: matrix-service}\n";
        if (network == "ws")
        {
            p += $"    ws-opts:\n      path: /{row.Transport}\n      headers: {{Host: {Host}}}\n";
            if (row.Transport == "httpupgrade") p += "      v2ray-http-upgrade: true\n";
        }
        if (row.Mode is not null)
            p += $"    xhttp-opts: {{path: /xhttp, host: {Host}, mode: {row.Mode}, x-padding-bytes: '100-1000', no-grpc-header: true}}\n";
        return p;
    }
}
