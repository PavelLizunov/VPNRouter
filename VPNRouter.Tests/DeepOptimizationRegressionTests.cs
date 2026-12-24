#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using VPNRouter.App;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class DeepOptimizationRegressionTests
{
    [Fact]
    public void ServerHealthStore_BeginBatch_CoalescesBulkWritesToSingleFlush()
    {
        var prevDir = AppPaths.DataDir;
        var tempDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-opt-shs-{Guid.NewGuid():N}");
        AppPaths.OverrideDataDir(tempDir);
        ServerHealthStore.ResetForTests();
        try
        {
            var storeFile = Path.Combine(AppPaths.CacheDir, "server_health.json");
            var e1 = new VlessServerEntry { Name = "S1", Server = "198.51.100.1", Port = 443, Protocol = "vless" };
            var e2 = new VlessServerEntry { Name = "S2", Server = "198.51.100.2", Port = 443, Protocol = "vless" };

            using (ServerHealthStore.BeginBatch())
            {
                ServerHealthStore.Record(e1, ServerHealthVerdict.Healthy);
                using (ServerHealthStore.BeginBatch())
                {
                    ServerHealthStore.Record(e2, ServerHealthVerdict.ProtocolHandshakeBlockedLikely);
                }

                // Inner batch dispose must not flush before the outer batch finishes.
                Assert.False(File.Exists(storeFile));
                Assert.Equal(ServerHealthVerdict.Healthy, ServerHealthStore.GetFresh(e1));
                Assert.Equal(ServerHealthVerdict.ProtocolHandshakeBlockedLikely, ServerHealthStore.GetFresh(e2));
            }

            Assert.True(File.Exists(storeFile));
            Assert.Empty(Directory.GetFiles(AppPaths.CacheDir, "*.tmp"));

            ServerHealthStore.ResetForTests();
            Assert.Equal(ServerHealthVerdict.Healthy, ServerHealthStore.GetFresh(e1));
            Assert.Equal(ServerHealthVerdict.ProtocolHandshakeBlockedLikely, ServerHealthStore.GetFresh(e2));
        }
        finally
        {
            ServerHealthStore.ResetForTests();
            AppPaths.OverrideDataDir(prevDir);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ZapretProbeCache_StatValidatedCache_IsolatesCallersAndInvalidates()
    {
        var prevDir = AppPaths.DataDir;
        var tempDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-opt-zpc-{Guid.NewGuid():N}");
        AppPaths.OverrideDataDir(tempDir);
        try
        {
            ZapretProbeCache.RecordSuccess("general (ALT3)", 4, 5);
            var first = Assert.IsType<ZapretProbeCacheEntry>(ZapretProbeCache.TryLoad());
            first.Strategy = "mutated-by-caller";
            first.PerStrategyResults["tampered"] = new ZapretStrategyTestResult { Passed = 1, Total = 1 };

            var second = Assert.IsType<ZapretProbeCacheEntry>(ZapretProbeCache.TryLoad());
            Assert.Equal("general (ALT3)", second.Strategy);
            Assert.False(second.PerStrategyResults.ContainsKey("tampered"));

            ZapretProbeCache.RecordFailure("general (ALT3)");
            var afterFailure = Assert.IsType<ZapretProbeCacheEntry>(ZapretProbeCache.TryLoad());
            Assert.Equal(1, afterFailure.LastFailureCount);

            var cachePath = Path.Combine(AppPaths.CacheDir, ZapretEditionSpec.ProbeCacheFileName(ZapretEdition.V1));
            File.WriteAllText(cachePath, "{corrupted-json");
            Assert.Null(ZapretProbeCache.TryLoad());

            ZapretProbeCache.RecordSuccess("general (ALT4)", 5, 5);
            Assert.Equal("general (ALT4)", ZapretProbeCache.TryLoad()?.Strategy);

            ZapretProbeCache.Clear();
            Assert.Null(ZapretProbeCache.TryLoad());
        }
        finally
        {
            ZapretProbeCache.Clear();
            AppPaths.OverrideDataDir(prevDir);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ClashLogStream_Utf8PayloadExtraction_HandlesValidNestedBomAndOversizedFrames()
    {
        const string valid = "{\"type\":\"error\",\"meta\":{\"a\":[1,2]},\"payload\":\"open connection: EOF\"}";
        var utf8 = Encoding.UTF8.GetBytes(valid);
        Assert.True(ClashLogStream.TryExtractPayload(utf8, out var payload));
        Assert.Equal("open connection: EOF", payload);

        var withBom = new byte[3 + utf8.Length];
        withBom[0] = 0xEF;
        withBom[1] = 0xBB;
        withBom[2] = 0xBF;
        Buffer.BlockCopy(utf8, 0, withBom, 3, utf8.Length);
        Assert.True(ClashLogStream.TryExtractPayload(withBom, out var bomPayload));
        Assert.Equal("open connection: EOF", bomPayload);

        Assert.False(ClashLogStream.TryExtractPayload(ReadOnlySpan<byte>.Empty, out _));
        Assert.False(ClashLogStream.TryExtractPayload("{\"type\":\"info\",\"payload\":123}"u8, out _));
        Assert.False(ClashLogStream.TryExtractPayload("{\"type\":\"info\",\"payload\":\"\"}"u8, out _));
        Assert.False(ClashLogStream.TryExtractPayload("{not json"u8, out _));

        var buffer = new ClashLogMessageBuffer(64);
        buffer.Append(utf8.AsSpan(0, 16));
        buffer.Append(utf8.AsSpan(16));
        Assert.False(buffer.TryGetUtf8Span(out _)); // exceeds 64-byte ceiling
        buffer.Reset();

        var small = "{\"payload\":\"ok\"}"u8;
        buffer.Append(small);
        Assert.True(buffer.TryGetUtf8Span(out var span));
        Assert.True(ClashLogStream.TryExtractPayload(span, out var smallPayload));
        Assert.Equal("ok", smallPayload);
        buffer.Reset();

        var state = new ConnectionHealthState();
        using var stream = new ClashLogStream("http://127.0.0.1:9090", state);
        stream.Stop();
        stream.Dispose();
        stream.Start(); // no-op after Dispose
    }

    [Fact]
    public void SettingsLoader_WatchAndStopLifecycle_IsIdempotent()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-opt-watch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var configPath = Path.Combine(tempDir, "config.yaml");
        try
        {
            var settings = new AppSettings().EnsureSane();
            SettingsLoader.Save(settings, configPath);

            SettingsLoader.WatchRevisions(configPath, (_, _) => { });
            SettingsLoader.WatchRevisions(configPath, (_, _) => { });
            File.WriteAllText(configPath, File.ReadAllText(configPath));
            SettingsLoader.StopWatching();
            SettingsLoader.StopWatching();

            var parsed = SettingsLoader.Parse(File.ReadAllText(configPath));
            Assert.NotNull(parsed);
        }
        finally
        {
            SettingsLoader.StopWatching();
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ServerViewModel_RefreshChainFlags_PreservesExactUniqueHopAndIsolation()
    {
        var relayA = new ServerViewModel(new VlessServerEntry
        {
            Name = "Relay A", Server = "198.51.100.10", Port = 443, Protocol = "turnrelay", OutboundId = "hop-a"
        }) { SubscriptionId = "sub-1" };

        var leafOk = new ServerViewModel(new VlessServerEntry
        {
            Name = "Leaf Ok", Server = "198.51.100.11", Port = 443, Protocol = "vless", DetourVia = "hop-a"
        }) { SubscriptionId = "sub-1" };

        var leafCrossSub = new ServerViewModel(new VlessServerEntry
        {
            Name = "Leaf Cross", Server = "198.51.100.12", Port = 443, Protocol = "vless", DetourVia = "hop-a"
        }) { SubscriptionId = "sub-2" };

        var dup1 = new ServerViewModel(new VlessServerEntry
        {
            Name = "Dup 1", Server = "198.51.100.13", Port = 443, Protocol = "turnrelay", OutboundId = "hop-dup"
        }) { SubscriptionId = "sub-1" };
        var dup2 = new ServerViewModel(new VlessServerEntry
        {
            Name = "Dup 2", Server = "198.51.100.14", Port = 443, Protocol = "turnrelay", OutboundId = "hop-dup"
        }) { SubscriptionId = "sub-1" };
        var leafDup = new ServerViewModel(new VlessServerEntry
        {
            Name = "Leaf Dup", Server = "198.51.100.15", Port = 443, Protocol = "vless", DetourVia = "hop-dup"
        }) { SubscriptionId = "sub-1" };

        var selfOnly = new ServerViewModel(new VlessServerEntry
        {
            Name = "Self Only", Server = "198.51.100.16", Port = 443, Protocol = "turnrelay",
            OutboundId = "hop-self", DetourVia = "hop-self"
        }) { SubscriptionId = "sub-1" };

        var sharedSelf = new ServerViewModel(new VlessServerEntry
        {
            Name = "Shared Self", Server = "198.51.100.17", Port = 443, Protocol = "vless",
            OutboundId = "hop-shared", DetourVia = "hop-shared"
        }) { SubscriptionId = "sub-1" };
        var sharedPeer = new ServerViewModel(new VlessServerEntry
        {
            Name = "Shared Peer", Server = "198.51.100.18", Port = 443, Protocol = "turnrelay",
            OutboundId = "hop-shared"
        }) { SubscriptionId = "sub-1" };

        ServerViewModel.RefreshChainFlags(
            [relayA, leafOk, leafCrossSub, dup1, dup2, leafDup, selfOnly, sharedSelf, sharedPeer]);

        Assert.True(leafOk.HasTurnRelayHop);
        Assert.False(leafOk.IsChainUpstreamMissing);

        Assert.False(leafCrossSub.HasTurnRelayHop);
        Assert.True(leafCrossSub.IsChainUpstreamMissing);

        Assert.False(leafDup.HasTurnRelayHop);
        Assert.True(leafDup.IsChainUpstreamMissing);

        Assert.False(selfOnly.HasTurnRelayHop);
        Assert.True(selfOnly.IsChainUpstreamMissing);

        Assert.True(sharedSelf.HasTurnRelayHop);
        Assert.False(sharedSelf.IsChainUpstreamMissing);
    }

    [Fact]
    public void ServerViewModel_CountryCodeCache_UpdatesWhenNameChanges()
    {
        var vm = new ServerViewModel(new VlessServerEntry
        {
            Name = "DE Berlin", Server = "example.invalid", Port = 443, Protocol = "vless"
        });
        Assert.Equal("DE", vm.CountryCode);
        Assert.Equal("DE", vm.CountryFlagTooltip);

        vm.Name = "FR Paris";
        Assert.Equal("FR", vm.CountryCode);
        Assert.Equal("FR", vm.CountryFlagTooltip);

        vm.Name = "No country";
        Assert.Equal(string.Empty, vm.CountryCode);
    }

    [Fact]
    public void Converters_And_CountrySearch_CacheBrushesAndRegionLookups()
    {
        var statusConverter = new BoolToStatusColorConverter();
        var active1 = Assert.IsAssignableFrom<IBrush>(
            statusConverter.Convert(true, typeof(IBrush), null, CultureInfo.InvariantCulture));
        var active2 = Assert.IsAssignableFrom<IBrush>(
            statusConverter.Convert(true, typeof(IBrush), null, CultureInfo.InvariantCulture));
        var inactive1 = Assert.IsAssignableFrom<IBrush>(
            statusConverter.Convert(false, typeof(IBrush), null, CultureInfo.InvariantCulture));
        var inactive2 = Assert.IsAssignableFrom<IBrush>(
            statusConverter.Convert(false, typeof(IBrush), null, CultureInfo.InvariantCulture));
        Assert.Same(active1, active2);
        Assert.Same(inactive1, inactive2);
        Assert.NotSame(active1, inactive1);

        var brushConverter = BoolToBrushConverter.Instance;
        Assert.Same(Brushes.Transparent,
            brushConverter.Convert(true, typeof(IBrush), "Transparent|SurfaceBrush", CultureInfo.InvariantCulture));
        Assert.Same(Brushes.Transparent,
            brushConverter.Convert(false, typeof(IBrush), "SurfaceBrush|Transparent", CultureInfo.InvariantCulture));
        Assert.Equal(AvaloniaProperty.UnsetValue,
            brushConverter.Convert(true, typeof(IBrush), "NoPipe", CultureInfo.InvariantCulture));
        Assert.Equal(AvaloniaProperty.UnsetValue,
            brushConverter.Convert(true, typeof(IBrush), "A|B|C", CultureInfo.InvariantCulture));

        Assert.True(ServerCountryFlags.MatchesCountry("JP", "Japan"));
        Assert.True(ServerCountryFlags.MatchesCountry("JP", "Japan"));
        Assert.False(ServerCountryFlags.MatchesCountry("ZZ", "Nothing"));
    }

    [AvaloniaFact]
    public void ApplicationsPage_And_ServersPage_UnsubscribeWhenDetachedFromVisualTree()
    {
        using var vm = new MainWindowViewModel(new InMemorySettingsStore());
        var appsPage = new ApplicationsPage { DataContext = vm };
        var serversPage = new ServersPage { DataContext = vm };

        var window = new Window { Width = 480, Height = 640, Content = appsPage };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // Detach ApplicationsPage and attach ServersPage.
        window.Content = serversPage;
        Dispatcher.UIThread.RunJobs();

        // Detach ServersPage completely and close.
        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        window.Close();

        // Firing ViewModel events after detach must not touch detached pages or throw.
        vm.IsRussian = !vm.IsRussian;
        Dispatcher.UIThread.RunJobs();

        // Re-attaching must subscribe cleanly again.
        var secondWindow = new Window { Width = 480, Height = 640, Content = appsPage };
        secondWindow.Show();
        Dispatcher.UIThread.RunJobs();
        secondWindow.Close();
    }

    [AvaloniaFact]
    public void MainWindowViewModel_Dispose_CleansUpResetArmCts()
    {
        var vm = new MainWindowViewModel(new InMemorySettingsStore());
        vm.ResetConfigCommand.Execute(null);
        Assert.True(vm.ResetConfigArmed);
        vm.Dispose();
        vm.Dispose(); // idempotent
    }

    [Fact]
    public void BoundedProcessOutput_ReadsFastProcessAndEnforcesTimeoutOnHangingProcess()
    {
        var fastPsi = OperatingSystem.IsWindows()
            ? new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c echo hello-bounded")
            : new System.Diagnostics.ProcessStartInfo("/bin/sh", "-c \"echo hello-bounded\"");
        fastPsi.UseShellExecute = false;
        fastPsi.CreateNoWindow = true;
        fastPsi.RedirectStandardOutput = true;
        fastPsi.RedirectStandardError = true;

        using (var fast = System.Diagnostics.Process.Start(fastPsi))
        {
            Assert.NotNull(fast);
            Assert.True(BoundedProcessOutput.TryWaitAndRead(fast!, 5000, out var stdout, out _));
            Assert.Contains("hello-bounded", stdout);
        }

        var slowPsi = OperatingSystem.IsWindows()
            ? new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c ping -n 6 127.0.0.1 >nul")
            : new System.Diagnostics.ProcessStartInfo("/bin/sh", "-c \"sleep 5\"");
        slowPsi.UseShellExecute = false;
        slowPsi.CreateNoWindow = true;
        slowPsi.RedirectStandardOutput = true;
        slowPsi.RedirectStandardError = true;

        using (var slow = System.Diagnostics.Process.Start(slowPsi))
        {
            Assert.NotNull(slow);
            Assert.False(BoundedProcessOutput.TryWaitAndRead(slow!, 200, out _, out _));
        }
    }

    [Fact]
    public void SubscriptionServerCount_And_RussianLabels_UseProperPluralizationAndTranslation()
    {
        var prevLang = VPNRouter.Core.Localization.Strings.Lang;
        try
        {
            VPNRouter.Core.Localization.Strings.Lang = "ru";
            var sub1 = new SubscriptionViewModel(new SubscriptionEntry { Url = "https://example.invalid/1", LastServerCount = 1 });
            var sub2 = new SubscriptionViewModel(new SubscriptionEntry { Url = "https://example.invalid/2", LastServerCount = 2 });
            var sub5 = new SubscriptionViewModel(new SubscriptionEntry { Url = "https://example.invalid/5", LastServerCount = 5 });
            Assert.Equal("1 сервер", sub1.ServerCountText);
            Assert.Equal("2 сервера", sub2.ServerCountText);
            Assert.Equal("5 серверов", sub5.ServerCountText);
            Assert.Equal("соед.", VPNRouter.Core.Localization.Strings.ConnStatsUnit);
            Assert.DoesNotContain("Rule files", VPNRouter.Core.Localization.Strings.RulesImportFileFilter);

            VPNRouter.Core.Localization.Strings.Lang = "en";
            Assert.Equal("1 server", sub1.ServerCountText);
            Assert.Equal("2 servers", sub2.ServerCountText);
            Assert.Equal("conn", VPNRouter.Core.Localization.Strings.ConnStatsUnit);
        }
        finally
        {
            VPNRouter.Core.Localization.Strings.Lang = prevLang;
        }
    }
}
