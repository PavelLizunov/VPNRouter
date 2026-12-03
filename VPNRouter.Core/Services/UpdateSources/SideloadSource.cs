#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services.UpdateSources;

public sealed class SideloadSource : IUpdateSource
{
    private readonly IHttpClient _http;
    private readonly UpdateSettings _settings;
    private readonly string _currentVersion;
    private readonly IAndroidInstaller _installer;

    public string SourceId => "sideload";

    public SideloadSource(
        UpdateSettings settings,
        string currentVersion,
        IHttpClient http,
        IAndroidInstaller installer)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _currentVersion = currentVersion ?? throw new ArgumentNullException(nameof(currentVersion));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
    }

    public async Task<UpdateSourceInfo?> CheckAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.GitHubRepo) ||
            !UpdateChecker.TryParseSemVer(_currentVersion, out var current))
            throw new InvalidOperationException("Android update check is not configured.");

        var releases = await ReadReleaseCatalogAsync(ct).ConfigureAwait(false);
        if (!ReleaseCandidates.Parse(releases).Any(release => release.Parsed.HasValue))
            throw new InvalidOperationException("Android release catalog contains no usable release metadata.");

        var newer = ReleaseCandidates.NewerThan(releases, _settings.IsExperimental, current);

        if (newer.Count == 0)
            return null;

        var latest = newer[0];
        var apk = FindApkAsset(latest.Release.Assets, latest.Tag);
        if (apk == null ||
            !Uri.TryCreate(apk.BrowserDownloadUrl, UriKind.Absolute, out var apkUri) ||
            (apkUri.Scheme != Uri.UriSchemeHttp && apkUri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("No compatible APK is available for the latest Android release.");

        var shaAsset = FindChecksumAsset(latest.Release.Assets, apk);
        var sha = shaAsset == null ? null : await ReadChecksumAsync(shaAsset, ct).ConfigureAwait(false);
        if (sha == null && (shaAsset != null || IsArm64Apk(apk.Name, latest.Tag)))
            throw new InvalidOperationException("Android APK checksum is missing or invalid.");

        var notes = newer
            .Where(r => !string.IsNullOrWhiteSpace(r.Release.Body))
            .Select(r => r.Release.Body!.Trim());

        return new UpdateSourceInfo(
            Version: latest.Tag,
            ReleaseUrl: latest.Release.HtmlUrl ?? string.Empty,
            AssetName: apk.Name,
            DownloadUrl: apk.BrowserDownloadUrl,
            AssetSize: apk.Size,
            AssetSha256: sha,
            IsPrerelease: latest.Release.Prerelease,
            ReleaseNotes: string.Join("\n\n", notes));
    }

    private async Task<GitHubRelease[]> ReadReleaseCatalogAsync(CancellationToken ct)
    {
        const int pageSize = 30;
        const int pageLimit = 10;
        var catalog = new List<GitHubRelease>();
        for (var page = 1; page <= pageLimit; page++)
        {
            var url = $"https://api.github.com/repos/{_settings.GitHubRepo}/releases?per_page={pageSize}&page={page}";
            var response = await _http.SendAsync(
                new HttpRequest(System.Net.Http.HttpMethod.Get, new Uri(url)), ct).ConfigureAwait(false);
            if (!response.IsSuccess())
                throw new InvalidOperationException("Android release catalog is unavailable.");

            GitHubRelease[]? releases;
            try
            {
                releases = JsonSerializer.Deserialize(
                    response.AsString(), VPNRouter.Core.Json.AppJsonContext.Default.GitHubReleaseArray);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException("Android release catalog is invalid.", ex);
            }
            if (releases is null || releases.Any(release => release == null))
                throw new InvalidOperationException("Android release catalog is invalid.");
            catalog.AddRange(releases);
            if (releases.Length < pageSize) return catalog.ToArray();
        }
        throw new InvalidOperationException("Android release catalog is incomplete.");
    }

    public async Task<string> DownloadAsync(
        UpdateSourceInfo info,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (string.IsNullOrWhiteSpace(info.DownloadUrl))
            throw new InvalidOperationException("Update info has no download URL.");
        var expectedSha = info.AssetSha256;
        if ((expectedSha != null || IsArm64Apk(info.AssetName, info.Version)) && !IsValidSha256(expectedSha))
            throw new InvalidOperationException("Android APK checksum is missing or invalid.");

        var apkPath = await _installer.DownloadApkAsync(info, progress, ct).ConfigureAwait(false);

        if (expectedSha != null)
        {
            string actual;
            await using (var fs = File.OpenRead(apkPath))
            {
                var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
                actual = Convert.ToHexStringLower(hash);
            }
            if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(apkPath); } catch { }
                throw new InvalidOperationException(
                    "APK checksum mismatch — download is corrupted or tampered. " +
                    $"Expected: {expectedSha}\nGot:      {actual}");
            }
        }

        return apkPath;
    }

    public Task<bool> ApplyAsync(
        UpdateSourceInfo info,
        string stagedPath,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (string.IsNullOrWhiteSpace(stagedPath))
            throw new ArgumentException("Staged path must be non-empty.", nameof(stagedPath));
        return _installer.BeginInstallAsync(stagedPath, ct);
    }

    private async Task<string?> ReadChecksumAsync(GitHubAsset asset, CancellationToken ct)
    {
        if (!Uri.TryCreate(asset.BrowserDownloadUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        var response = await _http.SendAsync(new HttpRequest(System.Net.Http.HttpMethod.Get, uri), ct).ConfigureAwait(false);
        if (!response.IsSuccess()) return null;

        var value = response.AsString().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return IsValidSha256(value) ? value!.ToLowerInvariant() : null;
    }

    private static bool IsValidSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool IsArm64Apk(string name, string version) =>
        string.Equals(name, $"VPNRouter-v{version}-android-arm64.apk", StringComparison.OrdinalIgnoreCase);

    private static GitHubAsset? FindApkAsset(GitHubAsset[]? assets, string version)
    {
        if (assets == null) return null;

        var arm64 = assets.FirstOrDefault(a => IsArm64Apk(a.Name, version));
        if (arm64 != null) return arm64;

        var legacy = assets.FirstOrDefault(a =>
        {
            var name = a.Name ?? string.Empty;
            return name.StartsWith("VPNRouter-v", StringComparison.OrdinalIgnoreCase) &&
                   name.EndsWith("-android.apk", StringComparison.OrdinalIgnoreCase);
        });
        if (legacy != null) return legacy;

        return assets.FirstOrDefault(a =>
        {
            var name = a.Name ?? string.Empty;
            return name.StartsWith("com.ninitux.vpnrouter", StringComparison.OrdinalIgnoreCase) &&
                   name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);
        });
    }

    private static GitHubAsset? FindChecksumAsset(GitHubAsset[]? assets, GitHubAsset? apkAsset)
    {
        if (assets == null || apkAsset == null) return null;
        var target = $"{apkAsset.Name}.sha256";
        return assets.FirstOrDefault(a =>
            string.Equals(a.Name, target, StringComparison.OrdinalIgnoreCase));
    }
}

public interface IAndroidInstaller
{
    Task<string> DownloadApkAsync(
        UpdateSourceInfo info,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct);

    Task<bool> BeginInstallAsync(string apkPath, CancellationToken ct);
}
