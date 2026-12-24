using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public class ConfigGeneratorDnsTunnelTests
{
    private static VlessServerEntry Supported() => new()
    {
        Name = "Shared name",
        Server = "vless.example.org",
        Port = 443,
        Security = "none",
        Uuid = "11111111-1111-1111-1111-111111111111",
    };

    private static VlessServerEntry Retired()
    {
        var row = Supported();
        row.Protocol = "dns-tunnel";
        row.Server = row.DnsDomain = "retired.example.org";
        return row;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Generate_PersistedLoneRetiredRow_RefusesToGenerate(bool lostProtocol)
    {
        var retired = Retired();
        if (lostProtocol) retired.Protocol = "vless";
        var saved = new AppSettings { Vless = new() { Servers = [retired], ActiveServer = retired.Name } };
        saved.App.BypassRussianTraffic = false;
        var settings = SettingsLoader.Copy(saved);

        Assert.Empty(VlessServersResolver.Resolve(settings));
        Assert.Single(settings.Vless.Servers);
        var error = Assert.Throws<InvalidOperationException>(() =>
            ConfigGenerator.Generate(new Profile(), [], settings));
        Assert.Contains("dns-tunnel", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(retired.Name, settings.Vless.ActiveServer);
    }
}
