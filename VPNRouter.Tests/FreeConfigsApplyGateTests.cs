using System.Threading.Tasks;
using Serilog;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.FreeConfigs;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.FreeConfigs;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public class FreeConfigsApplyGateTests
{
    private static ILogger SilentLogger => new LoggerConfiguration().CreateLogger();

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task PublicConsentNeverOverwritesAnExternalConnection(bool connectedBefore, bool connectedAfter)
    {
        var store = new InMemorySettingsStore();
        using var owner = new MainWindowViewModel(store);
        owner.IsConnected = connectedBefore;
        var saves = store.SaveCount;
        var prompts = 0;
        var attempts = 0;
        using var vm = new FreeConfigsPageViewModel(SilentLogger,
            entry => owner.ApplyPublicSelectionAsync(entry, (_, _, _, _) =>
            {
                attempts++;
                return Task.FromResult(true);
            }, () =>
            {
                prompts++;
                // A service may publish a connection while the dialog is open.
                owner.IsConnected = connectedAfter;
                return Task.FromResult<bool?>(false);
            }), null, store);
        vm.SelectedItem = new FreeConfigItemViewModel(new FreeConfigEntry
        {
            Status = FreeConfigStatus.Verified, Host = "192.0.2.41", Port = 443
        });
        await vm.ApplySelectedCommand.ExecuteAsync(null);
        Assert.Equal(0, attempts);
        Assert.Equal(saves, store.SaveCount);
        Assert.Equal(connectedBefore ? 0 : 1, prompts);
        Assert.Equal(connectedAfter, owner.IsConnected);
        Assert.False(owner.IsConnecting);
        Assert.False(vm.IsBusy);
        Assert.Equal(connectedBefore ? Core.Localization.Strings.FcStatusApplyFailed :
            Core.Localization.Strings.FcApplyDeclined, vm.StatusText);
        Assert.False(store.Load(AppPaths.ConfigYamlPath).App.FreeConfigSecurityWarningAcked);
    }

    [AvaloniaFact]
    public async Task MissingConsentOwnerCannotApproveAFirstConnection()
    {
        var store = new InMemorySettingsStore();
        using var logger = new LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(store, logger, new FakeUpdateSource());
        var attempted = false;
        var applied = await vm.ApplyFreeConfigAsync(new FreeConfigEntry
        {
            Status = FreeConfigStatus.Verified, Host = "192.0.2.41", Port = 443,
        }, (_, _, _, _) =>
        {
            attempted = true;
            return Task.FromResult(true);
        });
        Assert.False(applied);
        Assert.False(attempted);
        Assert.False(store.Load(AppPaths.ConfigYamlPath).App.FreeConfigSecurityWarningAcked);
    }

    private static FreeConfigsPageViewModel MakeVm(out bool[] applyCalledBox)
    {
        var called = new bool[1];
        applyCalledBox = called;
        var vm = new FreeConfigsPageViewModel(
            SilentLogger,
            entry => { called[0] = true; return Task.FromResult(true); },
            getSettings: null,
            settingsStore: new InMemorySettingsStore());
        return vm;
    }

    [Theory]
    [InlineData(FreeConfigStatus.Ok)]
    [InlineData(FreeConfigStatus.TlsFailed)]
    [InlineData(FreeConfigStatus.Timeout)]
    [InlineData(FreeConfigStatus.Unknown)]
    [InlineData(FreeConfigStatus.Slow)]
    [InlineData(FreeConfigStatus.Implausible)]
    [InlineData(FreeConfigStatus.Unreachable)]
    [InlineData(FreeConfigStatus.ParseError)]
    public async Task ApplySelected_NonVerified_RejectedWithoutApply(FreeConfigStatus status)
    {
        var vm = MakeVm(out var applyCalled);
        vm.SelectedItem = new FreeConfigItemViewModel(new FreeConfigEntry
        {
            Status = status, Host = "1.2.3.4", Port = 443, Uuid = "u",
        });

        await vm.ApplySelectedCommand.ExecuteAsync(null);

        Assert.False(applyCalled[0]);
        Assert.Equal(VPNRouter.App.Localization.Strings.FcConnectNeedsVerify, vm.StatusText);
    }

    [AvaloniaFact]
    public async Task LegacySavedList_RetainsRecheckableProfilesAcrossSaveAndRejectsApply()
    {
        var original = AppPaths.DataDir;
        var dir = Directory.CreateTempSubdirectory("vpnrouter-test-");
        try
        {
            AppPaths.OverrideDataDir(dir.FullName);
            var raw = $"vless://{Guid.Empty:D}@saved.example.com:443?security=tls";
            var recent = DateTime.UtcNow.AddDays(-2);
            var expired = recent.AddDays(-30);
            File.WriteAllText(Path.Combine(dir.FullName, "free_configs_saved.json"), $$"""
                {"schema_version":1,"Configs":[
                  {"Id":"keep","RawUri":"{{raw}}","Status":8,"LastTestedAt":"{{recent:O}}"},
                  {"Id":"remove","RawUri":"{{raw}}","Status":8,"LastTestedAt":"{{recent:O}}"},
                  {"Id":"expired","RawUri":"{{raw}}","Status":8,"LastTestedAt":"{{expired:O}}"},
                  {"Id":"untested","RawUri":"{{raw}}","Status":0}]}
                """);
            using (var vm = MakeVm(out var applyCalled))
            {
                vm.EnsureCacheLoaded();
                Assert.Equal(2, vm.DisplayedSavedConfigs.Count);
                var keep = Assert.Single(vm.DisplayedSavedConfigs, row => row.Id == "keep");
                Assert.True(vm.HasStaleSaved);
                Assert.True(vm.RecheckOneCommand.CanExecute(keep));
                vm.SelectedItem = keep;
                await vm.ApplySelectedCommand.ExecuteAsync(null);
                Assert.False(applyCalled[0]);
                vm.RemoveFromSavedCommand.Execute(Assert.Single(vm.DisplayedSavedConfigs, row => row.Id == "remove"));
            }
            using var reopened = MakeVm(out _);
            reopened.EnsureCacheLoaded();
            var remaining = Assert.Single(reopened.DisplayedSavedConfigs);
            Assert.Equal(raw, remaining.Entry.RawUri);
            Assert.Equal(FreeConfigStatus.Unknown, remaining.Entry.Status);
            Assert.Equal(1, reopened.StaleSavedCount);
        }
        finally
        {
            AppPaths.OverrideDataDir(original);
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData("cancel")]
    [InlineData("bulk")]
    [InlineData("close")]
    [InlineData("retry")]
    public async Task InterruptedRecheck_DeletingAnotherRowPreservesTheLastVerdict(string action)
    {
        var original = AppPaths.DataDir;
        var dir = Directory.CreateTempSubdirectory("vpnrouter-test-");
        try
        {
            AppPaths.OverrideDataDir(dir.FullName);
            var path = Path.Combine(dir.FullName, "free_configs_saved.json");
            var cache = new FreeConfigCache(SilentLogger, path);
            var old = DateTime.UtcNow.AddDays(-2);
            cache.Save(new() { Configs = [
                new() { Id = "keep", Status = FreeConfigStatus.Verified, LatencyMs = 42,
                    LastTestedAt = old, LastDeepVerifyAt = old },
                new() { Id = "remove", Status = FreeConfigStatus.Verified, LatencyMs = 41,
                    LastTestedAt = DateTime.UtcNow },
            ] });
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var vm = new FreeConfigsPageViewModel(SilentLogger, _ => Task.FromResult(true),
                settingsStore: new InMemorySettingsStore())
            {
                ProbeSavedAsync = async (row, ct) =>
                {
                    row.BeginDeepRecheck();
                    row.LatencyMs = 7;
                    started.SetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                },
            };
            vm.EnsureCacheLoaded();
            var keep = vm.DisplayedSavedConfigs.Single(x => x.Id == "keep");
            var work = action == "bulk" ? vm.RecheckAllStaleCommand.ExecuteAsync(null)
                : vm.RecheckOneCommand.ExecuteAsync(keep);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var blocked = action is "close" or "retry";
            if (blocked)
            {
                File.Move(path, path + ".old");
                Directory.CreateDirectory(path);
            }
            vm.RemoveFromSavedCommand.Execute(vm.DisplayedSavedConfigs.Single(x => x.Id == "remove"));
            if (blocked)
            {
                Directory.Delete(path);
                File.Move(path + ".old", path);
            }
            var written = cache.Load().Configs;

            if (action == "close") vm.Dispose();
            else vm.CancelCommand.Execute(null);
            await work;
            if (!blocked) Assert.Equal(FreeConfigStatus.Verified, Assert.Single(written).Status);
            using var reopened = MakeVm(out _);
            reopened.EnsureCacheLoaded();
            var saved = Assert.Single(reopened.DisplayedSavedConfigs).Entry;
            Assert.Equal(("keep", FreeConfigStatus.Verified, 42, old),
                (saved.Id, saved.Status, saved.LatencyMs, saved.LastTestedAt));
        }
        finally
        {
            AppPaths.OverrideDataDir(original);
            dir.Delete(recursive: true);
        }
    }

    private static FreeConfigEntry Row(string id) => new()
    {
        Id = id, Host = id + ".invalid", Port = 443, LatencyMs = 42,
        Status = FreeConfigStatus.Verified, LastTestedAt = DateTime.UtcNow,
        LastDeepVerifyAt = DateTime.UtcNow,
    };

    [AvaloniaFact]
    public async Task InterruptedRecheck_ExitKeepsCompletedRejectionAndPendingServer()
    {
        var original = AppPaths.DataDir;
        var dir = Directory.CreateTempSubdirectory("vpnrouter-test-");
        try
        {
            AppPaths.OverrideDataDir(dir.FullName);
            var rows = new[] { Row("failed"), Row("pending") };
            var old = DateTime.UtcNow.AddDays(-2);
            foreach (var row in rows) row.LastTestedAt = row.LastDeepVerifyAt = old;
            new FreeConfigCache(SilentLogger, Path.Combine(dir.FullName, "free_configs_saved.json"))
                .Save(new() { Configs = [.. rows] });
            var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var vm = new FreeConfigsPageViewModel(SilentLogger, _ => Task.FromResult(true),
                settingsStore: new InMemorySettingsStore())
            {
                ProbeSavedAsync = (row, ct) =>
                {
                    row.BeginDeepRecheck();
                    if (row.Id == "failed")
                    {
                        row.Status = FreeConfigStatus.Timeout;
                        return Task.CompletedTask;
                    }
                    pending.TrySetResult();
                    return Task.Delay(Timeout.Infinite, ct);
                },
            };
            vm.EnsureCacheLoaded();
            var work = vm.RecheckAllStaleCommand.ExecuteAsync(null);
            await pending.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(FreeConfigFreshness.HasFailedLastCheck(vm.DisplayedSavedConfigs.Single(x => x.Id == "failed").Entry));
            vm.Dispose();
            await work.WaitAsync(TestContext.Current.CancellationToken);

            using var reopened = MakeVm(out var applied);
            reopened.EnsureCacheLoaded();
            var kept = reopened.DisplayedSavedConfigs.Single(x => x.Id == "pending").Entry;
            Assert.Equal((FreeConfigStatus.Verified, old), (kept.Status, kept.LastDeepVerifyAt));
            var failed = reopened.DisplayedSavedConfigs.Single(x => x.Id == "failed");
            Assert.True(FreeConfigFreshness.HasFailedLastCheck(failed.Entry));
            reopened.SelectedItem = failed;
            await reopened.ApplySelectedCommand.ExecuteAsync(null);
            Assert.False(applied[0]);
        }
        finally
        {
            AppPaths.OverrideDataDir(original);
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ApplyAfterSearch_UsesTheSelectionInTheVisibleTab()
    {
        var original = AppPaths.DataDir;
        var dir = Directory.CreateTempSubdirectory("vpnrouter-test-");
        try
        {
            AppPaths.OverrideDataDir(dir.FullName);
            var saved = new FreeConfigCache(SilentLogger, Path.Combine(dir.FullName, "free_configs_saved.json"));
            saved.Save(new() { Configs = [Row("chosen")] });
            var applied = new List<FreeConfigEntry>();
            using var vm = new FreeConfigsPageViewModel(SilentLogger,
                entry => { applied.Add(entry); return Task.FromResult(true); },
                settingsStore: new InMemorySettingsStore());
            using var limit = new SemaphoreSlim(1);
            vm.EnsureCacheLoaded();
            vm.SelectedFreeTabIndex = 0;
            var first = Row("faster");
            first.LatencyMs = 10;
            var updated = Row("chosen");
            await vm.RunSearchAsync(async (found, target, maxPing, ct) =>
            {
                vm.SelectedFreeTabIndex = 1;
                vm.SelectedItem = vm.DisplayedSavedConfigs.Single();
                await vm.VerifyOneAndAppendAsync(first, found, limit, target, maxPing, ct);
                await vm.VerifyOneAndAppendAsync(updated, found, limit, target, maxPing, ct);
                return found.Count;
            });

            await vm.ApplySelectedCommand.ExecuteAsync(null);
            Assert.Equal("chosen", Assert.Single(applied).Id);
            Assert.Same(updated, applied[0]);
            vm.SelectedFreeTabIndex = 0;
            await vm.ApplySelectedCommand.ExecuteAsync(null);
            Assert.Same(first, applied.Last());
            vm.SelectedFreeTabIndex = 1;
            vm.RemoveFromSavedCommand.Execute(vm.DisplayedSavedConfigs.Single(row => row.Id == "chosen"));
            await vm.ApplySelectedCommand.ExecuteAsync(null);
            Assert.Equal(2, applied.Count);
        }
        finally
        {
            AppPaths.OverrideDataDir(original);
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData("complete")]
    [InlineData("cancel")]
    [InlineData("dispose")]
    [InlineData("recover")]
    [InlineData("fail")]
    [InlineData("cancel-before-result")]
    public async Task FinishedSearch_PreservesVerifiedRowsWithoutRevivingDeletions(string action)
    {
        var original = AppPaths.DataDir;
        var dir = Directory.CreateTempSubdirectory("vpnrouter-test-");
        try
        {
            AppPaths.OverrideDataDir(dir.FullName);
            var path = Path.Combine(dir.FullName, "free_configs_saved.json");
            var saved = new FreeConfigCache(SilentLogger, path);
            var prior = new FreeConfigCache.CacheFile { Configs = [Row("old"), Row("removed")] };
            var cancelEarly = action == "cancel-before-result";
            string[] expected = cancelEarly ? ["old"] : ["keep", "old"];
            if (action == "recover")
            {
                new FreeConfigCache(SilentLogger).Save(prior);
                File.WriteAllText(path, "{");
            }
            else saved.Save(prior);
            using (var vm = MakeVm(out _))
            using (var limit = new SemaphoreSlim(1))
            {
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    vm.EnsureCacheLoaded();
                Assert.Empty(vm.DisplayedSavedConfigs);
                vm.EnsureCacheLoaded();
                Assert.Equal(2, vm.SavedConfigsCount);

                await vm.RunSearchAsync(async (found, target, maxPing, ct) =>
                {
                    if (cancelEarly)
                    {
                        // Only the immediate deletion write fails.
                        File.Move(path, path + ".old");
                        Directory.CreateDirectory(path);
                    }
                    vm.RemoveFromSavedCommand.Execute(vm.DisplayedSavedConfigs.Single(x => x.Id == "removed"));
                    if (cancelEarly)
                    {
                        Directory.Delete(path);
                        File.Move(path + ".old", path);
                        vm.CancelCommand.Execute(null);
                        return 0;
                    }
                    vm.SelectedFreeTabIndex = 0;
                    // A fresh result from the same search arrives after deletion.
                    await vm.VerifyOneAndAppendAsync(Row("removed"), found, limit, target, maxPing, ct);
                    await vm.VerifyOneAndAppendAsync(Row("keep"), found, limit, target, maxPing, ct);
                    if (action == "dispose") vm.Dispose();
                    if (action == "cancel") vm.CancelCommand.Execute(null);
                    if (action == "fail") throw new IOException("Interrupted batch");
                    ct.ThrowIfCancellationRequested();
                    return found.Count;
                });
                Assert.False(vm.IsBusy);
                Assert.Equal(expected, saved.Load().Configs.Select(c => c.Id).Order());
            }
            using var reopened = MakeVm(out _);
            reopened.EnsureCacheLoaded();
            Assert.Equal(expected, reopened.DisplayedSavedConfigs.Select(c => c.Id).Order());
            reopened.ClearAllSavedCommand.Execute(null);
            using var cleared = MakeVm(out _);
            cleared.EnsureCacheLoaded();
            Assert.Empty(cleared.DisplayedSavedConfigs);
        }
        finally
        {
            AppPaths.OverrideDataDir(original);
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public async Task ChannelChangeDuringFreeConfigApplyKeepsBothChoices(bool prereleases, bool afterCommit, bool accepted)
    {
        var settings = new AppSettings();
        settings.App.FreeConfigSecurityWarningAcked = true;
        var manual = ServerUriParser.Parse("vless://fixture-user@192.0.2.40:443?security=none#manual");
        settings.Vless.Servers = [manual];
        settings.Vless.ActiveServer = manual.Name;
        settings.Update.Channel = prereleases ? "stable" : "experimental";
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        var language = Core.Localization.Strings.Lang;
        var probeLogger = TcpTlsProbe.Logger;
        var warning = VPNRouter.App.Program.PendingUpdateWarning;
        try
        {
            var source = new FakeUpdateSource();
            using var logger = new LoggerConfiguration().CreateLogger();
            using var vm = new MainWindowViewModel(store, logger, source);
            var entry = new FreeConfigEntry
            {
                Status = FreeConfigStatus.Verified, Host = "192.0.2.41", Port = 443,
                RawUri = "vless://fixture-user@192.0.2.41:443?security=none#verified",
            };

            AppSettings? published = null;
            var applied = await vm.ApplyFreeConfigAsync(entry, async (_, commit, _, _) =>
            {
                if (afterCommit) commit();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    var dns = vm.StrictDns;
                    vm.StrictDns = !dns;
                    Assert.Equal(dns, vm.StrictDns);
                    Assert.NotEmpty(vm.NetworkOptionError);
                    vm.ReceivePrereleases = prereleases;
                });
                if (accepted && !afterCommit) commit();
                published = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
                return accepted;
            });

            Assert.Equal(accepted, applied);
            var saved = Assert.IsType<AppSettings>(published);
            var expectedHost = accepted ? entry.Host : manual.Server;
            Assert.Equal(prereleases, saved.Update.IsExperimental);
            Assert.Equal(expectedHost, Assert.Single(saved.Vless.GetActiveServers()).Server);
            Assert.Equal(expectedHost, vm.SelectedServer?.Server);
            Assert.Equal(prereleases, vm.ReceivePrereleases);
            await vm.UpdateVm.ToggleVersionHistoryCommand.ExecuteAsync(null);
            Assert.Equal(prereleases, source.LastIncludePrereleases);
            var reopened = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
            Assert.Equal(prereleases, reopened.Update.IsExperimental);
            Assert.Equal(expectedHost, Assert.Single(reopened.Vless.GetActiveServers()).Server);
        }
        finally
        {
            Core.Localization.Strings.Lang = language;
            TcpTlsProbe.Logger = probeLogger;
            VPNRouter.App.Program.PendingUpdateWarning = warning;
        }
    }

    [Fact]
    public async Task ApplySelected_Verified_InvokesApply()
    {
        var vm = MakeVm(out var applyCalled);
        vm.SelectedItem = new FreeConfigItemViewModel(new FreeConfigEntry
        {
            Status = FreeConfigStatus.Verified, Host = "1.2.3.4", Port = 443, Uuid = "u",
        });

        await vm.ApplySelectedCommand.ExecuteAsync(null);

        Assert.True(applyCalled[0]);
    }

    [Fact]
    public async Task ApplySelected_WhileBusy_DoesNotInvokeApply()
    {
        var vm = MakeVm(out var applyCalled);
        vm.SelectedItem = new FreeConfigItemViewModel(new FreeConfigEntry
        {
            Status = FreeConfigStatus.Verified, Host = "1.2.3.4", Port = 443, Uuid = "u",
        });
        vm.IsBusy = true;

        await vm.ApplySelectedCommand.ExecuteAsync(null);

        Assert.False(applyCalled[0]);
    }
}
