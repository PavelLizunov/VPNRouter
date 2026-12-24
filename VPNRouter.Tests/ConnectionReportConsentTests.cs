using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class ConnectionReportConsentTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void OptInIsLocalAndNotImportedFromSettings()
    {
        var path = Path.Combine(_directory, "account");
        var store = new ConnectionReportConsent(path);
        Assert.False(store.Read());
        Assert.False(Directory.Exists(path));
        Directory.CreateDirectory(path);
        var config = Path.Combine(path, "config.yaml");
        File.WriteAllText(config, "app:\n  quality_reports_opt_in: true");
        Assert.False(store.Read());
        Assert.True(store.Write(true));
        Assert.True(new ConnectionReportConsent(path).Read());
        Assert.False(new ConnectionReportConsent(Path.Combine(_directory, "other")).Read());
        File.WriteAllText(config, "app: {}");
        Assert.True(store.Read());
        Assert.True(store.Write(false));
        Assert.False(new ConnectionReportConsent(path).Read());
        Assert.True(store.Write(false));
        Assert.Equal(config, Assert.Single(Directory.GetFiles(path)));
        Assert.Equal("app: {}", File.ReadAllText(config));
    }
}
