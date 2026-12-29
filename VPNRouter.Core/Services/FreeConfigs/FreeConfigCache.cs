using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;
using VPNRouter.Core.Json;

namespace VPNRouter.Core.Services.FreeConfigs;

public sealed class FreeConfigCache
{
    public const int CurrentSchemaVersion = 2;
    private const int MinimumReadableSchemaVersion = 1;
    private static readonly AppJsonContext CompactJson = new(
        new JsonSerializerOptions(AppJsonContext.Default.Options) { WriteIndented = false });

    private readonly string _path;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public FreeConfigCache(ILogger logger)
        : this(logger, Path.Combine(AppPaths.CacheDir, "free_configs.json"))
    {
    }

    public FreeConfigCache(ILogger logger, string filePath)
    {
        _logger = logger;
        _path = filePath;
    }

    public string FilePath => _path;

    public sealed class CacheFile
    {
        [JsonRequired, JsonPropertyName("schema_version")]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public DateTime LastAggregatedAt { get; set; } = DateTime.MinValue;
        public List<FreeConfigEntry> Configs { get; set; } = new();
    }

    public CacheFile Load() => ReadCache().Value ?? new CacheFile();

    internal CacheLoadResult<CacheFile> ReadCache()
    {
        _ioLock.Wait();
        try
        {
            // The required schema field lets valid caches take a single UTF-8 pass.
            // Keep the existing recovery path for legacy encodings and bad data.
            try
            {
                using var stream = File.OpenRead(_path);
                var file = JsonSerializer.Deserialize(stream, AppJsonContext.Default.CacheFile);
                if (file?.Configs != null && file.SchemaVersion >= MinimumReadableSchemaVersion)
                {
                    NormalizeCachedResults(file);
                    return new(file, RecoveryReason.Success);
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new(null, RecoveryReason.NotFound);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Warning("FreeConfigCache: read failed: {Type}", ex.GetType().Name);
                return new(null, RecoveryReason.IoError);
            }
            catch (JsonException ex)
            {
                _logger.Warning("FreeConfigCache: stream load failed, falling back to recovery: {Type}", ex.GetType().Name);
            }
            return LoadWithRecovery();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<CacheFile> LoadAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path))
                return new CacheFile();

            try
            {
                await using var stream = new FileStream(
                    _path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    bufferSize: 8192,
                    useAsync: true);

                var file = await JsonSerializer.DeserializeAsync(
                    stream,
                    AppJsonContext.Default.CacheFile,
                    ct).ConfigureAwait(false);

                if (file?.Configs != null && file.SchemaVersion >= MinimumReadableSchemaVersion)
                {
                    NormalizeCachedResults(file);
                    return file;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.Warning("FreeConfigCache: async stream load failed, falling back to recovery: {err}", ex.Message);
            }

            ct.ThrowIfCancellationRequested();
            return LoadWithRecovery().Value ?? new CacheFile();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private CacheLoadResult<CacheFile> LoadWithRecovery()
    {
        var result = CacheRecovery.LoadOrRecover<CacheFile>(
            _path,
            MinimumReadableSchemaVersion,
            json => JsonSerializer.Deserialize(json, AppJsonContext.Default.CacheFile),
            cf => cf.Configs is not null,
            _logger);

        if (result.Loaded) NormalizeCachedResults(result.Value!);
        return result;
    }

    private static void NormalizeCachedResults(CacheFile file)
    {
        // A null array item must not prevent the rest of a saved list from loading.
        file.Configs.RemoveAll(static item => item is null);
        const int ImplausibleThresholdMs = 5;
        foreach (var entry in file.Configs)
        {
            // Version 1 could copy a verdict between different URIs sharing a pool ID.
            if (file.SchemaVersion == 1 && (entry.Status == FreeConfigStatus.Verified || entry.LastDeepVerifyAt.HasValue))
            {
                entry.RequiresSavedRecheck = entry.Status == FreeConfigStatus.Verified &&
                    !string.IsNullOrWhiteSpace(entry.RawUri) && FreeConfigTester.AllowDirectEndpoint(entry);
                entry.Status = FreeConfigStatus.Unknown;
                // Keep the original saved-list retention date across failed or cancelled rechecks.
                if (!entry.RequiresSavedRecheck) entry.LastTestedAt = null;
                entry.LastDeepVerifyAt = null;
                entry.LastVerifyFailedAt = null;
                entry.LatencyMs = 0;
                entry.MeasuredBandwidthMbps = null;
                entry.BandwidthTestedAt = null;
                entry.LastError = null;
            }
            if (entry.Status == FreeConfigStatus.Verified)
            {
                if (FreeConfigFreshness.HasFailedLastCheck(entry))
                    entry.Status = FreeConfigStatus.Unknown;
                else if (FreeConfigTester.AllowDirectEndpoint(entry))
                    entry.RequiresSavedRecheck = false;
            }
            if (entry.LatencyMs > 0 && entry.LatencyMs < ImplausibleThresholdMs)
            {
                entry.LatencyMs = 0;
            }
        }
    }

    public void Save(CacheFile file) => TrySave(file);

    internal bool TrySave(CacheFile file)
    {
        _ioLock.Wait();
        string? pending = null;
        try
        {
            file.SchemaVersion = CurrentSchemaVersion;
            EnsureCacheDir();
            var tmp = $"{_path}.tmp.{Guid.NewGuid():N}";
            using (var stream = new FileStream(
                tmp,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 8192))
            {
                pending = tmp;
                JsonSerializer.Serialize(stream, file, CompactJson.CacheFile);
            }
            File.Move(tmp, _path, overwrite: true);
            pending = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warning("FreeConfigCache: save failed: {err}", ex.Message);
            return false;
        }
        finally
        {
            try
            {
                if (pending != null) File.Delete(pending);
            }
            catch (Exception ex)
            {
                _logger.Warning("FreeConfigCache: temporary file cleanup failed: {Type}", ex.GetType().Name);
            }
            finally { _ioLock.Release(); }
        }
    }

    private void EnsureCacheDir()
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }
}
