#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class IUpdateSourceContractTests
{
    private const string ReleasesApi =
        "https://api.github.com/repos/PavelLizunov/VPNRouter/releases";
    private const string CurrentVersion = "2.32.0";
    private const string TestRepo = "PavelLizunov/VPNRouter";

    [Fact]
    public async Task GitHubReleaseSource_CheckAsync_HappyPath_ReturnsInfo()
    {
        const string newerVersion = "2.32.1";
        var assetName = AssetNameForCurrentPlatform("2.32.1");
        var assetUrl = $"https://github.com/foo/bar/releases/download/v{newerVersion}/{assetName}";
        var shaName = $"{assetName}.sha256";
        var shaUrl = $"{assetUrl}.sha256";
        var canonicalSha = new string('a', 64);

        var releasesJson = BuildReleasesJson(new[]
        {
            new ReleaseStub(
                Tag: $"v{newerVersion}",
                Prerelease: false,
                Body: "**v2.32.1** — bug fixes",
                Assets: new[] {
                    new AssetStub(assetName, assetUrl, 12_345_678),
                    new AssetStub(shaName, shaUrl, 64),
                }),
        });

        var fake = new FakeHttpClient()
            .Setup(ReleasesApi, releasesJson)
            .Setup(shaUrl, canonicalSha);

        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "stable" },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var info = await source.CheckAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(info);
        Assert.Equal(newerVersion, info!.Version);
        Assert.Equal(assetUrl, info.DownloadUrl);
        Assert.Equal(12_345_678, info.AssetSize);
        Assert.Equal(canonicalSha, info.AssetSha256);
        Assert.False(info.IsPrerelease);
        Assert.Contains("v2.32.1", info.ReleaseNotes);
        Assert.Equal("github", source.SourceId);
    }

    [Fact]
    public async Task GitHubReleaseSource_CheckAsync_NoNewerVersion_ReturnsNull()
    {
        var assetName = AssetNameForCurrentPlatform(CurrentVersion);
        var releasesJson = BuildReleasesJson(new[]
        {
            new ReleaseStub(
                Tag: $"v{CurrentVersion}",
                Prerelease: false,
                Body: "Current release",
                Assets: new[] {
                    new AssetStub(assetName, $"https://example.com/{assetName}", 1_000_000),
                }),
        });

        var fake = new FakeHttpClient().Setup(ReleasesApi, releasesJson);
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "stable" },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var info = await source.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Null(info);
    }

    [Fact]
    public async Task GitHubReleaseSource_CheckAsync_MissingSidecar_ReturnsNull()
    {
        const string newerVersion = "2.32.1";
        var assetName = AssetNameForCurrentPlatform(newerVersion);
        var assetUrl = $"https://github.com/foo/bar/releases/download/v{newerVersion}/{assetName}";
        var releasesJson = BuildReleasesJson(new[]
        {
            new ReleaseStub(
                Tag: $"v{newerVersion}",
                Prerelease: false,
                Body: "No sidecar",
                Assets: new[] {
                    new AssetStub(assetName, assetUrl, 12_345_678),
                }),
        });

        var fake = new FakeHttpClient().Setup(ReleasesApi, releasesJson);
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "stable" },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var info = await source.CheckAsync(TestContext.Current.CancellationToken);
        Assert.Null(info);
    }

    [Fact]
    public async Task GitHubReleaseSource_CheckAsync_StableChannel_SkipsPrerelease()
    {
        var assetName = AssetNameForCurrentPlatform("2.33.0-r1");
        var releasesJson = BuildReleasesJson(new[]
        {
            new ReleaseStub(
                Tag: "v2.33.0-r1",
                Prerelease: true,
                Body: "Candidate",
                Assets: new[] {
                    new AssetStub(assetName, $"https://example.com/{assetName}", 1_000),
                }),
        });

        var fake = new FakeHttpClient().Setup(ReleasesApi, releasesJson);
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "stable" },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var info = await source.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Null(info);
    }

    [Theory]
    [InlineData("stable", "2.53.2", "2.53.3", "2.53.3")]
    [InlineData("experimental", "2.53.2", "2.53.3", "2.54.0-r4")]
    [InlineData("stable", "2.54.0-r4", "2.54.0", "2.54.0")]
    [InlineData("experimental", "2.54.0-r4", "2.54.0", "2.54.0")]
    [InlineData("stable", "2.54.0", "2.54.0", null)]
    [InlineData("experimental", "2.54.0", "2.54.0", null)]
    public async Task GitHubReleaseSource_CheckAsync_UsesTagAndChannelEvenWithoutThePrereleaseFlag(
        string channel, string installed, string stable, string? expected)
    {
        var http = new FakeHttpClient();
        var releases = new List<ReleaseStub>();
        foreach (var version in new[] { "2.54.0-r4", stable })
        {
            var name = AssetNameForCurrentPlatform(version);
            var url = $"https://example.invalid/{name}";
            releases.Add(new ReleaseStub($"v{version}", false, version,
                [new AssetStub(name, url, 1_000), new AssetStub(name + ".sha256", url + ".sha256", 64)]));
            http.Setup(url + ".sha256", new string('a', 64));
        }
        http.Setup(ReleasesApi, BuildReleasesJson(releases));
        var source = new GitHubReleaseSource(new UpdateSettings { GitHubRepo = TestRepo, Channel = channel },
            installed, http, new FakeDesktopInstaller());

        var info = await source.CheckAsync(TestContext.Current.CancellationToken);

        if (expected == null)
        {
            Assert.Null(info);
            return;
        }
        Assert.NotNull(info);
        Assert.Equal(expected, info.Version);
        Assert.Equal(expected == "2.54.0-r4", info.IsPrerelease);
        if (!info.IsPrerelease) Assert.DoesNotContain("2.54.0-r4", info.ReleaseNotes);
    }

    [Fact]
    public async Task GitHubReleaseSource_DownloadAsync_StreamsProgressFromInstaller()
    {
        var info = SampleSourceInfo(sha: null);
        var fakeInstaller = new FakeDesktopInstaller
        {
            ProgressEmits = new[]
            {
                new DownloadProgress(0, 1000),
                new DownloadProgress(500, 1000),
                new DownloadProgress(1000, 1000),
            },
            ReturnPath = @"C:\fake\staging\extracted",
        };
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo },
            CurrentVersion,
            new FakeHttpClient(),
            fakeInstaller);

        var captured = new List<DownloadProgress>();
        var sink = new CapturingProgress(captured);

        var path = await source.DownloadAsync(info, sink, TestContext.Current.CancellationToken);

        Assert.Equal(@"C:\fake\staging\extracted", path);
        Assert.Equal(3, captured.Count);
        Assert.Equal(1000, captured[^1].BytesReceived);
        Assert.Equal(1000, captured[^1].TotalBytes);
        Assert.Equal(100, captured[^1].Percent);
    }

    [Fact]
    public async Task GitHubReleaseSource_DownloadAsync_ShaMismatch_ThrowsBeforeApply()
    {
        var zip = MinimalUpdateZip();
        const string releaseUrl = "https://github.com/" + TestRepo + "/releases";
        const string assetUrl = releaseUrl + "/download/v2.32.1/VPNRouter-v2.32.1-win.zip";
        var http = new FakeHttpClient().SetupStream(assetUrl, zip);
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo },
            CurrentVersion,
            http,
            new UpdateChecker(new UpdateSettings(), CurrentVersion, http));

        var info = new UpdateSourceInfo(
            Version: "2.32.1",
            ReleaseUrl: releaseUrl + "/tag/v2.32.1",
            AssetName: "VPNRouter-v2.32.1-win.zip",
            DownloadUrl: assetUrl,
            AssetSize: zip.LongLength,
            AssetSha256: new string('b', 64),
            IsPrerelease: false,
            ReleaseNotes: string.Empty);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.DownloadAsync(info, ct: TestContext.Current.CancellationToken));
        Assert.Contains("checksum mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GitHubReleaseSource_ListStableAsync_ReturnsRecentOlderVerifiedOnly()
    {
        var eligibleVersions = new[] { "2.31.9", "2.31.8", "2.31.7" };
        var releases = new List<ReleaseStub>();
        var fake = new FakeHttpClient();
        foreach (var version in eligibleVersions)
        {
            var assetName = AssetNameForCurrentPlatform(version);
            var assetUrl = $"https://example.com/{assetName}";
            releases.Add(new ReleaseStub(
                $"v{version}", false, $"Release {version}",
                new[]
                {
                    new AssetStub(assetName, assetUrl, 10_000),
                    new AssetStub($"{assetName}.sha256", $"{assetUrl}.sha256", 64),
                }));
            fake.Setup($"{assetUrl}.sha256", new string(version[^1], 64));
        }

        var missingShaName = AssetNameForCurrentPlatform("2.31.95");
        releases.Add(new ReleaseStub(
            "v2.31.95", false, "Missing checksum",
            new[] { new AssetStub(missingShaName, $"https://example.com/{missingShaName}", 10_000) }));
        var mislabeledCandidateName = AssetNameForCurrentPlatform("2.31.99-r1");
        var mislabeledCandidateUrl = $"https://example.com/{mislabeledCandidateName}";
        releases.Add(new ReleaseStub(
            "v2.31.99-r1", false, "Candidate mislabeled as stable",
            new[]
            {
                new AssetStub(mislabeledCandidateName, mislabeledCandidateUrl, 10_000),
                new AssetStub($"{mislabeledCandidateName}.sha256", $"{mislabeledCandidateUrl}.sha256", 64),
            }));
        fake.Setup($"{mislabeledCandidateUrl}.sha256", new string('f', 64));
        releases.Add(new ReleaseStub(
            "v2.31.98", false, "Draft",
            Array.Empty<AssetStub>(), Draft: true));

        fake.Setup(ReleasesApi, BuildReleasesJson(releases));
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "experimental" },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var result = await source.ListStableAsync(2, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "2.31.9", "2.31.8" }, result.Select(x => x.Version));
        Assert.All(result, x => Assert.Matches("^[0-9a-f]{64}$", x.AssetSha256));
        Assert.All(result, x => Assert.False(x.IsPrerelease));
    }

    [Fact]
    public async Task GitHubReleaseSource_ListOlderAsync_WithCandidates_ListsOlderCandidatesAndStableNewestFirst()
    {
        // running version is 2.32.0: older = 2.31.x stable and 2.31.x-rN candidates, plus the candidate of the running core version below the final
        var spec = new (string Tag, bool PreFlag, bool Draft, bool WithSha)[]
        {
            ("v2.31.9", false, false, true),
            ("v2.31.9-r4", true, false, true),
            ("v2.31.9-r2", true, false, true),
            ("v2.31.8", false, false, true),
            ("v2.31.7-r9", false, false, true),   // candidate whose release is not flagged as a prerelease: still a candidate
            ("v2.31.6", false, true, true),       // draft
            ("v2.31.5", false, false, false),     // no checksum
            ("v2.32.1", false, false, true),      // newer than the running build
            ("v2.32.0", false, false, true),      // the running build itself
        };
        var releases = new List<ReleaseStub>();
        var fake = new FakeHttpClient();
        foreach (var (tag, preFlag, draft, withSha) in spec)
        {
            var version = tag.TrimStart('v');
            var assetName = AssetNameForCurrentPlatform(version);
            var assetUrl = $"https://example.com/{assetName}";
            var assets = withSha
                ? new[] { new AssetStub(assetName, assetUrl, 10_000), new AssetStub($"{assetName}.sha256", $"{assetUrl}.sha256", 64) }
                : new[] { new AssetStub(assetName, assetUrl, 10_000) };
            releases.Add(new ReleaseStub(tag, preFlag, $"Release {tag}", assets, Draft: draft));
            if (withSha) fake.Setup($"{assetUrl}.sha256", new string('c', 64));
        }
        fake.Setup(ReleasesApi, BuildReleasesJson(releases));
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "experimental" },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var all = await source.ListOlderAsync(20, includePrereleases: true, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "2.31.9", "2.31.9-r4", "2.31.9-r2", "2.31.8", "2.31.7-r9" }, all.Select(x => x.Version));
        Assert.Equal(new[] { false, true, true, false, true }, all.Select(x => x.IsPrerelease));

        var capped = await source.ListOlderAsync(2, includePrereleases: true, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "2.31.9", "2.31.9-r4" }, capped.Select(x => x.Version));

        var stableOnly = await source.ListOlderAsync(20, includePrereleases: false, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "2.31.9", "2.31.8" }, stableOnly.Select(x => x.Version));
        Assert.All(stableOnly, x => Assert.False(x.IsPrerelease));
    }

    [Fact]
    public async Task GitHubReleaseSource_ListOlderAsync_ManyCandidates_StillOffersTheNewestStableReleases()
    {
        // ten candidates newer than every stable release: a plain "newest eight" would never reach a stable version
        var tags = Enumerable.Range(1, 10).Select(i => $"2.31.9-r{i}")
            .Concat(new[] { "2.31.0", "2.30.0", "2.29.0", "2.28.0" }).ToList();
        var releases = new List<ReleaseStub>();
        var fake = new FakeHttpClient();
        foreach (var version in tags)
        {
            var assetName = AssetNameForCurrentPlatform(version);
            var assetUrl = $"https://example.com/{assetName}";
            releases.Add(new ReleaseStub($"v{version}", version.Contains("-r"), $"Release {version}", new[]
            {
                new AssetStub(assetName, assetUrl, 10_000),
                new AssetStub($"{assetName}.sha256", $"{assetUrl}.sha256", 64),
            }));
            fake.Setup($"{assetUrl}.sha256", new string('e', 64));
        }
        fake.Setup(ReleasesApi, BuildReleasesJson(releases));
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "experimental" },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var list = await source.ListOlderAsync(8, includePrereleases: true, TestContext.Current.CancellationToken);

        Assert.Equal(
            new[] { "2.31.9-r10", "2.31.9-r9", "2.31.9-r8", "2.31.9-r7", "2.31.9-r6", "2.31.0", "2.30.0", "2.29.0" },
            list.Select(x => x.Version));
        Assert.Equal(new[] { true, true, true, true, true, false, false, false }, list.Select(x => x.IsPrerelease));

        // a small cap keeps the old meaning: the newest items of any kind
        var small = await source.ListOlderAsync(3, includePrereleases: true, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "2.31.9-r10", "2.31.9-r9", "2.31.9-r8" }, small.Select(x => x.Version));
    }

    [Fact]
    public async Task GitHubReleaseSource_ListOlderAsync_RunningCandidate_ListsEarlierCandidates()
    {
        var versions = new[] { "2.32.0-r1", "2.32.0-r2", "2.32.0-r3", "2.32.0-r4" };
        var releases = new List<ReleaseStub>();
        var fake = new FakeHttpClient();
        foreach (var version in versions)
        {
            var assetName = AssetNameForCurrentPlatform(version);
            var assetUrl = $"https://example.com/{assetName}";
            releases.Add(new ReleaseStub($"v{version}", true, $"Candidate {version}", new[]
            {
                new AssetStub(assetName, assetUrl, 10_000),
                new AssetStub($"{assetName}.sha256", $"{assetUrl}.sha256", 64),
            }));
            fake.Setup($"{assetUrl}.sha256", new string('d', 64));
        }
        fake.Setup(ReleasesApi, BuildReleasesJson(releases));
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "experimental" },
            "2.32.0-r3",
            fake,
            new FakeDesktopInstaller());

        var older = await source.ListOlderAsync(8, includePrereleases: true, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "2.32.0-r2", "2.32.0-r1" }, older.Select(x => x.Version));
    }

    [Fact]
    public async Task GitHubReleaseSource_ListStableAsync_InvalidChecksum_HidesRelease()
    {
        const string version = "2.31.9";
        var assetName = AssetNameForCurrentPlatform(version);
        var assetUrl = $"https://example.com/{assetName}";
        var releasesJson = BuildReleasesJson(new[]
        {
            new ReleaseStub(
                $"v{version}", false, "Bad checksum",
                new[]
                {
                    new AssetStub(assetName, assetUrl, 10_000),
                    new AssetStub($"{assetName}.sha256", $"{assetUrl}.sha256", 64),
                }),
        });
        var fake = new FakeHttpClient()
            .Setup(ReleasesApi, releasesJson)
            .Setup($"{assetUrl}.sha256", "not-a-sha");
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var result = await source.ListStableAsync(3, TestContext.Current.CancellationToken);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GitHubReleaseSource_ListStableAsync_WrongVersionAsset_HidesRelease()
    {
        const string releaseVersion = "2.31.9";
        var wrongAssetName = AssetNameForCurrentPlatform("2.31.8");
        var wrongAssetUrl = $"https://example.com/{wrongAssetName}";
        var releasesJson = BuildReleasesJson(new[]
        {
            new ReleaseStub(
                $"v{releaseVersion}", false, "Mismatched asset",
                new[]
                {
                    new AssetStub(wrongAssetName, wrongAssetUrl, 10_000),
                    new AssetStub($"{wrongAssetName}.sha256", $"{wrongAssetUrl}.sha256", 64),
                }),
        });
        var fake = new FakeHttpClient()
            .Setup(ReleasesApi, releasesJson)
            .Setup($"{wrongAssetUrl}.sha256", new string('a', 64));
        var source = new GitHubReleaseSource(
            new UpdateSettings { GitHubRepo = TestRepo },
            CurrentVersion,
            fake,
            new FakeDesktopInstaller());

        var result = await source.ListStableAsync(3, TestContext.Current.CancellationToken);

        Assert.Empty(result);
    }

    [Theory]
    [InlineData("2.51.2", "stable", false)]
    [InlineData("2.51.3-r2", "experimental", false)]
    [InlineData("2.51.3-r2", "experimental", true)]
    public async Task SideloadSource_CheckAsync_SelectsPublishedArm64ApkAndChecksum(
        string currentVersion, string channel, bool includeLegacyApks)
    {
        const string tag = "v2.51.3";
        const string apkName = "VPNRouter-v2.51.3-android-arm64.apk";
        const string downloadBase = "https://github.com/" + TestRepo + "/releases/download/" + tag;
        const string apkUrl = downloadBase + "/" + apkName;
        var expectedSha = new string('a', 64);
        var checksum = includeLegacyApks
            ? $"{expectedSha.ToUpperInvariant()}\t{apkName}\n"
            : $"{expectedSha}  {apkName}\n";
        var assets = new List<AssetStub>();
        if (includeLegacyApks)
        {
            const string legacyApk = "VPNRouter-v2.51.3-android.apk";
            assets.Add(new AssetStub(legacyApk, $"{downloadBase}/{legacyApk}", 40_000_000));
            assets.Add(new AssetStub($"{legacyApk}.sha256", $"{downloadBase}/{legacyApk}.sha256", 92));
            assets.Add(new AssetStub("com.ninitux.vpnrouter-Signed.apk",
                $"{downloadBase}/com.ninitux.vpnrouter-Signed.apk", 40_000_000));
        }
        assets.Add(new AssetStub($"{apkName}.sha256", $"{apkUrl}.sha256", checksum.Length));
        assets.Add(new AssetStub(apkName, apkUrl, 41_000_000));

        var releasesJson = BuildReleasesJson(new[]
        {
            new ReleaseStub(tag, Prerelease: false, Body: "Stable release", Assets: assets.ToArray()),
        });
        var fake = new FakeHttpClient()
            .Setup(ReleasesApi, releasesJson)
            .Setup($"{apkUrl}.sha256", checksum);
        var source = new SideloadSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = channel },
            currentVersion,
            fake,
            new FakeAndroidInstaller());

        var info = await source.CheckAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(info);
        Assert.Equal("2.51.3", info.Version);
        Assert.Equal(apkName, info.AssetName);
        Assert.Equal(apkUrl, info.DownloadUrl);
        Assert.Equal(41_000_000, info.AssetSize);
        Assert.Equal(expectedSha, info.AssetSha256);
        Assert.False(info.IsPrerelease);
    }

    [Theory]
    [InlineData("VPNRouter-v2.32.1-android.apk")]
    [InlineData("com.ninitux.vpnrouter-Signed.apk")]
    [InlineData(null)]
    public async Task SideloadSource_CheckAsync_UsesLegacyApkOrReportsNoCompatibleAsset(string? apkName)
    {
        var assets = new List<AssetStub>
        {
            new("VPNRouter-v2.32.1-win.zip", "https://example.com/update.zip", 12_000),
            new("VPNRouter-v2.32.1-android-x64.apk", "https://example.com/update-x64.apk", 41_000_000),
            new("VPNRouter-v2.32.0-android-arm64.apk", "https://example.com/old-update-arm64.apk", 41_000_000),
            new("VPNRouter-v2.32.1-android-arm64.apk.sha256", "https://example.com/update.apk.sha256", 99),
        };
        if (apkName != null)
            assets.Add(new AssetStub(apkName, $"https://example.com/{apkName}", 41_000_000));

        var releasesJson = BuildReleasesJson(new[]
        {
            new ReleaseStub(
                Tag: "v2.32.1",
                Prerelease: false,
                Body: string.Empty,
                Assets: assets.ToArray()),
        });

        var fake = new FakeHttpClient().Setup(ReleasesApi, releasesJson);
        var source = new SideloadSource(
            new UpdateSettings { GitHubRepo = TestRepo, Channel = "stable" },
            CurrentVersion,
            fake,
            new FakeAndroidInstaller());

        Assert.Equal("sideload", source.SourceId);
        var ct = TestContext.Current.CancellationToken;
        if (apkName == null)
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => source.CheckAsync(ct));
            Assert.Contains("No compatible APK", ex.Message);
            Assert.Single(fake.SentRequests);
            return;
        }

        var info = await source.CheckAsync(ct);
        Assert.NotNull(info);
        Assert.Equal(apkName, info.AssetName);
        Assert.Equal($"https://example.com/{apkName}", info.DownloadUrl);
        Assert.Equal(41_000_000, info.AssetSize);
        Assert.Null(info.AssetSha256);
    }

    [Theory]
    [InlineData(503, "[]")]
    [InlineData(200, "<html>Unavailable</html>")]
    [InlineData(200, "[]")]
    [InlineData(200, "[{}]")]
    public async Task SideloadSource_CheckAsync_BadCatalogIsNotUpToDate(int status, string body)
    {
        var http = new FakeHttpClient().Setup(ReleasesApi, body, status);
        var source = new SideloadSource(new UpdateSettings { GitHubRepo = TestRepo }, CurrentVersion,
            http, new FakeAndroidInstaller());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => source.CheckAsync(TestContext.Current.CancellationToken));
        Assert.Contains("release catalog", ex.Message);
        Assert.Single(http.SentRequests);
    }

    [Fact]
    public async Task SideloadSource_CheckAsync_StableChannelWithNoNewerStableReleaseReturnsNull()
    {
        var body = BuildReleasesJson([
            new ReleaseStub($"v{CurrentVersion}", false, "Current stable", []),
            new ReleaseStub("v2.32.1-r1", true, "Newer experimental", []),
        ]);
        var http = new FakeHttpClient().Setup(ReleasesApi, body);
        var source = new SideloadSource(new UpdateSettings { GitHubRepo = TestRepo, Channel = "stable" },
            CurrentVersion, http, new FakeAndroidInstaller());

        Assert.Null(await source.CheckAsync(TestContext.Current.CancellationToken));
        Assert.Single(http.SentRequests);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(503)]
    public async Task SideloadSource_CheckAsync_FollowsFullPrereleasePageBeforeReportingStableResult(int secondPageStatus)
    {
        const string apkName = "VPNRouter-v2.32.1-android.apk";
        var prereleases = BuildReleasesJson(Enumerable.Range(1, 30)
            .Select(number => new ReleaseStub($"v2.32.2-r{number}", true, string.Empty, [])));
        var stable = BuildReleasesJson([
            new ReleaseStub("v2.32.1", false, "Stable on page two",
                [new AssetStub(apkName, $"https://example.invalid/{apkName}", 41_000_000)])
        ]);
        var http = new FakeHttpClient()
            .Setup($"{ReleasesApi}?per_page=30&page=1", prereleases)
            .Setup($"{ReleasesApi}?per_page=30&page=2", stable, secondPageStatus);
        var source = new SideloadSource(new UpdateSettings { GitHubRepo = TestRepo, Channel = "stable" },
            CurrentVersion, http, new FakeAndroidInstaller());
        var token = TestContext.Current.CancellationToken;

        if (secondPageStatus == 200)
        {
            var info = await source.CheckAsync(token);
            Assert.NotNull(info);
            Assert.Equal("2.32.1", info.Version);
            Assert.False(info.IsPrerelease);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => source.CheckAsync(token));
            Assert.Contains("release catalog", error.Message);
        }

        Assert.Collection(http.SentRequests,
            first => Assert.EndsWith("page=1", first.Uri.Query),
            second => Assert.EndsWith("page=2", second.Uri.Query));
    }

    [Theory]
    [InlineData(false, 200, true)]
    [InlineData(true, 503, true)]
    [InlineData(true, 200, false)]
    public async Task SideloadSource_CheckAsync_CanonicalApkRequiresUsableChecksum(bool sidecarPresent, int status, bool hex)
    {
        const string apkName = "VPNRouter-v2.32.1-android-arm64.apk";
        const string apkUrl = "https://example.com/" + apkName;
        const string shaUrl = apkUrl + ".sha256";
        var assets = new List<AssetStub>
        {
            new(apkName, apkUrl, 41_000_000),
            new("VPNRouter-v2.32.1-android.apk", "https://example.com/legacy.apk", 41_000_000),
        };
        if (sidecarPresent) assets.Add(new(apkName + ".sha256", shaUrl, 99));
        var body = BuildReleasesJson([new ReleaseStub("v2.32.1", false, "Stable", assets.ToArray())]);
        var http = new FakeHttpClient().Setup(ReleasesApi, body).Setup(shaUrl, new string(hex ? 'a' : 'z', 64), status);
        var source = new SideloadSource(new UpdateSettings { GitHubRepo = TestRepo }, CurrentVersion,
            http, new FakeAndroidInstaller());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => source.CheckAsync(TestContext.Current.CancellationToken));
        Assert.Contains("checksum", ex.Message);
        Assert.Equal(sidecarPresent ? 2 : 1, http.SentRequests.Count);
    }

    [Fact]
    public async Task SideloadSource_CheckAsync_DeclaredLegacyChecksumCannotBeIgnored()
    {
        const string apkName = "VPNRouter-v2.32.1-android.apk";
        const string apkUrl = "https://example.com/" + apkName;
        var body = BuildReleasesJson([new ReleaseStub("v2.32.1", false, "Stable",
            [new AssetStub(apkName, apkUrl, 41_000_000), new AssetStub(apkName + ".sha256", apkUrl + ".sha256", 99)])]);
        var http = new FakeHttpClient().Setup(ReleasesApi, body).Setup(apkUrl + ".sha256", "missing", 404);
        var source = new SideloadSource(new UpdateSettings { GitHubRepo = TestRepo }, CurrentVersion,
            http, new FakeAndroidInstaller());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => source.CheckAsync(TestContext.Current.CancellationToken));
        Assert.Contains("checksum", ex.Message);
        Assert.Equal(2, http.SentRequests.Count);
    }

    [Fact]
    public async Task SideloadSource_DownloadAsync_CanonicalApkWithoutChecksumDoesNotDownload()
    {
        var info = SampleSourceInfo(sha: null) with { AssetName = "VPNRouter-v2.32.1-android-arm64.apk" };
        var installer = new FakeAndroidInstaller();
        var source = new SideloadSource(new UpdateSettings { GitHubRepo = TestRepo }, CurrentVersion,
            new FakeHttpClient(), installer);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => source.DownloadAsync(info, ct: TestContext.Current.CancellationToken));
        Assert.Contains("checksum", ex.Message);
        Assert.Equal(0, installer.DownloadCallCount);
        Assert.Equal(0, installer.BeginInstallCallCount);
    }

    [Fact]
    public async Task SideloadSource_DownloadAsync_ShaMatch_ReturnsPath()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"vpnrouter-test-{Guid.NewGuid():N}.apk");
        var bytes = Encoding.UTF8.GetBytes("fake APK contents for SHA test");
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(tempPath, bytes, ct);
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(bytes));

        try
        {
            var info = SampleSourceInfo(sha: expectedSha);
            var fakeInstaller = new FakeAndroidInstaller { DownloadReturnPath = tempPath };
            var source = new SideloadSource(
                new UpdateSettings { GitHubRepo = TestRepo },
                CurrentVersion,
                new FakeHttpClient(),
                fakeInstaller);

            var path = await source.DownloadAsync(info, ct: ct);

            Assert.Equal(tempPath, path);
            Assert.True(File.Exists(tempPath));
        }
        finally
        {
            try { File.Delete(tempPath); } catch { }
        }
    }

    [Fact]
    public async Task SideloadSource_DownloadAsync_ShaMismatch_ThrowsAndDeletesFile()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"vpnrouter-test-{Guid.NewGuid():N}.apk");
        var bytes = Encoding.UTF8.GetBytes("fake APK contents for mismatch test");
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(tempPath, bytes, ct);
        var wrongSha = new string('b', 64);

        try
        {
            var info = SampleSourceInfo(sha: wrongSha);
            var fakeInstaller = new FakeAndroidInstaller { DownloadReturnPath = tempPath };
            var source = new SideloadSource(
                new UpdateSettings { GitHubRepo = TestRepo },
                CurrentVersion,
                new FakeHttpClient(),
                fakeInstaller);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => source.DownloadAsync(info, ct: ct));
            Assert.Contains("checksum mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(tempPath),
                "Corrupted APK must be deleted on SHA mismatch so the next attempt downloads fresh bytes.");

            Assert.Equal(0, fakeInstaller.BeginInstallCallCount);
        }
        finally
        {
            try { File.Delete(tempPath); } catch { }
        }
    }

    [Fact]
    public async Task SideloadSource_ApplyAsync_InvokesAndroidInstaller()
    {
        var info = SampleSourceInfo(sha: null);
        var fakeInstaller = new FakeAndroidInstaller { BeginInstallReturnValue = true };
        var source = new SideloadSource(
            new UpdateSettings { GitHubRepo = TestRepo },
            CurrentVersion,
            new FakeHttpClient(),
            fakeInstaller);

        var result = await source.ApplyAsync(info, @"/data/data/com.app/cache/update.apk", TestContext.Current.CancellationToken);

        Assert.True(result);
        Assert.Equal(1, fakeInstaller.BeginInstallCallCount);
        Assert.Equal(@"/data/data/com.app/cache/update.apk", fakeInstaller.LastApkPath);
    }

    private static byte[] MinimalUpdateZip()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("app/VPNRouter.GUI.dll");
            zip.CreateEntry("VPNRouter.App.dll");
            zip.CreateEntry("VPNRouter.Mac.dll");
        }
        return ms.ToArray();
    }

    private static string AssetNameForCurrentPlatform(string version)
    {
        if (OperatingSystem.IsMacOS())
            return $"VPNRouter-v{version}-mac.zip";
        if (OperatingSystem.IsLinux())
            return $"VPNRouter-v{version}-linux.tar.gz";
        return $"VPNRouter-v{version}-win.zip";
    }

    private static UpdateSourceInfo SampleSourceInfo(string? sha) => new(
        Version: "2.32.1",
        ReleaseUrl: "https://github.com/foo/bar/releases/tag/v2.32.1",
        AssetName: "VPNRouter-v2.32.1-android.apk",
        DownloadUrl: "https://example.com/VPNRouter-v2.32.1-android.apk",
        AssetSize: 41_000_000,
        AssetSha256: sha,
        IsPrerelease: false,
        ReleaseNotes: "Bug fixes");

    private static string BuildReleasesJson(IEnumerable<ReleaseStub> releases)
    {
        var sb = new StringBuilder("[");
        var first = true;
        foreach (var r in releases)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{")
              .Append($"\"tag_name\":{JsonStr(r.Tag)},")
              .Append($"\"body\":{JsonStr(r.Body)},")
              .Append($"\"html_url\":{JsonStr($"https://github.com/foo/bar/releases/tag/{r.Tag}")},")
              .Append($"\"draft\":{(r.Draft ? "true" : "false")},")
              .Append($"\"prerelease\":{(r.Prerelease ? "true" : "false")},")
              .Append("\"assets\":[");
            var firstA = true;
            foreach (var a in r.Assets)
            {
                if (!firstA) sb.Append(',');
                firstA = false;
                sb.Append("{")
                  .Append($"\"browser_download_url\":{JsonStr(a.Url)},")
                  .Append($"\"size\":{a.Size},")
                  .Append($"\"name\":{JsonStr(a.Name)}")
                  .Append("}");
            }
            sb.Append("]}");
        }
        sb.Append(']');
        return sb.ToString();

        static string JsonStr(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private sealed record ReleaseStub(
        string Tag,
        bool Prerelease,
        string Body,
        AssetStub[] Assets,
        bool Draft = false);
    private sealed record AssetStub(string Name, string Url, long Size);

    private sealed class CapturingProgress : IProgress<DownloadProgress>
    {
        private readonly List<DownloadProgress> _list;
        public CapturingProgress(List<DownloadProgress> list) => _list = list;
        public void Report(DownloadProgress value) => _list.Add(value);
    }

    private sealed class FakeDesktopInstaller : IDesktopInstaller
    {
        public IReadOnlyList<DownloadProgress> ProgressEmits { get; init; } = Array.Empty<DownloadProgress>();
        public string ReturnPath { get; init; } = string.Empty;
        public int DownloadCallCount { get; private set; }
        public int ApplyCallCount { get; private set; }

        public Task<string> DownloadAndStageAsync(
            UpdateSourceInfo info,
            IProgress<DownloadProgress>? progress,
            CancellationToken ct)
        {
            DownloadCallCount++;
            if (progress != null)
                foreach (var p in ProgressEmits)
                    progress.Report(p);
            return Task.FromResult(ReturnPath);
        }

        public Task<bool> ApplyStagedAsync(
            UpdateSourceInfo info,
            string stagedPath,
            CancellationToken ct)
        {
            ApplyCallCount++;
            return Task.FromResult(true);
        }
    }

    private sealed class FakeAndroidInstaller : IAndroidInstaller
    {
        public string DownloadReturnPath { get; set; } = string.Empty;
        public bool BeginInstallReturnValue { get; set; }
        public int DownloadCallCount { get; private set; }
        public int BeginInstallCallCount { get; private set; }
        public string? LastApkPath { get; private set; }

        public Task<string> DownloadApkAsync(
            UpdateSourceInfo info,
            IProgress<DownloadProgress>? progress,
            CancellationToken ct)
        {
            DownloadCallCount++;
            return Task.FromResult(DownloadReturnPath);
        }

        public Task<bool> BeginInstallAsync(string apkPath, CancellationToken ct)
        {
            BeginInstallCallCount++;
            LastApkPath = apkPath;
            return Task.FromResult(BeginInstallReturnValue);
        }
    }
}
