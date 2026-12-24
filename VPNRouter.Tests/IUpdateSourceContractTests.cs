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
