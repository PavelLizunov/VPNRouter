using VPNRouter.Core;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class GeoDataDownloaderDamagedFileTests : IDisposable
{
    private const string Url = "https://rules.example/geosite-tld-ru.srs";
    private const long MinSize = 100;

    private readonly string _dir;
    private readonly string _dest;

    public GeoDataDownloaderDamagedFileTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "vpnr-geo-damaged-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _dest = Path.Combine(_dir, "geosite-ru.srs");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private Task<bool> EnsureAsync(FakeHttpClient http) =>
        new GeoDataDownloader(http, Serilog.Core.Logger.None, RuleSetSamples.CheckFixtureContentsAsync)
            .EnsureFileAsync(Url, _dest, MinSize, "geosite-ru", TestContext.Current.CancellationToken);

    [Fact]
    public async Task DamagedDownload_IsNotInstalled()
    {
        var http = new FakeHttpClient().SetupStream("rules.example", RuleSetSamples.ZeroFilled(155));

        var ok = await EnsureAsync(http);

        Assert.False(ok);
        Assert.False(File.Exists(_dest));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }
}
