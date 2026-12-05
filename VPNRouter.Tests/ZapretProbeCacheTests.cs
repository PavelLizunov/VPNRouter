#nullable enable

using System;
using System.IO;
using VPNRouter.Core;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class ZapretProbeCacheTests : IDisposable
{
    private readonly string _tempDataDir;
    private readonly string _originalDataDir;

    public ZapretProbeCacheTests()
    {
        _originalDataDir = AppPaths.DataDir;
        _tempDataDir = Path.Combine(Path.GetTempPath(),
            $"vpnrouter-cache-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDataDir);
        AppPaths.OverrideDataDir(_tempDataDir);
    }

    public void Dispose()
    {
        AppPaths.OverrideDataDir(_originalDataDir);
        try { Directory.Delete(_tempDataDir, recursive: true); }
        catch { }
    }

    [Fact]
    public void TryLoad_NoCacheFile_ReturnsNull()
    {
        Assert.Null(ZapretProbeCache.TryLoad());
    }

    [Fact]
    public void TryLoad_CorruptJson_ReturnsNullGracefully()
    {
        Directory.CreateDirectory(AppPaths.CacheDir);
        File.WriteAllText(
            Path.Combine(AppPaths.CacheDir, "zapret_probe.json"),
            "{not valid json...");
        Assert.Null(ZapretProbeCache.TryLoad());
    }

    [Fact]
    public void TryLoad_EmptyStrategy_ReturnsNull()
    {
        Directory.CreateDirectory(AppPaths.CacheDir);
        File.WriteAllText(
            Path.Combine(AppPaths.CacheDir, "zapret_probe.json"),
            "{\"Strategy\":\"\",\"SuccessRunCount\":5,\"LastSweepAt\":\"2026-05-25T00:00:00Z\"}");
        Assert.Null(ZapretProbeCache.TryLoad());
    }

    [Fact]
    public void RecordSuccess_FreshEntry_PersistsWithCountOne()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        var loaded = ZapretProbeCache.TryLoad();
        Assert.NotNull(loaded);
        Assert.Equal("general (ALT3)", loaded!.Strategy);
        Assert.Equal(1, loaded.SuccessRunCount);
        Assert.Equal(0, loaded.LastFailureCount);
    }

    [Fact]
    public void RecordSuccess_SameStrategyTwice_BumpsCount()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        var loaded = ZapretProbeCache.TryLoad();
        Assert.Equal(2, loaded!.SuccessRunCount);
        Assert.Equal(0, loaded.LastFailureCount);
    }

    [Fact]
    public void RecordSuccess_DifferentStrategy_ResetsCount()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        ZapretProbeCache.RecordSuccess("general (FAKE TLS AUTO)", 4, 5);
        var loaded = ZapretProbeCache.TryLoad();
        Assert.Equal("general (FAKE TLS AUTO)", loaded!.Strategy);
        Assert.Equal(1, loaded.SuccessRunCount);
    }

    [Fact]
    public void RecordSuccess_AfterFailure_ResetsFailureCount()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        ZapretProbeCache.RecordFailure("general (ALT3)");
        ZapretProbeCache.RecordFailure("general (ALT3)");
        var beforeRecover = ZapretProbeCache.TryLoad();
        Assert.Equal(2, beforeRecover!.LastFailureCount);

        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        var loaded = ZapretProbeCache.TryLoad();
        Assert.Equal(0, loaded!.LastFailureCount);
        Assert.Equal(2, loaded.SuccessRunCount);
    }

    [Fact]
    public void RecordSuccess_EmptyStrategy_NoOp()
    {
        ZapretProbeCache.RecordSuccess("", 4, 5);
        Assert.Null(ZapretProbeCache.TryLoad());
    }

    [Fact]
    public void RecordFailure_NoCache_NoOp()
    {
        ZapretProbeCache.RecordFailure("general (ALT3)");
        Assert.Null(ZapretProbeCache.TryLoad());
    }

    [Fact]
    public void RecordFailure_DifferentStrategy_NoOp()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        ZapretProbeCache.RecordFailure("general (FAKE TLS AUTO)");
        var loaded = ZapretProbeCache.TryLoad();
        Assert.Equal("general (ALT3)", loaded!.Strategy);
        Assert.Equal(0, loaded.LastFailureCount);
    }

    [Fact]
    public void RecordFailure_SameStrategy_BumpsFailureCount()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        ZapretProbeCache.RecordFailure("general (ALT3)");
        var loaded = ZapretProbeCache.TryLoad();
        Assert.Equal(1, loaded!.LastFailureCount);
    }

    [Fact]
    public void IsRecentAndReliable_FreshSuccess_True()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "general (ALT3)",
            SuccessRunCount = 1,
            LastFailureCount = 0,
            LastSuccessAt = DateTime.UtcNow.AddMinutes(-5),
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.True(entry.IsRecentAndReliable());
    }

    [Fact]
    public void IsRecentAndReliable_OlderThanSevenDays_False()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "general (ALT3)",
            SuccessRunCount = 5,
            LastFailureCount = 0,
            LastSuccessAt = DateTime.UtcNow.AddDays(-8),
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.False(entry.IsRecentAndReliable());
    }

    [Fact]
    public void IsRecentAndReliable_ZeroSuccess_False()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "general (ALT3)",
            SuccessRunCount = 0,
            LastFailureCount = 0,
            LastSuccessAt = DateTime.UtcNow,
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.False(entry.IsRecentAndReliable());
    }

    [Fact]
    public void IsRecentAndReliable_ThreeConsecutiveFails_False()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "general (ALT3)",
            SuccessRunCount = 5,
            LastFailureCount = 3,
            LastSuccessAt = DateTime.UtcNow,
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.False(entry.IsRecentAndReliable());
    }

    [Fact]
    public void IsRecentAndReliable_TwoConsecutiveFails_True()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "general (ALT3)",
            SuccessRunCount = 5,
            LastFailureCount = 2,
            LastSuccessAt = DateTime.UtcNow,
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.True(entry.IsRecentAndReliable());
    }

    [Fact]
    public void IsRecentAndReliable_EmptyStrategy_False()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "",
            SuccessRunCount = 5,
            LastFailureCount = 0,
            LastSuccessAt = DateTime.UtcNow,
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.False(entry.IsRecentAndReliable());
    }

    [Fact]
    public void Clear_RemovesCacheFile()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
        Assert.NotNull(ZapretProbeCache.TryLoad());
        ZapretProbeCache.Clear();
        Assert.Null(ZapretProbeCache.TryLoad());
    }

    [Fact]
    public void RecordSuccess_WithScore_PersistsTargetsFields()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", targetsPassed: 4, targetsTotal: 5);
        var loaded = ZapretProbeCache.TryLoad();
        Assert.NotNull(loaded);
        Assert.Equal(4, loaded!.TargetsPassed);
        Assert.Equal(5, loaded.TargetsTotal);
        Assert.Equal(4, loaded.SchemaVersion);
        Assert.True(loaded.HasTargetScore());
    }

    [Fact]
    public void RecordSuccess_UnmeasuredStart_DoesNotCreateVerification()
    {
        ZapretProbeCache.RecordSuccess("general (ALT3)", 0, 0);
        Assert.Null(ZapretProbeCache.TryLoad());
    }

    [Fact]
    public void IsStale_OlderThanSevenDays_True()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "general (ALT3)",
            LastSuccessAt = DateTime.UtcNow.AddDays(-8),
            SuccessRunCount = 1,
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.True(entry.IsStale());
    }

    [Fact]
    public void IsStale_FreshEntry_False()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "general (ALT3)",
            LastSuccessAt = DateTime.UtcNow.AddMinutes(-30),
            SuccessRunCount = 1,
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.False(entry.IsStale());
    }

    [Fact]
    public void IsStale_EmptyStrategy_False()
    {
        var entry = new ZapretProbeCacheEntry
        {
            Strategy = "",
            LastSuccessAt = DateTime.UtcNow.AddDays(-30),
            SuccessRunCount = 1,
            TargetsPassed = 4,
            TargetsTotal = 5,
        };
        Assert.False(entry.IsStale());
    }

    [Fact]
    public void HasTargetScore_TotalZero_False()
    {
        var entry = new ZapretProbeCacheEntry { TargetsPassed = 0, TargetsTotal = 0 };
        Assert.False(entry.HasTargetScore());
    }

    [Fact]
    public void HasTargetScore_AllTargetsFailed_StillTrue()
    {
        var entry = new ZapretProbeCacheEntry { TargetsPassed = 0, TargetsTotal = 5 };
        Assert.True(entry.HasTargetScore());
    }

    [Fact]
    public void TryLoad_LegacyV1Json_DeserializesWithZeroTargets()
    {
        Directory.CreateDirectory(AppPaths.CacheDir);
        var legacyJson = @"{
            ""Strategy"":""general (ALT3)"",
            ""LastSuccessAt"":""2026-05-20T12:00:00Z"",
            ""LastSweepAt"":""2026-05-20T12:00:00Z"",
            ""SuccessRunCount"":3,
            ""LastFailureCount"":0,
            ""SchemaVersion"":1
        }";
        File.WriteAllText(Path.Combine(AppPaths.CacheDir, "zapret_probe.json"), legacyJson);
        var loaded = ZapretProbeCache.TryLoad();
        Assert.NotNull(loaded);
        Assert.Equal("general (ALT3)", loaded!.Strategy);
        Assert.Equal(0, loaded.TargetsPassed);
        Assert.Equal(0, loaded.TargetsTotal);
        Assert.False(loaded.HasTargetScore());
        Assert.False(loaded.IsRecentAndReliable());
        Assert.Equal(ZapretProbeAttempt.None, loaded.LastAttempt);
    }

    [Fact]
    public void TryLoad_LegacyFailedWarmCheck_UsesLastSuccessForVerificationAge()
    {
        Directory.CreateDirectory(AppPaths.CacheDir);
        var verifiedAt = DateTime.UtcNow.AddDays(-8);
        var attemptedAt = DateTime.UtcNow;
        File.WriteAllText(Path.Combine(AppPaths.CacheDir, "zapret_probe.json"), $$"""
            {
              "Strategy": "general",
              "LastSuccessAt": "{{verifiedAt:O}}",
              "LastSweepAt": "{{attemptedAt:O}}",
              "SuccessRunCount": 2,
              "LastFailureCount": 1,
              "TargetsPassed": 8,
              "TargetsTotal": 8,
              "SchemaVersion": 2
            }
            """);

        var entry = Assert.IsType<ZapretProbeCacheEntry>(ZapretProbeCache.TryLoad());
        Assert.Equal(ZapretProbeAttempt.WarmCheckFailed, entry.LastAttempt);
        Assert.Equal(verifiedAt, entry.LastSuccessAt);
        Assert.Equal(attemptedAt, entry.LastAttemptAt);
        Assert.True(entry.IsStale());
        Assert.False(entry.IsRecentAndReliable());
    }

    [Fact]
    public void RecordWarmCheck_PreservesSweepEvidenceAndFailedCheckDoesNotRefreshScore()
    {
        ZapretProbeCache.RecordSweepResults("general", new Dictionary<string, ZapretStrategyTestResult>
        {
            ["general"] = new() { Passed = 8, Total = 8 },
            ["general (ALT)"] = new() { Passed = 0, Total = 8 },
        });
        var sweep = ZapretProbeCache.TryLoad()!;
        ZapretProbeCache.RecordSuccess("general", 3, 8);
        var success = ZapretProbeCache.TryLoad()!;
        ZapretProbeCache.RecordFailure("general");
        var failure = ZapretProbeCache.TryLoad()!;

        Assert.Equal(sweep.LastSweepAt, success.LastSweepAt);
        Assert.Equal(ZapretProbeAttempt.Verified, success.LastAttempt);
        Assert.Equal(success.LastSuccessAt, failure.LastSuccessAt);
        Assert.Equal(sweep.LastSweepAt, failure.LastSweepAt);
        Assert.Equal((3, 8), (failure.TargetsPassed, failure.TargetsTotal));
        Assert.Equal(8, failure.PerStrategyResults["general"].Passed);
        Assert.Equal(0, failure.PerStrategyResults["general (ALT)"].Passed);
        Assert.Equal(ZapretProbeAttempt.WarmCheckFailed, failure.LastAttempt);
        Assert.True(failure.LastAttemptAt >= failure.LastSuccessAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecordSweepWithoutWinner_PublishesResultsAndDisqualifiesHistoricalWinner(bool hasPreviousWinner)
    {
        if (hasPreviousWinner) ZapretProbeCache.RecordSuccess("general", 8, 8);
        var before = ZapretProbeCache.TryLoad();
        ZapretProbeCache.RecordSweepResults(null, new Dictionary<string, ZapretStrategyTestResult>
        {
            ["general"] = new() { Passed = 0, Total = 8 },
            ["general (ALT)"] = new() { Passed = 2, Total = 8 },
        });

        var entry = Assert.IsType<ZapretProbeCacheEntry>(ZapretProbeCache.TryLoad());
        Assert.Equal(ZapretProbeAttempt.SweepWithoutWinner, entry.LastAttempt);
        Assert.Equal(entry.LastSweepAt, entry.LastAttemptAt);
        Assert.Equal(before?.LastSuccessAt ?? DateTime.MinValue, entry.LastSuccessAt);
        Assert.Equal(before?.TargetsPassed ?? 0, entry.TargetsPassed);
        Assert.Equal(0, entry.PerStrategyResults["general"].Passed);
        Assert.Equal(2, entry.PerStrategyResults["general (ALT)"].Passed);
        Assert.False(entry.IsRecentAndReliable());
    }
}
