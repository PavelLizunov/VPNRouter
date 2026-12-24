using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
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

    [Fact]
    public void StandaloneTurnRelaySelection_FailsClosed()
    {
        var hop = ServerUriParser.Parse(Link());
        var settings = Settings(hop, null, active: hop.Name);

        Assert.Throws<InvalidOperationException>(() => ConfigGenerator.Generate(
            new Profile { Name = "t", DnsMode = "vpn_only" }, Array.Empty<string>(), settings));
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
