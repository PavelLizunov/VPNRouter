using System.Collections.Generic;
using System.IO;
using System.Linq;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class SettingsMigratorLegacyVlessServersCleanupTests
{
    private static VlessServerEntry MakeServer(string name, string ip, int port = 443, string uuid = "uuid-x")
        => new()
        {
            Name = name,
            Server = ip,
            Port = port,
            Uuid = uuid,
            Security = "reality",
            Reality = new VlessRealityConfig
            {
                Enabled = true,
                PublicKey = "pk-" + name,
                ShortId = "sid-" + name,
                ServerName = name + ".example",
            },
        };

    [Fact]
    public void Cleanup_StasFixture_RemovesOrphans_PreservesActiveServer_BR4()
    {
        var s = new AppSettings();

        s.App.Subscriptions.Add(new SubscriptionEntry
        {
            Name = "simple",
            Enabled = true,
            Servers = new List<VlessServerEntry>
            {
                MakeServer("de-01 443 Khunrath", "104.194.156.93"),
                MakeServer("is-01 443 Khunrath", "93.95.226.167"),
                MakeServer("nk-01 8443 Khunrath", "194.87.222.111", port: 8443),
            },
        });

        s.Vless.Servers.Add(MakeServer("khunrath_ln", "195.135.255.216"));
        s.Vless.Servers.Add(MakeServer("is-01-grpc-test", "93.95.226.167", port: 8444));
        s.Vless.ActiveServer = "khunrath_ln";

        SettingsMigrator.CleanupOrphanVlessServers(s);

        Assert.Single(s.Vless.Servers);
        Assert.Equal("khunrath_ln", s.Vless.Servers[0].Name);
        Assert.Equal("khunrath_ln", s.Vless.ActiveServer);
    }
}
