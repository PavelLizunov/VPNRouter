using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class VlessServersResolverScopeGuardTests
{
    private const string StasPlaceholderServer = "195.135.255.216";
    private const string StasStaleTestEntry = "93.95.226.167";
    private const string StasPlaceholderPubkey = "DnT9hIvt5QEx07unHUeXbWxN4Qo1gnecN4p0s62nckU";

    private static VlessServerEntry MakeServer(string name, string host, int port = 443) =>
        new()
        {
            Name = name,
            Server = host,
            Port = port,
            Uuid = "uuid-" + host.GetHashCode().ToString("X"),
            Flow = "xtls-rprx-vision",
            Security = "reality",
            Reality = new VlessRealityConfig
            {
                Enabled = true,
                ServerName = "www.microsoft.com",
                Fingerprint = "chrome",
                PublicKey = "pbk-" + host.GetHashCode().ToString("X"),
                ShortId = "abcd1234"
            }
        };

    private static AppSettings BuildStasEvidenceSettings(string activeServer = "khunrath_ln")
    {
        return new AppSettings
        {
            App = new AppConfig
            {
                ConfigMode = "generated",
                ActiveSubscriptionServer = "de-01 443 Khunrath",
                Subscriptions = new List<SubscriptionEntry>
                {
                    new()
                    {
                        Name = "simple",
                        Url = "https://example.invalid/redacted-test-subscription",
                        Enabled = true,
                        Servers = new List<VlessServerEntry>
                        {
                            MakeServer("de-01 443 Khunrath", "104.194.156.93", 443),
                            MakeServer("is-01 443 Khunrath", "93.95.226.167", 443),
                            MakeServer("nk-01 8443 Khunrath", "194.87.222.111", 8443)
                        }
                    }
                }
            },
            Vless = new VlessConfig
            {
                Server = StasPlaceholderServer,
                Port = 443,
                Uuid = "352714f4-7ecc-4c22-805f-ed5c5239f5bb",
                Flow = "xtls-rprx-vision",
                Security = "reality",
                Reality = new VlessRealityConfig
                {
                    Enabled = true,
                    ServerName = "yahoo.com",
                    Fingerprint = "firefox",
                    PublicKey = StasPlaceholderPubkey,
                    ShortId = "78ca7952"
                },
                Servers = new List<VlessServerEntry>
                {
                    new()
                    {
                        Name = "khunrath_ln",
                        Server = StasPlaceholderServer,
                        Port = 443,
                        Uuid = "352714f4-7ecc-4c22-805f-ed5c5239f5bb",
                        Flow = "xtls-rprx-vision",
                        Security = "reality",
                        Reality = new VlessRealityConfig
                        {
                            Enabled = true,
                            ServerName = "yahoo.com",
                            Fingerprint = "firefox",
                            PublicKey = StasPlaceholderPubkey,
                            ShortId = "78ca7952"
                        }
                    },
                    MakeServer("is-01-grpc-test", StasStaleTestEntry, 8444)
                },
                ActiveServer = activeServer
            }
        };
    }

    [Fact]
    public void GeneratedMode_WithEnabledSubscription_IgnoresLegacyVlessServers()
    {
        var settings = BuildStasEvidenceSettings();

        var resolved = VlessServersResolver.Resolve(settings);

        Assert.Equal(3, resolved.Count);

        Assert.DoesNotContain(resolved, s => s.Server == StasPlaceholderServer);
        Assert.DoesNotContain(resolved, s =>
            s.Name == "khunrath_ln" || s.Name == "is-01-grpc-test");

        Assert.DoesNotContain(resolved, s => s.Reality?.PublicKey == StasPlaceholderPubkey);

        Assert.Contains(resolved, s => s.Server == "104.194.156.93");
        Assert.Contains(resolved, s => s.Server == "93.95.226.167");
        Assert.Contains(resolved, s => s.Server == "194.87.222.111");

        Assert.Equal(3, settings.Vless.Servers.Count);
        Assert.DoesNotContain(settings.Vless.Servers, s => s.Name == "khunrath_ln");
    }
}
