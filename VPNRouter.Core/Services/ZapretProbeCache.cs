#nullable enable

using System;
using System.IO;
using System.Text.Json;
using Serilog;

namespace VPNRouter.Core.Services;

public sealed class ZapretStrategyTestResult
{
    public int Passed { get; set; }
    public int Total { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public enum ZapretProbeAttempt
{
    None,
    Verified,
    WarmCheckFailed,
    SweepWithoutWinner,
}

public sealed class ZapretProbeCacheEntry
{
    private static readonly TimeSpan VerificationLifetime = TimeSpan.FromDays(7);

    // Strategy and target counts describe the last measured success.
    public string Strategy { get; set; } = string.Empty;
    public DateTime LastSuccessAt { get; set; } = DateTime.MinValue;
    public DateTime LastSweepAt { get; set; } = DateTime.MinValue;
    public DateTime LastAttemptAt { get; set; } = DateTime.MinValue;
    public ZapretProbeAttempt LastAttempt { get; set; }
    public int SuccessRunCount { get; set; }
    public int LastFailureCount { get; set; }

    public int TargetsPassed { get; set; }
    public int TargetsTotal { get; set; }

    public Dictionary<string, ZapretStrategyTestResult> PerStrategyResults { get; set; }
        = new Dictionary<string, ZapretStrategyTestResult>(StringComparer.Ordinal);

    public int SchemaVersion { get; set; } = 3;

    public bool IsRecentAndReliable() =>
        HasVerifiedScore()
        && LastFailureCount < 3
        && LastAttempt != ZapretProbeAttempt.SweepWithoutWinner
        && !IsStale();

    public bool IsStale() =>
        HasVerifiedScore() && DateTime.UtcNow - LastSuccessAt >= VerificationLifetime;

    public bool HasTargetScore() => TargetsTotal > 0;

    public bool HasVerifiedScore() =>
        !string.IsNullOrWhiteSpace(Strategy)
        && LastSuccessAt != DateTime.MinValue
        && SuccessRunCount > 0
        && ZapretAutoStrategy.IsUsable(TargetsPassed, TargetsTotal);
}

public static class ZapretProbeCache
{
    private const int CurrentSchema = 4;
    private static readonly JsonSerializerOptions WriteIndentedOptions = new() { WriteIndented = true };
    private static readonly object CacheGate = new();
    private static readonly Dictionary<ZapretEdition, CachedEntry> ReadCache = new();

    private sealed record CachedEntry(string Path, long LastWriteTicks, long Length, ZapretProbeCacheEntry Entry);

    private static string GetCachePath(ZapretEdition edition) =>
        Path.Combine(AppPaths.CacheDir, ZapretEditionSpec.ProbeCacheFileName(edition));

    private static ZapretProbeCacheEntry CloneEntry(ZapretProbeCacheEntry source)
    {
        var copy = new ZapretProbeCacheEntry
        {
            Strategy = source.Strategy,
            LastSuccessAt = source.LastSuccessAt,
            LastSweepAt = source.LastSweepAt,
            LastAttemptAt = source.LastAttemptAt,
            LastAttempt = source.LastAttempt,
            SuccessRunCount = source.SuccessRunCount,
            LastFailureCount = source.LastFailureCount,
            TargetsPassed = source.TargetsPassed,
            TargetsTotal = source.TargetsTotal,
            SchemaVersion = source.SchemaVersion,
            PerStrategyResults = new Dictionary<string, ZapretStrategyTestResult>(
                source.PerStrategyResults?.Count ?? 0, StringComparer.Ordinal),
        };
        if (source.PerStrategyResults != null)
        {
            foreach (var kv in source.PerStrategyResults)
            {
                copy.PerStrategyResults[kv.Key] = new ZapretStrategyTestResult
                {
                    Passed = kv.Value.Passed,
                    Total = kv.Value.Total,
                    At = kv.Value.At,
                };
            }
        }
        return copy;
    }

    public static ZapretProbeCacheEntry? TryLoad(ILogger? logger = null, ZapretEdition edition = ZapretEdition.V1)
    {
        var cachePath = GetCachePath(edition);
        try
        {
            var info = new FileInfo(cachePath);
            if (!info.Exists)
            {
                lock (CacheGate) ReadCache.Remove(edition);
                logger?.Debug("[ZapretProbeCache] No cache at {Path}", cachePath);
                return null;
            }
            var ticks = info.LastWriteTimeUtc.Ticks;
            var length = info.Length;
            lock (CacheGate)
            {
                if (ReadCache.TryGetValue(edition, out var cached)
                    && string.Equals(cached.Path, cachePath, StringComparison.OrdinalIgnoreCase)
                    && cached.LastWriteTicks == ticks
                    && cached.Length == length)
                {
                    return CloneEntry(cached.Entry);
                }
            }

            string json;
            try { json = File.ReadAllText(cachePath); }
            catch (Exception ioEx)
            {
                logger?.Warning(ioEx,
                    "[ZapretProbeCache] IO error reading cache at {Path} (will redo sweep)",
                    cachePath);
                return null;
            }

            ZapretProbeCacheEntry? entry;
            try
            {
                entry = JsonSerializer.Deserialize<ZapretProbeCacheEntry>(json);
            }
            catch (JsonException jsonEx)
            {
                lock (CacheGate) ReadCache.Remove(edition);
                var preview = json.Length > 100 ? json.Substring(0, 100) + "…" : json;
                logger?.Warning(jsonEx,
                    "[ZapretProbeCache] CORRUPTED JSON at {Path}: {Preview}",
                    cachePath, preview);
                return null;
            }

            if (entry == null)
            {
                lock (CacheGate) ReadCache.Remove(edition);
                return null;
            }

            entry.PerStrategyResults ??= new(StringComparer.Ordinal);
            if (entry.SchemaVersion < CurrentSchema)
                RestoreLegacyAttempt(entry);
            if (string.IsNullOrWhiteSpace(entry.Strategy) && entry.LastAttempt != ZapretProbeAttempt.SweepWithoutWinner)
            {
                lock (CacheGate) ReadCache.Remove(edition);
                logger?.Debug("[ZapretProbeCache] Cache deserialized to null/empty");
                return null;
            }
            lock (CacheGate)
            {
                ReadCache[edition] = new CachedEntry(cachePath, ticks, length, CloneEntry(entry));
            }
            return entry;
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ZapretProbeCache] Unexpected load failure (will redo sweep)");
            return null;
        }
    }

    private static void RestoreLegacyAttempt(ZapretProbeCacheEntry entry)
    {
        // Older writes used LastSweepAt for warm attempts and unmeasured manual starts.
        entry.LastAttemptAt = entry.LastSweepAt;
        entry.LastSweepAt = DateTime.MinValue;

        if (entry.SchemaVersion == 3 && entry.PerStrategyResults is { Count: > 0 })
        {
            entry.LastSweepAt = entry.LastFailureCount > 0
                ? entry.PerStrategyResults.Values.Max(result => result.At)
                : entry.LastAttemptAt;
            if (!entry.HasTargetScore())
            {
                entry.LastAttempt = ZapretProbeAttempt.SweepWithoutWinner;
                return;
            }
        }

        if (entry.HasVerifiedScore())
        {
            entry.LastAttempt = entry.LastFailureCount > 0
                ? ZapretProbeAttempt.WarmCheckFailed
                : ZapretProbeAttempt.Verified;
        }
    }

    public static void RecordSuccess(
        string strategy,
        int targetsPassed,
        int targetsTotal,
        ILogger? logger = null,
        ZapretEdition edition = ZapretEdition.V1)
    {
        if (string.IsNullOrWhiteSpace(strategy) || !ZapretAutoStrategy.IsUsable(targetsPassed, targetsTotal)) return;
        try
        {
            Directory.CreateDirectory(AppPaths.CacheDir);
            var entry = TryLoad(logger, edition) ?? new ZapretProbeCacheEntry();
            SetSuccess(entry, strategy, targetsPassed, targetsTotal, DateTime.UtcNow);
            WriteAtomic(entry, edition);
            logger?.Information(
                "[ZapretProbeCache] Recorded success ({Edition}): {Strategy} (run #{N}, score {P}/{T})",
                edition, strategy, entry.SuccessRunCount, targetsPassed, targetsTotal);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ZapretProbeCache] RecordSuccess failed");
        }
    }

    public static void RecordSweepResults(
        string? winner,
        IReadOnlyDictionary<string, ZapretStrategyTestResult> perStrategyResults,
        ILogger? logger = null,
        ZapretEdition edition = ZapretEdition.V1)
    {
        if (perStrategyResults.Count == 0) return;
        try
        {
            Directory.CreateDirectory(AppPaths.CacheDir);
            var entry = TryLoad(logger, edition) ?? new ZapretProbeCacheEntry();
            var now = DateTime.UtcNow;
            entry.LastSweepAt = now;
            if (!string.IsNullOrWhiteSpace(winner) && perStrategyResults.TryGetValue(winner, out var score)
                && ZapretAutoStrategy.IsUsable(score.Passed, score.Total))
            {
                SetSuccess(entry, winner, score.Passed, score.Total, now);
            }
            else
            {
                entry.LastAttemptAt = now;
                entry.LastAttempt = ZapretProbeAttempt.SweepWithoutWinner;
                entry.PerStrategyResults.Clear();
            }

            foreach (var result in perStrategyResults)
                entry.PerStrategyResults[result.Key] = result.Value;
            WriteAtomic(entry, edition);
            logger?.Information(
                "[ZapretProbeCache] Recorded sweep results ({Edition}): {Outcome}, {Count} strategies",
                edition, entry.LastAttempt, perStrategyResults.Count);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ZapretProbeCache] RecordSweepResults failed");
        }
    }

    private static void SetSuccess(ZapretProbeCacheEntry entry, string strategy, int passed, int total, DateTime now)
    {
        entry.SuccessRunCount = entry.HasVerifiedScore() && string.Equals(entry.Strategy, strategy, StringComparison.Ordinal)
            ? entry.SuccessRunCount + 1
            : 1;
        entry.Strategy = strategy;
        entry.LastSuccessAt = entry.LastAttemptAt = now;
        entry.LastAttempt = ZapretProbeAttempt.Verified;
        entry.LastFailureCount = 0;
        entry.TargetsPassed = passed;
        entry.TargetsTotal = total;
    }

    public static void RecordFailure(string strategy, ILogger? logger = null, ZapretEdition edition = ZapretEdition.V1)
    {
        if (string.IsNullOrWhiteSpace(strategy)) return;
        try
        {
            var existing = TryLoad(logger, edition);
            if (existing == null || !existing.HasVerifiedScore()
                || !string.Equals(existing.Strategy, strategy, StringComparison.Ordinal))
            {
                return;
            }
            existing.LastFailureCount += 1;
            existing.LastAttemptAt = DateTime.UtcNow;
            existing.LastAttempt = ZapretProbeAttempt.WarmCheckFailed;
            WriteAtomic(existing, edition);
            logger?.Information(
                "[ZapretProbeCache] Recorded failure ({Edition}): {Strategy} (consecutive fails {N})",
                edition, strategy, existing.LastFailureCount);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ZapretProbeCache] RecordFailure failed");
        }
    }

    public static void Clear(ILogger? logger = null, ZapretEdition edition = ZapretEdition.V1)
    {
        var cachePath = GetCachePath(edition);
        lock (CacheGate) ReadCache.Remove(edition);
        try
        {
            if (File.Exists(cachePath))
            {
                File.Delete(cachePath);
                logger?.Information("[ZapretProbeCache] Cache cleared ({Edition})", edition);
            }
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ZapretProbeCache] Clear failed");
        }
    }

    private static void WriteAtomic(ZapretProbeCacheEntry entry, ZapretEdition edition)
    {
        var cachePath = GetCachePath(edition);
        entry.SchemaVersion = CurrentSchema;
        var tmp = cachePath + ".tmp";
        var json = JsonSerializer.Serialize(entry, WriteIndentedOptions);
        File.WriteAllText(tmp, json);
        File.Move(tmp, cachePath, overwrite: true);
        var info = new FileInfo(cachePath);
        if (info.Exists)
        {
            lock (CacheGate)
            {
                ReadCache[edition] = new CachedEntry(
                    cachePath, info.LastWriteTimeUtc.Ticks, info.Length, CloneEntry(entry));
            }
        }
    }
}
