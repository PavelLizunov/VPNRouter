using VPNRouter.Android;
using VPNRouter.Core;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public class AndroidGeoDataPreparationTests
{
    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 0)]
    [InlineData(false, false, 0)]
    public async Task ConnectLoadsBothValidatedListsOnlyForDirectRouting(bool bypass, bool strict, int requests)
    {
        var previous = AppPaths.DataDir;
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            AppPaths.OverrideDataDir(dir.FullName);
            var http = new FakeHttpClient()
                .SetupStream("geoip-ru.srs", RuleSetSamples.GeoIpRule())
                .SetupStream("geosite-tld-ru.srs", RuleSetSamples.UpstreamGeositeTldRu());
            var downloader = new GeoDataDownloader(http, Serilog.Core.Logger.None, RuleSetSamples.CheckFixtureContentsAsync);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var rules = new AndroidGeoDataPreparation();
                await AndroidGeoDataPreparation.PrepareAsync(bypass, strict, downloader.EnsureGeoFilesAsync);
                Assert.Equal(requests, http.SentStreamingRequests.Count);
                Assert.Equal(requests > 0, GeoDataDownloader.UseGeoBypass(bypass && !strict, rules.OnMissingRuleSet,
                    RuleSetSamples.CheckFixtureContentsAsync));
                Assert.False(rules.ColdStartOnly);
            }
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TimeoutKeepsLiveRouteProtectedAndIdentifiesTheMissingRule()
    {
        var previous = AppPaths.DataDir;
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            AppPaths.OverrideDataDir(dir.FullName);
            CancellationToken observed = default;
            await AndroidGeoDataPreparation.PrepareAsync(true, false, async ct =>
            {
                observed = ct;
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return true;
            }, TimeSpan.FromMilliseconds(30));
            Assert.True(observed.IsCancellationRequested);
            var rules = new AndroidGeoDataPreparation();
            Assert.False(GeoDataDownloader.UseGeoBypass(true, rules.OnMissingRuleSet, RuleSetSamples.CheckFixtureContentsAsync));
            Assert.True(rules.ColdStartOnly);
            Assert.True(rules.MissingGeo);

            var other = new AndroidGeoDataPreparation();
            Assert.Null(ConfigGenerator.ResolveAdBlock((_, _) => null, other.OnMissingRuleSet));
            Assert.True(other.ColdStartOnly);
            Assert.False(other.MissingGeo);
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            dir.Delete(recursive: true);
        }
    }
}
