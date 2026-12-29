using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Serilog;

namespace VPNRouter.Core.Services;

public sealed class ZapretDownloadException : Exception
{
    public ZapretErrorCategory Category { get; }
    public ZapretDownloadException(ZapretErrorCategory category, string message, Exception? inner = null)
        : base(message, inner) => Category = category;
}

public enum ZapretErrorCategory
{
    GitHubRateLimit,
    GitHubServerError,
    Network,
    Corrupted,
    Invalid,
    FileSystem,
    Concurrent,
    Unknown,
    Blocked,
}

public class ZapretUpdater
{
    private const string FlowsealRepo = "Flowseal/zapret-discord-youtube";
    internal const string CompatibleReleaseTag = ZapretEditionSpec.V1ReleaseTag;
    internal const string CompatibleV2ReleaseTag = ZapretEditionSpec.V2ReleaseTag;

    public const string FlowsealRepoPublic = FlowsealRepo;
    private const int MaxArchiveBytes = 64 * 1024 * 1024;
    private const int MaxEntries = 1024;
    private const int MaxEntryBytes = 32 * 1024 * 1024;
    private const int MaxExpandedBytes = 128 * 1024 * 1024;
    private const string GitHubApiBase = "https://api.github.com/repos";

    private static readonly SemaphoreSlim _downloadLock = new(1, 1);

    private readonly ILogger _logger;

    private readonly IHttpClient _http;

    public ZapretEdition Edition { get; }

    private static readonly TimeSpan DefaultDownloadTimeout = TimeSpan.FromMinutes(5);

    public static string ZapretDir => GetZapretDir(ZapretEdition.V1);
    public static string PackageDisplayPath => GetPackageDisplayPath(ZapretEdition.V1);
    public static string BinDir => GetBinDir(ZapretEdition.V1);
    public static string ListsDir => GetListsDir(ZapretEdition.V1);
    public static string WinwsExePath => GetWinwsExePath(ZapretEdition.V1);
    public static string VersionFilePath => GetVersionFilePath(ZapretEdition.V1);

    public static string GetZapretDir(ZapretEdition edition) => ZapretRuntimeDirectory.GetPackage(edition);
    public static string GetPackageDisplayPath(ZapretEdition edition) =>
        Path.Combine(ZapretRuntimeDirectory.Root, ZapretEditionSpec.PackageDirectoryName(edition));
    public static string GetBinDir(ZapretEdition edition) => Path.Combine(GetZapretDir(edition), "bin");
    public static string GetListsDir(ZapretEdition edition) => Path.Combine(GetZapretDir(edition), "lists");
    public static string GetLuaDir(ZapretEdition edition) => Path.Combine(GetZapretDir(edition), "lua");
    public static string GetWinwsExePath(ZapretEdition edition) =>
        Path.Combine(GetBinDir(edition), ZapretEditionSpec.ExecutableName(edition));
    public static string GetVersionFilePath(ZapretEdition edition) => Path.Combine(GetZapretDir(edition), "version.txt");

    public event Action<string>? StatusChanged;

    public ZapretUpdater(ILogger logger)
        : this(logger, PolicyHttpClient.Shared, ZapretEdition.V1)
    {
    }

    public ZapretUpdater(ILogger logger, ZapretEdition edition)
        : this(logger, PolicyHttpClient.Shared, edition)
    {
    }

    public ZapretUpdater(ILogger logger, IHttpClient http)
        : this(logger, http, ZapretEdition.V1)
    {
    }

    public ZapretUpdater(ILogger logger, IHttpClient http, ZapretEdition edition)
    {
        _logger = logger;
        _http = http ?? throw new ArgumentNullException(nameof(http));
        Edition = edition;
    }

    private static readonly IReadOnlyDictionary<string, string> GitHubApiHeaders =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Accept"] = "application/vnd.github.v3+json",
        };

    public static bool IsInstalled() => IsInstalled(ZapretEdition.V1);

    public static bool IsInstalled(ZapretEdition edition)
    {
        try
        {
            if (!Directory.Exists(ZapretRuntimeDirectory.Root)) return false;
            return ZapretRuntimeDirectory.WithPackage(edition, package => HasInstalledPackage(package, edition));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return false; }
    }

    public static string? GetLocalVersion() => GetLocalVersion(ZapretEdition.V1);

    public static string? GetLocalVersion(ZapretEdition edition)
    {
        try { return ZapretRuntimeDirectory.WithPackage(edition, ReadLocalVersion); }
        catch { return null; }
    }

    private static string? ReadLocalVersion(string package)
    {
        var version = Path.Combine(package, "version.txt");
        if (File.Exists(version)) return File.ReadAllText(version).Trim();

        var serviceBat = Path.Combine(package, "service.bat");
        if (File.Exists(serviceBat))
        {
            foreach (var line in File.ReadLines(serviceBat).Take(5))
            {
                var match = Regex.Match(line, @"LOCAL_VERSION=(.+)""");
                if (match.Success) return match.Groups[1].Value.Trim();
            }
        }
        return null;
    }

    internal sealed record InstalledCatalog(List<ZapretStrategy> Strategies, string? Version);

    internal static InstalledCatalog? ReadInstalledCatalog(ZapretEdition edition)
    {
        try
        {
            if (!Directory.Exists(ZapretRuntimeDirectory.Root)) return null;
            return ZapretRuntimeDirectory.WithPackage<InstalledCatalog?>(edition, package =>
            {
                if (!HasInstalledPackage(package, edition)) return null;

                // A failed read must not hide an installed package or discard the other field.
                List<ZapretStrategy> strategies;
                try { strategies = ParseStrategies(package, edition); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { strategies = []; }
                string? version;
                try { version = ReadLocalVersion(package); }
                catch { version = null; }
                return new InstalledCatalog(strategies, version);
            });
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return null; }
    }

    internal static bool ShouldUpdateToCompatibleRelease(string? localTag, ZapretEdition edition = ZapretEdition.V1)
    {
        // Older Flowseal releases can have a letter suffix, such as 1.9.7b.
        var localVersion = Regex.Replace(RemoteVersionChecker.NormalizeTag(localTag), @"[A-Za-z]+\z", "");
        return Version.TryParse(localVersion, out var version) && version < Version.Parse(ZapretEditionSpec.ReleaseTag(edition));
    }

    public Task DownloadAndExtractAsync(CancellationToken ct) => DownloadAndExtractAsync(ct, null);

    internal async Task DownloadAndExtractAsync(CancellationToken ct, ZapretManager? owner)
    {
        if (!await _downloadLock.WaitAsync(TimeSpan.Zero, ct).ConfigureAwait(false))
        {
            throw new ZapretDownloadException(
                ZapretErrorCategory.Concurrent,
                "A download is already in progress — wait for it to finish.");
        }

        var releaseTag = ZapretEditionSpec.ReleaseTag(Edition);
        var assetName = ZapretEditionSpec.AssetName(Edition);
        var exeName = ZapretEditionSpec.ExecutableName(Edition);
        try
        {
            StatusChanged?.Invoke("Fetching release info...");
            _logger.Information("[ZapretUpdater] Checking Flowseal release {Tag} ({Edition})", releaseTag, Edition);

            var apiUrl = $"{GitHubApiBase}/{FlowsealRepo}/releases/tags/{releaseTag}";
            string resp;
            try
            {
                resp = await RetryAsync(
                    () => FetchGitHubJsonAsync(apiUrl, ct),
                    attempts: 3,
                    baseDelayMs: 2000,
                    onRetry: (i, ex) =>
                    {
                        var secs = (2 * (1 << i)) / 1000 + 2;
                        StatusChanged?.Invoke($"Retry {i + 1}/3 in {secs}s (GitHub: {ShortError(ex)})");
                        _logger.Warning(ex, "[ZapretUpdater] API retry {N}", i + 1);
                    },
                    ct).ConfigureAwait(false);
            }
            catch (HttpRequestException hre) when ((int?)hre.StatusCode == 403)
            {
                throw new ZapretDownloadException(
                    ZapretErrorCategory.GitHubRateLimit,
                    "GitHub API rate limit reached. Try again in ~15 minutes.",
                    hre);
            }
            catch (HttpRequestException hre) when (hre.StatusCode is System.Net.HttpStatusCode sc && (int)sc >= 500)
            {
                throw new ZapretDownloadException(
                    ZapretErrorCategory.GitHubServerError,
                    $"GitHub is having issues ({(int)hre.StatusCode}). Try again in a minute.",
                    hre);
            }
            catch (TaskCanceledException tce) when (!ct.IsCancellationRequested)
            {
                throw new ZapretDownloadException(
                    ZapretErrorCategory.Network,
                    "Timed out talking to GitHub. Check your internet connection.",
                    tce);
            }
            catch (HttpRequestException hre)
            {
                throw new ZapretDownloadException(
                    ZapretErrorCategory.Network,
                    $"Network error talking to GitHub: {hre.Message}",
                    hre);
            }

            using var doc = ParseReleaseMetadata(resp);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("assets", out var assets)
                || assets.ValueKind != JsonValueKind.Array)
                throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "Invalid Flowseal release metadata.");
            if (!root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String
                || tag.GetString() != releaseTag)
                throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "Unexpected Flowseal release tag.");

            string? zipUrl = null;
            string? digest = null;
            long expectedSize = 0;
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object || !asset.TryGetProperty("name", out var name)
                    || name.ValueKind != JsonValueKind.String)
                    throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "Invalid Flowseal release asset metadata.");
                if (name.GetString() != assetName) continue;
                if (!asset.TryGetProperty("browser_download_url", out var downloadUrl) || downloadUrl.ValueKind != JsonValueKind.String)
                    throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "Unexpected Zapret release asset location.");
                zipUrl = downloadUrl.GetString();
                if (asset.TryGetProperty("digest", out var digestProperty) && digestProperty.ValueKind == JsonValueKind.String)
                    digest = digestProperty.GetString();
                if (asset.TryGetProperty("size", out var sizeProp) && sizeProp.ValueKind == JsonValueKind.Number)
                    sizeProp.TryGetInt64(out expectedSize);
                break;
            }

            if (zipUrl == null)
            {
                throw new ZapretDownloadException(
                    ZapretErrorCategory.Invalid,
                    "No ZIP asset with the expected name was found in the Flowseal release.");
            }

            if (!Uri.TryCreate(zipUrl, UriKind.Absolute, out var assetUri) || assetUri.Scheme != Uri.UriSchemeHttps
                || !assetUri.IsDefaultPort || assetUri.UserInfo.Length != 0 || assetUri.Host != "github.com"
                || assetUri.AbsolutePath != $"/{FlowsealRepo}/releases/download/{releaseTag}/{assetName}"
                || assetUri.Query.Length != 0 || assetUri.Fragment.Length != 0)
                throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "Unexpected Zapret release asset location.");

            if (digest is null || !Regex.IsMatch(digest, @"^(?i:sha256):[a-fA-F0-9]{64}\z"))
                throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "The Zapret release archive has no valid SHA-256 digest.");

            if (expectedSize is <= 0 or > MaxArchiveBytes)
                throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "Unexpected Zapret archive size.");
            var runtimeRoot = ZapretRuntimeDirectory.Root;
            using var installLock = OpenInstallLock(runtimeRoot);
            StatusChanged?.Invoke($"Downloading {releaseTag}...");
            _logger.Information("[ZapretUpdater] Downloading: {Url} (expected {Size} bytes)",
                zipUrl, expectedSize);

            var tempZip = Path.Combine(runtimeRoot, $"vpnr-zapret-{Guid.NewGuid():N}.zip");
            try
            {
                await RetryAsync(
                    async () =>
                    {
                        try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }

                        await using (var response = await _http.SendStreamingAsync(
                            new HttpRequest(
                                HttpMethod.Get,
                                assetUri,
                                Headers: GitHubApiHeaders,
                                Timeout: DefaultDownloadTimeout),
                            ct).ConfigureAwait(false))
                        {
                            if (!response.IsSuccess())
                                throw new HttpRequestException(
                                    $"HTTP {response.StatusCode} downloading ZIP",
                                    inner: null,
                                    statusCode: (System.Net.HttpStatusCode)response.StatusCode);

                            using var file = new FileStream(tempZip, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                            var buffer = new byte[65536];
                            int read;
                            while ((read = await response.Body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                            {
                                if (file.Position + read > expectedSize)
                                    throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "The Zapret archive exceeded its expected size.");
                                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                            }
                        }

                        var actualSize = new FileInfo(tempZip).Length;
                        if (actualSize != expectedSize)
                        {
                            throw new IOException(
                                $"Partial download: got {actualSize} bytes, expected {expectedSize}. " +
                                "Network likely dropped mid-transfer.");
                        }
                        return true;
                    },
                    attempts: 3,
                    baseDelayMs: 2000,
                    onRetry: (i, ex) =>
                    {
                        var secs = (2 * (1 << i)) / 1000 + 2;
                        StatusChanged?.Invoke($"Retry {i + 1}/3 in {secs}s (download: {ShortError(ex)})");
                        _logger.Warning(ex, "[ZapretUpdater] Download retry {N}", i + 1);
                    },
                    ct).ConfigureAwait(false);

                using (var archive = File.OpenRead(tempZip))
                {
                    var actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(archive, ct).ConfigureAwait(false));
                    if (!actual.Equals(digest[7..], StringComparison.OrdinalIgnoreCase))
                        throw new ZapretDownloadException(ZapretErrorCategory.Corrupted, "The Zapret release archive failed its SHA-256 check.");
                }
                var zipSize = new FileInfo(tempZip).Length;
                _logger.Information("[ZapretUpdater] Downloaded {Size} KB", zipSize / 1024);

                StatusChanged?.Invoke("Extracting...");
                var tempDir = Path.Combine(runtimeRoot, $"vpnr-zapret-extract-{Guid.NewGuid():N}");
                try
                {
                    _logger.Information("[ZapretUpdater] Extracting to {Dir}", tempDir);
                    try
                    {
                        ExtractPackage(tempZip, tempDir, ct);
                    }
                    catch (InvalidDataException ide)
                    {
                        throw new ZapretDownloadException(
                            ZapretErrorCategory.Corrupted,
                            "Downloaded file is corrupted (not a valid ZIP). Click Download to retry.",
                            ide);
                    }

                    var extractedRoot = tempDir;
                    var subdirs = Directory.GetDirectories(tempDir);
                    var rootFiles = Directory.GetFiles(tempDir);
                    _logger.Information("[ZapretUpdater] Extracted: {Dirs} dirs, {Files} files in root",
                        subdirs.Length, rootFiles.Length);

                    if (subdirs.Length == 1 && rootFiles.Length == 0)
                        extractedRoot = subdirs[0];

                    var testWinws = Path.Combine(extractedRoot, "bin", exeName);
                    if (!File.Exists(testWinws))
                    {
                        var actualContents = string.Join(", ",
                            Directory.GetFileSystemEntries(extractedRoot).Select(Path.GetFileName));
                        throw new ZapretDownloadException(
                            ZapretErrorCategory.Invalid,
                            $"Release doesn't contain bin/{exeName} (found: [{actualContents}]). " +
                            "Upstream release format changed — report a bug.");
                    }

                    ValidatePackage(extractedRoot, Edition);

                    StatusChanged?.Invoke("Installing...");
                    var version = ParseVersionFromServiceBat(extractedRoot) ?? releaseTag;
                    File.WriteAllText(Path.Combine(extractedRoot, "version.txt"), version);
                    ct.ThrowIfCancellationRequested();
                    PublishVerifiedPackage(extractedRoot, owner: owner, edition: Edition);
                    _logger.Information("[ZapretUpdater] Installed {Edition} version {Version}", Edition, version);
                    StatusChanged?.Invoke($"Installed {version}");
                }
                catch (ZapretDownloadException)
                {
                    throw;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "[ZapretUpdater] Extract/install failed");
                    throw new ZapretDownloadException(
                        ZapretErrorCategory.Unknown,
                        $"Install failed: {ex.Message}",
                        ex);
                }
                finally
                {
                    try { Directory.Delete(tempDir, recursive: true); } catch { }
                }
            }
            catch (ZapretDownloadException)
            {
                throw;
            }
            catch (IOException ioe)
            {
                throw new ZapretDownloadException(
                    ZapretErrorCategory.Network,
                    $"Download interrupted: {ioe.Message}. Click Download to retry.",
                    ioe);
            }
            finally
            {
                try { File.Delete(tempZip); } catch { }
            }
        }
        finally
        {
            _downloadLock.Release();
        }
    }

    private static JsonDocument ParseReleaseMetadata(string json)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException ex)
        {
            throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "Invalid Flowseal release metadata.", ex);
        }
    }

    private async Task<string> FetchGitHubJsonAsync(string url, CancellationToken ct)
    {
        var apiResp = await _http.SendAsync(
            new HttpRequest(
                HttpMethod.Get,
                new Uri(url),
                Headers: GitHubApiHeaders),
            ct).ConfigureAwait(false);
        if (!apiResp.IsSuccess())
        {
            throw new HttpRequestException(
                $"GitHub API HTTP {apiResp.StatusCode}",
                inner: null,
                statusCode: (System.Net.HttpStatusCode)apiResp.StatusCode);
        }
        return apiResp.AsString();
    }

    private static async Task<T> RetryAsync<T>(
        Func<Task<T>> op,
        int attempts,
        int baseDelayMs,
        Action<int, Exception>? onRetry,
        CancellationToken ct)
    {
        for (int i = 0; i < attempts; i++)
        {
            try
            {
                return await op().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (i < attempts - 1 && IsTransient(ex))
            {
                onRetry?.Invoke(i, ex);
                var delayMs = baseDelayMs * (1 << i);
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }
        }
        return await op().ConfigureAwait(false);
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        HttpRequestException hre when hre.StatusCode is System.Net.HttpStatusCode sc
            && ((int)sc >= 500 || (int)sc == 408 || (int)sc == 429) => true,
        HttpRequestException => true,
        TaskCanceledException => true,
        IOException => true,
        _ => false,
    };

    private static string ShortError(Exception ex) => ex switch
    {
        HttpRequestException hre when hre.StatusCode.HasValue => $"HTTP {(int)hre.StatusCode}",
        TaskCanceledException => "timeout",
        IOException => "network drop",
        _ => ex.GetType().Name,
    };

    private static void ExtractPackage(string zip, string target, CancellationToken ct)
    {
        using var archive = ZipFile.OpenRead(zip);
        if (archive.Entries.Count is 0 or > MaxEntries)
            throw new InvalidDataException("Unexpected file count in the Zapret package.");
        long total = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var buffer = new byte[65536];
        var root = Path.GetFullPath(target);
        if (!Path.EndsInDirectorySeparator(root)) root += Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = entry.FullName.TrimEnd('/');
            var parts = name.Split('/');
            if (parts.Length > 16 || !seen.Add(name) || parts.Any(part =>
                    part.Length is 0 or > 128 || part.EndsWith('.') || part.EndsWith(' ') ||
                    part.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || part.Any(char.IsControl) ||
                    Regex.IsMatch(part, @"^(?i:CON|NUL|AUX|PRN|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])(?:\.|$)")) ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Unexpected path or link in the Zapret package.");
            if (entry.Length > MaxEntryBytes || entry.Length > MaxExpandedBytes - total)
                throw new InvalidDataException("Expanded Zapret package exceeds its size limit.");
            total += entry.Length;
            var dest = Path.GetFullPath(Path.Combine(root, name));
            if (!dest.StartsWith(root, StringComparison.Ordinal))
                throw new InvalidDataException("Zapret archive entry is outside its staging directory.");
            if (entry.FullName.EndsWith('/'))
            {
                if (entry.Length != 0) throw new InvalidDataException("Invalid Zapret directory entry.");
                Directory.CreateDirectory(dest);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var source = entry.Open();
            using var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            int read;
            while ((read = source.Read(buffer)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (output.Position + read > entry.Length)
                    throw new InvalidDataException("Zapret file exceeds its declared size.");
                output.Write(buffer, 0, read);
            }
            if (output.Position != entry.Length) throw new InvalidDataException("Incomplete Zapret file.");
        }
    }

    private static void ValidatePackage(string root, ZapretEdition edition = ZapretEdition.V1, bool verifyStrategyFiles = false)
    {
        string[] required = edition == ZapretEdition.V2
            ? [
                "bin/winws2.exe", "bin/cygwin1.dll", "bin/WinDivert.dll", "bin/WinDivert64.sys",
                "lists/list-general.txt",
                "lua/blobs.lua", "lua/zapret-lib.lua", "lua/zapret-antidpi.lua",
                "lua/wssize-compensate.lua", "lua/wssize-retry.lua"
            ]
            : [
                "bin/winws.exe", "bin/cygwin1.dll", "bin/WinDivert.dll", "bin/WinDivert64.sys",
                "lists/list-general.txt"
            ];
        foreach (var name in required)
        {
            var file = new FileInfo(Path.Combine(root, name));
            if (!file.Exists || file.Length == 0)
                throw new ZapretDownloadException(ZapretErrorCategory.Invalid, $"The Zapret package is missing {name}.");
            if (name.StartsWith("bin/", StringComparison.Ordinal) && !IsAmd64Image(file))
                throw new ZapretDownloadException(ZapretErrorCategory.Invalid, $"Expected a 64-bit Windows image at {name}.");
        }
        var youtubeWs = edition == ZapretEdition.V2
            ? ZapretActions.GetYoutubeWsMode(root)
            : ZapretActions.YoutubeWsMode.Disabled;
        if (!Directory.EnumerateFiles(root, "general*.bat").Any(file =>
                ExtractWinwsArgs(file, "%BIN%", "%LISTS%", edition: edition, luaPath: "%LUA%", youtubeWs: youtubeWs) is { } options &&
                (edition == ZapretEdition.V2
                    ? (options.Contains("--wf-tcp-out=", StringComparison.Ordinal) || options.Contains("--wf-udp-out=", StringComparison.Ordinal))
                      && options.Contains("--lua-desync=", StringComparison.Ordinal)
                    : (options.Contains("--wf-tcp=", StringComparison.Ordinal) || options.Contains("--wf-udp=", StringComparison.Ordinal))
                      && options.Contains("--dpi-desync=", StringComparison.Ordinal)) &&
                (!verifyStrategyFiles || StrategyFilesExist(root, options, edition))))
            throw new ZapretDownloadException(ZapretErrorCategory.Invalid, "The Zapret package has no usable strategy.");
    }

    internal static bool StrategyFilesExist(string package, string options, ZapretEdition edition = ZapretEdition.V1)
    {
        foreach (var argument in FirewallManager.SplitShellArgs(options))
        {
            var separator = argument.IndexOf('=');
            if (separator < 0) continue;
            var value = argument[(separator + 1)..];
            if (value.StartsWith('@')) value = value[1..];
            string directory;
            string relative;
            if (value.StartsWith("%BIN%", StringComparison.OrdinalIgnoreCase))
            {
                directory = "bin";
                relative = value[5..];
            }
            else if (value.StartsWith("%LISTS%", StringComparison.OrdinalIgnoreCase))
            {
                directory = "lists";
                relative = value[7..];
            }
            else if (edition == ZapretEdition.V2 && value.StartsWith("%LUA%", StringComparison.OrdinalIgnoreCase))
            {
                directory = "lua";
                relative = value[5..];
            }
            else continue;

            var root = Path.Combine(package, directory) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(relative, root);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!path.StartsWith(root, comparison) || !File.Exists(path)) return false;
        }
        return true;
    }

    internal static bool HasUsableInstalledPackage(string package) => HasUsableInstalledPackage(package, ZapretEdition.V1);

    internal static bool HasUsableInstalledPackage(string package, ZapretEdition edition)
    {
        try
        {
            ValidatePackage(package, edition, verifyStrategyFiles: true);
            return true;
        }
        catch (Exception ex) when (ex is ZapretDownloadException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static bool IsAmd64Image(FileInfo file)
    {
        using var input = file.OpenRead();
        var length = input.Length;
        if (length is < 64 or > MaxEntryBytes) return false;
        try
        {
            using var reader = new PEReader(input);
            var headers = reader.PEHeaders;
            var coff = headers.CoffHeader;
            var pe = headers.PEHeader;
            const int optionalHeaderSize = 112 + 16 * 8; // PE32+ with the standard directory table
            if (pe?.Magic != PEMagic.PE32Plus || coff.Machine != Machine.Amd64 ||
                headers.CoffHeaderStartOffset < 64 + 4 || coff.SizeOfOptionalHeader != optionalHeaderSize ||
                coff.NumberOfSections is < 1 or > 96 || pe.NumberOfRvaAndSizes is < 0 or > 16 ||
                !coff.Characteristics.HasFlag(Characteristics.ExecutableImage) ||
                coff.Characteristics.HasFlag(Characteristics.Bit32Machine) || headers.CorHeader != null)
                return false;

            var dll = file.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase);
            var driver = file.Extension.Equals(".sys", StringComparison.OrdinalIgnoreCase);
            if (driver ? pe.Subsystem != Subsystem.Native :
                pe.Subsystem is not (Subsystem.WindowsCui or Subsystem.WindowsGui) ||
                coff.Characteristics.HasFlag(Characteristics.Dll) != dll)
                return false;

            var tableEnd = (long)headers.PEHeaderStartOffset + optionalHeaderSize + 40 * coff.NumberOfSections;
            if (pe.FileAlignment is < 512 or > 65536 || !int.IsPow2(pe.FileAlignment) ||
                !int.IsPow2(pe.SectionAlignment) || pe.SectionAlignment < pe.FileAlignment ||
                (pe.SectionAlignment < 4096 && pe.SectionAlignment != pe.FileAlignment) ||
                pe.SizeOfHeaders < tableEnd || pe.SizeOfHeaders > length ||
                pe.SizeOfHeaders % pe.FileAlignment != 0 || pe.SizeOfImage < pe.SizeOfHeaders ||
                pe.SizeOfImage % pe.SectionAlignment != 0 || pe.ImageBase % 65536 != 0)
                return false;

            long rawEnd = pe.SizeOfHeaders;
            long virtualEnd = pe.SizeOfHeaders;
            var hasCode = false;
            var hasEntry = dll && pe.AddressOfEntryPoint == 0;
            foreach (var section in headers.SectionHeaders)
            {
                if (section.VirtualAddress < virtualEnd || section.VirtualAddress % pe.SectionAlignment != 0 ||
                    section.VirtualSize <= 0 || section.SizeOfRawData < 0)
                    return false;
                virtualEnd = (long)section.VirtualAddress + Math.Max(section.VirtualSize, section.SizeOfRawData);
                if (virtualEnd > pe.SizeOfImage) return false;
                if (section.SizeOfRawData == 0) continue; // e.g. .bss

                // Some Flowseal .rsrc sections end before the next aligned file offset.
                if (section.PointerToRawData < rawEnd || section.PointerToRawData % pe.FileAlignment != 0)
                    return false;
                rawEnd = (long)section.PointerToRawData + section.SizeOfRawData;
                if (rawEnd > length) return false;

                if (!section.SectionCharacteristics.HasFlag(SectionCharacteristics.ContainsCode | SectionCharacteristics.MemExecute))
                    continue;
                hasCode = true;
                var entryOffset = (long)pe.AddressOfEntryPoint - section.VirtualAddress;
                if (entryOffset >= 0 && entryOffset < Math.Min(section.VirtualSize, section.SizeOfRawData))
                    hasEntry = true;
            }
            return hasCode && hasEntry && HasValidImageDirectories(input, headers, rawEnd);
        }
        catch (BadImageFormatException) { return false; }
    }

    private static bool HasValidImageDirectories(FileStream input, PEHeaders headers, long lastRawEnd)
    {
        var pe = headers.PEHeader!;
        input.Position = headers.PEHeaderStartOffset + 112; // First PE32+ data directory
        using var table = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        for (var index = 0; index < pe.NumberOfRvaAndSizes; index++)
        {
            long address = table.ReadUInt32();
            long size = table.ReadUInt32();
            if (address == 0 && size == 0) continue;
            // Slots 7 and 15 are reserved. The four native components cannot declare a CLR header (14).
            if (address == 0 || index is 7 or 14 or 15) return false;
            if (index == 4) // Certificates use an aligned file offset following the mapped image.
            {
                if (address < lastRawEnd || address % 8 != 0 || size < 8 || size % 8 != 0 ||
                    address + size > input.Length) return false;
                continue;
            }

            // GlobalPtr names a mapped address with zero size. Other directory bytes must exist on disk.
            var globalPointer = index == 8;
            if ((size == 0) != globalPointer) return false;
            var end = address + (globalPointer ? 1 : size);
            long covered = address < pe.SizeOfHeaders ? pe.SizeOfHeaders : address;
            foreach (var section in headers.SectionHeaders)
            {
                if (covered >= end || section.VirtualAddress > covered) break;
                var mappedSize = globalPointer ? section.VirtualSize : Math.Min(section.VirtualSize, section.SizeOfRawData);
                covered = Math.Max(covered, (long)section.VirtualAddress + mappedSize);
            }
            if (covered < end) return false;
        }
        return true;
    }

    private static IDisposable OpenInstallLock(string root)
    {
        try
        {
            return ZapretRuntimeDirectory.LockInstallation(root, repair: true);
        }
        catch (IOException ex) when (ZapretRuntimeDirectory.IsLockContention(ex))
        {
            throw new ZapretDownloadException(ZapretErrorCategory.Concurrent, "Could not lock the Zapret installation for update.", ex);
        }
    }

    private static void SeedUserLists(string staged, string package, ZapretEdition edition = ZapretEdition.V1)
    {
        // A published package can lose its executable and still have user settings.
        var installed = HasInstalledPackage(package, edition) || File.Exists(Path.Combine(package, "version.txt"));
        using var legacy = edition == ZapretEdition.V1 && !installed ? OpenLegacyDirectory(package) : null;
        var lists = Directory.CreateDirectory(Path.Combine(staged, "lists")).FullName;
        var oldLists = Path.Combine(package, "lists");
        foreach (var (name, fallback) in new[]
        {
            ("ipset-exclude-user.txt", "203.0.113.113/32"),
            ("list-exclude-user.txt", "domain.example.abc"),
            ("list-general-user.txt", "domain.example.abc")
        })
        {
            var source = Path.Combine(oldLists, name);
            var target = Path.Combine(lists, name);
            if (File.Exists(source)) File.Copy(source, target, overwrite: true);
            else if (ReadLegacyList(legacy, name) is { } list) File.WriteAllText(target, list);
            else if (!File.Exists(target)) File.WriteAllText(target, fallback + Environment.NewLine);
        }
        SeedIpSet(package, lists, installed, legacy);
        foreach (var name in new[] { "game_filter.enabled", "check_updates.enabled" })
        {
            var source = Path.Combine(package, "utils", name);
            var target = Path.Combine(staged, "utils", name);
            if (File.Exists(source))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, overwrite: true);
            }
            else if (installed || File.Exists(source + ZapretActions.PreinstallDisabledSuffix))
            {
                ZapretActions.SetFilterFlag(staged, target, null, edition);
            }
            else if (legacy != null)
            {
                var text = legacy.ReadText(Path.Combine("utils", name), 4096, out var missing);
                if (missing) ZapretActions.SetFilterFlag(staged, target, null, edition);
                if (text == null) continue;
                // The update flag encodes presence alone. Never carry its bytes into the package.
                var setting = name == "check_updates.enabled" ? "ENABLED" : ZapretActions.NormalizeLegacyGameFilter(text);
                if (setting == null) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, setting);
            }
        }
        if (edition == ZapretEdition.V2)
        {
            var ytSource = Path.Combine(package, "utils", "youtube_ws.enabled");
            if (File.Exists(ytSource))
            {
                var ytTarget = Path.Combine(staged, "utils", "youtube_ws.enabled");
                Directory.CreateDirectory(Path.GetDirectoryName(ytTarget)!);
                File.Copy(ytSource, ytTarget, overwrite: true);
            }
        }
    }

    internal static bool HasInstalledPackage(string package) => HasInstalledPackage(package, ZapretEdition.V1);

    internal static bool HasInstalledPackage(string package, ZapretEdition edition) =>
        File.Exists(Path.Combine(package, "bin", ZapretEditionSpec.ExecutableName(edition)));

    private static ZapretLegacyFilterDirectory? OpenLegacyDirectory(string package)
    {
        var path = Path.Combine(AppPaths.DataDir, "zapret");
        return Path.GetFullPath(path).Equals(Path.GetFullPath(package),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            ? null : ZapretLegacyFilterDirectory.Open(path);
    }

    private const int MaxLegacyListBytes = 4 * 1024 * 1024;
    private static readonly IdnMapping LegacyDomainNames = new() { UseStd3AsciiRules = true };

    private static string? ReadLegacyList(ZapretLegacyFilterDirectory? legacy, string name)
    {
        if (legacy == null) return null;
        var text = legacy.ReadText(Path.Combine("lists", name), MaxLegacyListBytes, out var missing);
        if (missing && name == "ipset-all.txt") return ""; // Any in the privacy parent
        return text == null ? null : NormalizeLegacyList(text, domains: name.StartsWith("list-", StringComparison.Ordinal));
    }

    private static void SeedIpSet(string package, string lists, bool installed, ZapretLegacyFilterDirectory? legacy)
    {
        const string name = "ipset-all.txt";
        var source = Path.Combine(package, "lists", name);
        var target = Path.Combine(lists, name);
        var backup = target + ".backup";
        var hasProtectedBackup = File.Exists(source + ".backup");
        var hasUserBackup = hasProtectedBackup;
        if (hasProtectedBackup) File.Copy(source + ".backup", backup, overwrite: true);
        else if (ReadLegacyList(legacy, name + ".backup") is { } saved &&
                 ZapretActions.ClassifyIpSet(saved) == ZapretActions.IpSetMode.Loaded)
        {
            File.WriteAllText(backup, saved);
            hasUserBackup = true;
        }

        var hasActive = File.Exists(source);
        var mode = ZapretActions.GetIpSetMode(package);
        if (installed)
        {
            if (!hasActive) File.WriteAllText(target, "");
            else File.Copy(source, target, overwrite: true);
            return;
        }

        var loadOnInstall = File.Exists(source + ZapretActions.PreinstallLoadedSuffix);
        if (hasActive && (!loadOnInstall || mode == ZapretActions.IpSetMode.Loaded))
        {
            File.Copy(source, target, overwrite: true);
            // A new Any/None choice can mask the only old copy of the loaded list.
            if (mode != ZapretActions.IpSetMode.Loaded && !hasUserBackup &&
                ReadLegacyList(legacy, name) is { } previous && ZapretActions.ClassifyIpSet(previous) == ZapretActions.IpSetMode.Loaded)
                File.WriteAllText(backup, previous);
            return;
        }

        if (loadOnInstall && hasProtectedBackup && ZapretActions.ClassifyIpSet(File.ReadAllText(backup)) == ZapretActions.IpSetMode.Loaded)
        {
            File.Copy(backup, target, overwrite: true);
            return;
        }

        var active = ReadLegacyList(legacy, name);
        if (active != null && (!loadOnInstall || ZapretActions.ClassifyIpSet(active) == ZapretActions.IpSetMode.Loaded))
            File.WriteAllText(target, active);
        else if (loadOnInstall && File.Exists(backup) && ZapretActions.ClassifyIpSet(File.ReadAllText(backup)) == ZapretActions.IpSetMode.Loaded)
            File.Copy(backup, target, overwrite: true);
        // A pending Loaded choice without saved data uses the verified package's list.
    }

    private static string? NormalizeLegacyList(string text, bool domains)
    {
        using var reader = new StringReader(text);
        var result = new StringBuilder();
        while (reader.ReadLine() is string raw)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';' or '/') continue;
            if (domains)
            {
                var host = NormalizeLegacyDomain(line);
                if (host == null) return null;
                line = host;
            }
            else if (!IsLegacyIpNetwork(line)) return null;

            if (result.Length + line.Length + 1 > MaxLegacyListBytes) return null;
            result.Append(line).Append('\n');
        }
        return result.ToString();
    }

    private static string? NormalizeLegacyDomain(string line)
    {
        var exact = line[0] == '^';
        var host = exact ? line[1..] : line;
        if (host.Length is 0 or > 254) return null;
        try
        {
            host = LegacyDomainNames.GetAscii(host);
            if (!host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') ||
                Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4)) return null;
            return exact ? "^" + host : host;
        }
        catch (ArgumentException) { return null; }
    }

    private static bool IsLegacyIpNetwork(string line)
    {
        if (line.Length > 64) return false;
        var parts = line.Split('/', 2);
        if (!parts[0].All(c => char.IsAsciiHexDigit(c) || c is '.' or ':') ||
            !IPAddress.TryParse(parts[0], out var address)) return false;
        bool ipv4 = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;
        if (ipv4 && parts[0] != address.ToString()) return false; // Exclude abbreviated and octal IPv4.
        return parts.Length == 1 || (parts[1].Length > 0 && parts[1].All(char.IsAsciiDigit) &&
            uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefix) && prefix <= (ipv4 ? 32u : 128u));
    }

    internal static void PublishVerifiedPackage(string staged, Action? afterDetach = null, ZapretManager? owner = null,
        ZapretEdition edition = ZapretEdition.V1) =>
        ZapretRuntimeDirectory.WithPackage(edition, destination =>
        {
            if (!Directory.Exists(staged)) throw new DirectoryNotFoundException(staged);
            if (edition == ZapretEdition.V1 && ZapretRuntimeDirectory.HasWinws2(Path.GetDirectoryName(destination)!))
                throw new ZapretDownloadException(ZapretErrorCategory.Blocked, Localization.Strings.ZapretWinws2PackageRetained);
            SeedUserLists(staged, destination, edition);
            if (owner?.HasDriverConflict() == true)
                throw new InvalidOperationException(Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict));
            var restore = owner?.SuspendOwnedStrategy();
            try { ReplacePackage(staged, destination, afterDetach); }
            catch (Exception publishError) when (restore != null)
            {
                try { restore(); }
                catch (Exception restartError) { throw new AggregateException(publishError, restartError); }
                throw;
            }
        });

    private static void ReplacePackage(string staged, string destination, Action? afterDetach)
    {
        var previous = destination + ".previous";
        if (Directory.Exists(previous)) Directory.Delete(previous, recursive: true);
        if (Directory.Exists(destination)) Directory.Move(destination, previous);
        try
        {
            afterDetach?.Invoke();
            Directory.Move(staged, destination);
        }
        catch
        {
            if (Directory.Exists(previous)) Directory.Move(previous, destination);
            throw;
        }
        // A running process can still have an old component open. The next update retries cleanup.
        try { if (Directory.Exists(previous)) Directory.Delete(previous, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string? ParseVersionFromServiceBat(string root)
    {
        var serviceBat = Path.Combine(root, "service.bat");
        if (!File.Exists(serviceBat)) return null;
        try
        {
            foreach (var line in File.ReadLines(serviceBat).Take(5))
            {
                var m = Regex.Match(line, @"LOCAL_VERSION=(.+?)""");
                if (m.Success) return m.Groups[1].Value.Trim();
            }
        }
        catch { }
        return null;
    }

    public static List<ZapretStrategy> ParseStrategies() => ParseStrategies(ZapretEdition.V1);

    public static List<ZapretStrategy> ParseStrategies(ZapretEdition edition)
    {
        try
        {
            if (!Directory.Exists(ZapretRuntimeDirectory.Root)) return [];
            return ZapretRuntimeDirectory.WithPackage(edition, package => ParseStrategies(package, edition));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return []; }
    }

    private static List<ZapretStrategy> ParseStrategies(string package, ZapretEdition edition)
    {
        var result = new List<ZapretStrategy>();
        if (!Directory.Exists(package)) return result;

        var binPath = "%BIN%";
        var listsPath = "%LISTS%";
        var luaPath = "%LUA%";

        var game = ZapretActions.ReadGameFilter(package);
        var youtubeWs = edition == ZapretEdition.V2
            ? ZapretActions.GetYoutubeWsMode(package)
            : ZapretActions.YoutubeWsMode.Disabled;
        foreach (var batFile in Directory.GetFiles(package, "general*.bat"))
        {
            try
            {
                var name = Path.GetFileNameWithoutExtension(batFile);
                var args = ExtractWinwsArgs(batFile, binPath, listsPath, game.Mode, game.Tcp, game.Udp, edition, luaPath, youtubeWs);
                if (!string.IsNullOrWhiteSpace(args))
                    result.Add(new ZapretStrategy(name, args, batFile));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ZapretUpdater] Failed to parse {batFile}: {ex.Message}");
            }
        }

        result.Sort((a, b) =>
        {
            int Score(string n)
            {
                if (n == "general (ALT3)") return 0;
                if (n == "general") return 1;
                var m = Regex.Match(n, @"ALT(\d+)");
                if (m.Success) return 10 + int.Parse(m.Groups[1].Value);
                if (n.Contains("SIMPLE")) return 100;
                if (n.Contains("FAKE TLS")) return 200;
                return 50;
            }
            return Score(a.Name).CompareTo(Score(b.Name));
        });

        return result;
    }

    private static string? ExtractWinwsArgs(string batPath, string binPath, string listsPath, ZapretActions.GameFilterMode game = ZapretActions.GameFilterMode.Off,
        string tcpPorts = "1024-65535", string udpPorts = "1024-65535",
        ZapretEdition edition = ZapretEdition.V1, string luaPath = "%LUA%",
        ZapretActions.YoutubeWsMode youtubeWs = ZapretActions.YoutubeWsMode.WsDisorder)
    {
        var lines = File.ReadAllLines(batPath);
        return ExtractWinwsArgsFromLines(lines, binPath, listsPath, game, tcpPorts, udpPorts, edition, luaPath, youtubeWs);
    }

    internal static string? ExtractWinwsArgsFromLines(string[] lines, string binPath, string listsPath, ZapretActions.GameFilterMode game = ZapretActions.GameFilterMode.Off,
        string tcpPorts = "1024-65535", string udpPorts = "1024-65535",
        ZapretEdition edition = ZapretEdition.V1, string luaPath = "%LUA%",
        ZapretActions.YoutubeWsMode youtubeWs = ZapretActions.YoutubeWsMode.WsDisorder)
    {
        var exeName = ZapretEditionSpec.ExecutableName(edition);
        var cmdBuilder = new System.Text.StringBuilder();
        bool inCommand = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();

            if (!inCommand)
            {
                if (line.Contains(exeName, StringComparison.OrdinalIgnoreCase))
                {
                    inCommand = true;
                    cmdBuilder.Append(line);
                    if (!line.EndsWith("^"))
                        break;
                    cmdBuilder.Length -= 1;
                }
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                if (edition == ZapretEdition.V2) continue;
                break;
            }

            cmdBuilder.Append(' ');
            if (line.EndsWith("^"))
                cmdBuilder.Append(line, 0, line.Length - 1);
            else
            {
                cmdBuilder.Append(line);
                break;
            }
        }

        if (cmdBuilder.Length == 0) return null;

        var fullCmd = cmdBuilder.ToString();

        var exeIdx = fullCmd.IndexOf(exeName + "\"", StringComparison.OrdinalIgnoreCase);
        if (exeIdx < 0)
            exeIdx = fullCmd.IndexOf(exeName, StringComparison.OrdinalIgnoreCase);
        if (exeIdx < 0) return null;

        var afterExe = fullCmd.IndexOf('"', exeIdx);
        var argsStart = afterExe >= 0 ? afterExe + 1 : exeIdx + exeName.Length;
        var args = fullCmd[argsStart..].Trim();

        if (edition == ZapretEdition.V2)
        {
            var (ytOptions, ytProfile) = ZapretActions.ResolveYoutubeWsExpansion(youtubeWs);
            args = args.Replace("%YoutubeWSOptions%", ytOptions, StringComparison.OrdinalIgnoreCase);
            args = args.Replace("%YoutubeWSProfile%", ytProfile, StringComparison.OrdinalIgnoreCase);
            args = args.Replace("%LUA%", luaPath, StringComparison.OrdinalIgnoreCase);
        }

        args = args.Replace("%BIN%", binPath, StringComparison.OrdinalIgnoreCase);
        args = args.Replace("%LISTS%", listsPath, StringComparison.OrdinalIgnoreCase);

        if (game is ZapretActions.GameFilterMode.All or ZapretActions.GameFilterMode.TcpOnly)
            args = args.Replace("%GameFilterTCP%", tcpPorts, StringComparison.OrdinalIgnoreCase);
        if (game is ZapretActions.GameFilterMode.All or ZapretActions.GameFilterMode.UdpOnly)
            args = args.Replace("%GameFilterUDP%", udpPorts, StringComparison.OrdinalIgnoreCase);
        if (game != ZapretActions.GameFilterMode.Off)
            args = args.Replace("%GameFilter%", game == ZapretActions.GameFilterMode.UdpOnly ? udpPorts : tcpPorts, StringComparison.OrdinalIgnoreCase);

        args = Regex.Replace(args, @",\s*%GameFilter\w+%", "", RegexOptions.IgnoreCase);
        args = Regex.Replace(args, @"%GameFilter\w+%\s*,?", "", RegexOptions.IgnoreCase);

        var segments = Regex.Split(args, @"\s+--new\s+");
        var validSegments = new List<string>();
        foreach (var seg in segments)
        {
            var trimmed = seg.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;

            if (Regex.IsMatch(trimmed, @"--filter-(?:tcp|udp)=(?:\s|--)", RegexOptions.IgnoreCase))
                continue;
            if (Regex.IsMatch(trimmed, @"--filter-(?:tcp|udp)=$", RegexOptions.IgnoreCase))
                continue;

            validSegments.Add(trimmed);
        }

        args = string.Join(" --new ", validSegments);

        args = Regex.Replace(args, @"\s+", " ").Trim();

        args = args.Replace("\\\\", "\\");

        return args;
    }
}

public record ZapretStrategy(string Name, string Arguments, string? BatPath = null);
