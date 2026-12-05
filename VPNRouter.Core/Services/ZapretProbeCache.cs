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
    private static string CachePath => Path.Combine(AppPaths.CacheDir, "zapret_probe.json");

    public static ZapretProbeCacheEntry? TryLoad(ILogger? logger = null)
    {
        try
        {
            if (!File.Exists(CachePath))
            {
                logger?.Debug("[ZapretProbeCache] No cache at {Path}", CachePath);
                return null;
            }
            string json;
            try { json = File.ReadAllText(CachePath); }
            catch (Exception ioEx)
            {
                logger?.Warning(ioEx,
                    "[ZapretProbeCache] IO error reading cache at {Path} (will redo sweep)",
                    CachePath);
                return null;
            }

            ZapretProbeCacheEntry? entry;
            try
            {
                entry = JsonSerializer.Deserialize<ZapretProbeCacheEntry>(json);
            }
            catch (JsonException jsonEx)
            {
                var preview = json.Length > 100 ? json.Substring(0, 100) + "…" : json;
                logger?.Warning(jsonEx,
                    "[ZapretProbeCache] CORRUPTED JSON at {Path}: {Preview}",
                    CachePath, preview);
                return null;
            }

            if (entry == null)
                return null;

            entry.PerStrategyResults ??= new(StringComparer.Ordinal);
            if (entry.SchemaVersion < CurrentSchema)
                RestoreLegacyAttempt(entry);
            if (string.IsNullOrWhiteSpace(entry.Strategy) && entry.LastAttempt != ZapretProbeAttempt.SweepWithoutWinner)
            {
                logger?.Debug("[ZapretProbeCache] Cache deserialized to null/empty");
                return null;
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
        ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(strategy) || !ZapretAutoStrategy.IsUsable(targetsPassed, targetsTotal)) return;
        try
        {
            Directory.CreateDirectory(AppPaths.CacheDir);
            var entry = TryLoad(logger) ?? new ZapretProbeCacheEntry();
            SetSuccess(entry, strategy, targetsPassed, targetsTotal, DateTime.UtcNow);
            WriteAtomic(entry);
            logger?.Information(
                "[ZapretProbeCache] Recorded success: {Strategy} (run #{N}, score {P}/{T})",
                strategy, entry.SuccessRunCount, targetsPassed, targetsTotal);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ZapretProbeCache] RecordSuccess failed");
        }
    }

    public static void RecordSweepResults(
        string? winner,
        IReadOnlyDictionary<string, ZapretStrategyTestResult> perStrategyResults,
        ILogger? logger = null)
    {
        if (perStrategyResults.Count == 0) return;
        try
        {
            Directory.CreateDirectory(AppPaths.CacheDir);
            var entry = TryLoad(logger) ?? new ZapretProbeCacheEntry();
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
            WriteAtomic(entry);
            logger?.Information(
                "[ZapretProbeCache] Recorded sweep results: {Outcome}, {Count} strategies",
                entry.LastAttempt, perStrategyResults.Count);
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

    public static void RecordFailure(string strategy, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(strategy)) return;
        try
        {
            var existing = TryLoad(logger);
            if (existing == null || !existing.HasVerifiedScore()
                || !string.Equals(existing.Strategy, strategy, StringComparison.Ordinal))
            {
                return;
            }
            existing.LastFailureCount += 1;
            existing.LastAttemptAt = DateTime.UtcNow;
            existing.LastAttempt = ZapretProbeAttempt.WarmCheckFailed;
            WriteAtomic(existing);
            logger?.Information(
                "[ZapretProbeCache] Recorded failure: {Strategy} (consecutive fails {N})",
                strategy, existing.LastFailureCount);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ZapretProbeCache] RecordFailure failed");
        }
    }

    public static void Clear(ILogger? logger = null)
    {
        try
        {
            if (File.Exists(CachePath))
            {
                File.Delete(CachePath);
                logger?.Information("[ZapretProbeCache] Cache cleared");
            }
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ZapretProbeCache] Clear failed");
        }
    }

    private static void WriteAtomic(ZapretProbeCacheEntry entry)
    {
        entry.SchemaVersion = CurrentSchema;
        var tmp = CachePath + ".tmp";
        var json = JsonSerializer.Serialize(entry,
            new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(tmp, json);
        File.Move(tmp, CachePath, overwrite: true);
    }
}
