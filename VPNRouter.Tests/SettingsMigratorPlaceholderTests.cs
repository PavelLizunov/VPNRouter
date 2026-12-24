using System.Collections.Generic;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public class SettingsMigratorPlaceholderTests
{
    private const string BadPubkey  = "DnT9hIvt5QEx07unHUeXbWxN4Qo1gnecN4p0s62nckU";
    private const string BadShortId = "78ca7952";
    private const string BadServer  = "195.135.255.216";

    private static VlessServerEntry MakeClean(string name, string ip = "10.0.0.1", int port = 443)
        => new()
        {
            Name = name,
            Server = ip,
            Port = port,
            Uuid = "uuid-" + name,
            Security = "reality",
            Reality = new VlessRealityConfig
            {
                Enabled = true,
                PublicKey = "clean-pk-" + name,
                ShortId = "clean-sid",
                ServerName = name + ".example",
            },
        };

    private static VlessServerEntry MakePlaceholder(string name)
        => new()
        {
            Name = name,
            Server = BadServer,
            Port = 443,
            Uuid = "uuid-x",
            Security = "reality",
            Reality = new VlessRealityConfig
            {
                Enabled = true,
                PublicKey = BadPubkey,
                ShortId = BadShortId,
                ServerName = "yahoo.com",
            },
        };

    [Fact]
    public void PruneKnownPlaceholders_ActiveServer_PreservedIfStillExists()
    {
        var s = new AppSettings();
        s.Vless.Servers.Add(MakeClean("good-entry"));
        s.Vless.Servers.Add(MakePlaceholder("bad-entry"));
        s.Vless.ActiveServer = "good-entry";

        var count = SettingsMigrator.PruneKnownPlaceholders(s, null);

        Assert.Equal(1, count);
        Assert.Equal("good-entry", s.Vless.ActiveServer);
    }
}
