using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class ZapretServiceMigrationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpnrouter-zapret-migration-").FullName;
    private ZapretServiceOwnership _paths => new(Path.Combine(_root, "legacy edition", "bin"),
        Path.Combine(_root, "protected edition", "bin"));
    private readonly Dictionary<string, FakeRegistration> _services = [];
    private IReadOnlyList<ZapretLegacyServices.Strategy> _catalogue = [];
    private IWindowsRegistration? Open(string name, bool writable) => _services.GetValueOrDefault(name);
    private ZapretLegacyServices.Result Migrate(string? selection = null) => ZapretLegacyServices.Migrate(_paths, Open, () => _catalogue, selection);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FakeRegistration Old(string? label, uint start = 2, bool active = true)
    {
        var service = new FakeRegistration(new($"\"{Path.Combine(_paths.LegacyBin, "winws.exe")}\" --previous-option", 16, start)) { IsActive = active };
        if (label != null) service.Values["zapret-discord-youtube"] = label;
        _services["zapret"] = service;
        return service;
    }

    [Fact]
    public void ForeignRegistrationAndSharedDriverArePreservedAndBlockRestore()
    {
        var old = Old("general");
        var other = new FakeRegistration(new("other driver.sys", 1, 3)) { IsActive = true };
        _services["WinDivert"] = other;
        _catalogue = [new("general", () => ["--wf-tcp=443"])];
        Assert.Contains("conflict", Migrate().Message);
        Assert.True(other.IsActive);
        Assert.Equal(0, other.Changes);
        Assert.Equal(2u, old.Config.Start);
        Assert.True(old.IsActive);
        Assert.Equal(0, old.Changes);
        Assert.False(old.Values.ContainsKey("VPNRouterMigrationV1"));
        _services["zapret"] = new FakeRegistration(new("foreign.exe", 16, 2)) { IsActive = true };
        Migrate();
        Assert.True(_services["zapret"].IsActive);
        Assert.Equal(0, _services["zapret"].Changes);
    }
}
