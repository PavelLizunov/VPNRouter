using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class BackgroundProbeConsentTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void OptInIsSeparateFromConnectionReportsAndSettings()
    {
        var path = Path.Combine(_directory, "account");
        var reports = new ConnectionReportConsent(path);
        var probes = new BackgroundProbeConsent(path);

        Assert.False(probes.Read());
        Assert.False(Directory.Exists(path));

        // Enabling #832 connection reports must leave background probes OFF.
        Assert.True(reports.Write(true));
        Assert.True(reports.Read());
        Assert.False(probes.Read());

        // Settings files or imported config keys must never enable background probes.
        var config = Path.Combine(path, "config.yaml");
        File.WriteAllText(config, "app:\n  help_project_opt_in: true\n  background_probes: true\n");
        Assert.False(probes.Read());

        // Enabling background probes is per-directory and independent of #832.
        Assert.True(probes.Write(true));
        Assert.True(new BackgroundProbeConsent(path).Read());
        Assert.False(new BackgroundProbeConsent(Path.Combine(_directory, "other")).Read());

        // Turning off #832 must not silently alter background probes, and vice versa.
        Assert.True(reports.Write(false));
        Assert.False(reports.Read());
        Assert.True(probes.Read());

        Assert.True(probes.Write(false));
        Assert.False(probes.Read());
        Assert.True(probes.Write(false));
        Assert.Equal(config, Assert.Single(Directory.GetFiles(path)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("true")]
    [InlineData("opt-in-v1")]
    [InlineData("opt-in-probes-v2")]
    [InlineData("opt-in-probes-v1\n")]
    public void DamagedOrWrongMarkerReadsAsOff(string content)
    {
        var store = new BackgroundProbeConsent(_directory);
        Assert.True(store.Write(true));
        var file = Assert.Single(Directory.GetFiles(_directory));
        File.WriteAllText(file, content);
        Assert.False(store.Read());
        Assert.True(store.Write(true));
        Assert.True(store.Read());
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void InaccessibleStoreFailsClosed()
    {
        var file = Path.Combine(_directory, "file");
        File.WriteAllText(file, "existing");
        foreach (var path in new string?[] { null, "", "relative", file })
        {
            var store = new BackgroundProbeConsent(path);
            Assert.False(store.Read());
            Assert.False(store.Write(true));
        }
        Assert.Equal("existing", File.ReadAllText(file));
    }
}
