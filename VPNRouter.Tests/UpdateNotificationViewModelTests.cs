#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Serilog;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using VPNRouter.App.ViewModels;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class UpdateNotificationViewModelTests
{
    private static UpdateSettings DefaultSettings() => new()
    {
        GitHubRepo = "PavelLizunov/VPNRouter",
        Channel = "stable",
        AutoCheck = true,
    };

    private static ILogger DefaultLogger() =>
        new LoggerConfiguration().CreateLogger();

    private static UpdateSourceInfo SampleInfo(string version = "2.34.1") => new(
        Version: version,
        ReleaseUrl: $"https://github.com/PavelLizunov/VPNRouter/releases/tag/v{version}",
        AssetName: $"VPNRouter-v{version}-win.zip",
        DownloadUrl: $"https://example.com/VPNRouter-v{version}-win.zip",
        AssetSize: 25_000_000,
        AssetSha256: new string('a', 64),
        IsPrerelease: false,
        ReleaseNotes: $"v{version} — bug fixes");

    [AvaloniaFact]
    public async Task CheckOnStartupAsync_NonNullSource_ShowsBanner()
    {
        var fake = new FakeUpdateSource { CheckResult = SampleInfo() };
        var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), fake);

        await vm.CheckOnStartupAsync();
        await Dispatcher.UIThread.InvokeAsync(() => { });

        Assert.Equal(1, fake.CheckCallCount);
        Assert.True(vm.IsVisible, "Banner must be visible after non-null IUpdateSource result.");
        Assert.Contains("2.34.1", vm.Message);
    }

    [AvaloniaFact]
    public async Task CheckOnStartupAsync_NullSource_StaysHidden()
    {
        var fake = new FakeUpdateSource { CheckResult = null };
        var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), fake);

        await vm.CheckOnStartupAsync();
        await Dispatcher.UIThread.InvokeAsync(() => { });

        Assert.Equal(1, fake.CheckCallCount);
        Assert.False(vm.IsVisible, "Banner must stay hidden when IUpdateSource reports up-to-date.");
    }

    [AvaloniaFact]
    public async Task CheckOnStartupAsync_SourceThrows_SilentlySwallows()
    {
        var fake = new FakeUpdateSource
        {
            CheckException = new InvalidOperationException("simulated network failure"),
        };
        var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), fake);

        await vm.CheckOnStartupAsync();
        await Dispatcher.UIThread.InvokeAsync(() => { });

        Assert.Equal(1, fake.CheckCallCount);
        Assert.False(vm.IsVisible);
    }

    [AvaloniaFact]
    public async Task CheckManuallyCommand_NonNullSource_FlipsStateToFound()
    {
        var fake = new FakeUpdateSource { CheckResult = SampleInfo("2.34.2") };
        var sink = new InMemoryLogSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var vm = new UpdateNotificationViewModel(DefaultSettings(), logger, fake);

        await vm.CheckManuallyCommand.ExecuteAsync(null);
        await Dispatcher.UIThread.InvokeAsync(() => { });

        Assert.Equal(1, fake.CheckCallCount);
        Assert.Equal(UpdateNotificationViewModel.UpdateCheckState.Found, vm.CheckState);
        Assert.True(vm.IsVisible);
        Assert.Contains("2.34.2", vm.Message);
        Assert.Contains(sink.Messages, m => m.Contains("[UpdateVm] Manual check found update", StringComparison.Ordinal) && m.Contains("2.34.2", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task CheckManuallyCommand_NullSource_FlipsStateToUpToDate()
    {
        var fake = new FakeUpdateSource { CheckResult = null };
        var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), fake);

        await vm.CheckManuallyCommand.ExecuteAsync(null);
        await Dispatcher.UIThread.InvokeAsync(() => { });

        Assert.Equal(1, fake.CheckCallCount);
        Assert.Equal(UpdateNotificationViewModel.UpdateCheckState.UpToDate, vm.CheckState);
        Assert.False(vm.IsVisible);
    }

    [AvaloniaFact]
    public async Task ChannelChange_AfterReplacingSettings_ClearsOldBannerHistoryAndConfirmation()
    {
        var initial = new AppSettings { Update = DefaultSettings() };
        initial.App.UiMode = "simple";
        initial.Update.Channel = "experimental";
        var store = new InMemorySettingsStore();
        store.Save(initial, AppPaths.ConfigYamlPath);
        var source = new FakeUpdateSource
        {
            CheckResult = SampleInfo("2.54.0-r4") with { IsPrerelease = true },
            CandidateReleases = [SampleInfo("2.54.0-r3") with { IsPrerelease = true }],
            StableReleases = [SampleInfo("2.53.2")],
        };
        var language = Core.Localization.Strings.Lang;
        var probeLogger = TcpTlsProbe.Logger;
        var warning = VPNRouter.App.Program.PendingUpdateWarning;
        try
        {
            using var main = new MainWindowViewModel(store, DefaultLogger(), source, _ => { });
            const string link = "vless://00000000-0000-4000-8000-000000000001@edge.invalid:443?security=none#edge";
            Assert.Null(await main.SaveSimpleLinkAsync(link, () => true));
            Assert.NotSame(initial.Update, store.Load(AppPaths.ConfigYamlPath).Update);
            var vm = main.UpdateVm;
            await vm.CheckManuallyCommand.ExecuteAsync(null);
            await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
            var staleRow = vm.StableVersions[1];
            staleRow.SelectCommand.Execute(null);
            Assert.True(vm.IsVisible);
            Assert.True(vm.IsRollbackConfirmationVisible);

            store.FailSaves = true;
            main.ReceivePrereleases = false;
            Assert.True(main.ReceivePrereleases);
            Assert.True(store.Load(AppPaths.ConfigYamlPath).Update.IsExperimental);
            Assert.True(vm.IsRollbackConfirmationVisible);
            Assert.NotEmpty(main.NetworkOptionError);
            store.FailSaves = false;
            main.ReceivePrereleases = false;

            Assert.Empty(main.NetworkOptionError);
            Assert.True(initial.Update.IsExperimental);
            Assert.False(store.Load(AppPaths.ConfigYamlPath).Update.IsExperimental);
            Assert.False(vm.IsVisible);
            Assert.Empty(vm.StableVersions);
            Assert.False(vm.IsVersionHistoryVisible);
            Assert.Equal(UpdateNotificationViewModel.UpdateCheckState.Default, vm.CheckState);
            staleRow.SelectCommand.Execute(null);
            Assert.Null(vm.SelectedRollback);
            Assert.False(vm.IsRollbackConfirmationVisible);
            await vm.ConfirmRollbackCommand.ExecuteAsync(null);
            await vm.DownloadAndApplyCommand.ExecuteAsync(null);
            Assert.Equal(0, source.DownloadCallCount);

            await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
            Assert.False(source.LastIncludePrereleases);
            Assert.Equal("2.53.2", vm.StableVersions[1].Version);
            await vm.CheckManuallyCommand.ExecuteAsync(null);
            Assert.False(vm.IsVisible);
        }
        finally
        {
            Core.Localization.Strings.Lang = language;
            TcpTlsProbe.Logger = probeLogger;
            VPNRouter.App.Program.PendingUpdateWarning = warning;
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChannelChange_AwayAndBack_DropsLateCheckResults(bool startup)
    {
        var pending = new TaskCompletionSource<UpdateSourceInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeUpdateSource { PendingCheck = pending.Task };
        var settings = DefaultSettings();
        var vm = new UpdateNotificationViewModel(settings, DefaultLogger(), source, _ => { });
        var check = startup ? vm.CheckOnStartupAsync() : vm.CheckManuallyCommand.ExecuteAsync(null);
        Assert.Equal(1, source.CheckCallCount);
        settings.Channel = "experimental";
        vm.InvalidateChannel();
        settings.Channel = "stable";
        vm.InvalidateChannel();
        pending.SetResult(SampleInfo("2.54.0"));
        await check.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await Dispatcher.UIThread.InvokeAsync(() => { });

        Assert.False(vm.IsChecking);
        Assert.False(vm.IsVisible);
        Assert.Equal(UpdateNotificationViewModel.UpdateCheckState.Default, vm.CheckState);
        await vm.DownloadAndApplyCommand.ExecuteAsync(null);
        Assert.Equal(0, source.DownloadCallCount);
    }

    [AvaloniaFact]
    public async Task ChannelChange_DropsLateHistoryAndAllowsReload()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<UpdateSourceInfo>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeUpdateSource
        {
            PendingStableReleases = pending.Task,
            CandidateReleases = [SampleInfo("2.54.0-r3") with { IsPrerelease = true }],
        };
        var settings = DefaultSettings();
        var vm = new UpdateNotificationViewModel(settings, DefaultLogger(), source);
        var listing = vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
        settings.Channel = "experimental";
        vm.InvalidateChannel();
        pending.SetResult([SampleInfo("2.53.2")]);
        await listing.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Empty(vm.StableVersions);
        Assert.False(vm.IsLoadingVersionHistory);
        Assert.False(vm.IsVersionHistoryVisible);
        await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
        Assert.True(source.LastIncludePrereleases);
        Assert.Equal("2.54.0-r3", vm.StableVersions[1].Version);
    }

    [AvaloniaFact]
    public async Task ToggleVersionHistoryCommand_ExperimentalChannel_ListsCandidatesWithALabel()
    {
        var stable = SampleInfo("2.49.3");
        var candidate = SampleInfo("2.0.0-r26") with { IsPrerelease = true };
        var fake = new FakeUpdateSource
        {
            StableReleases = new[] { stable },
            CandidateReleases = new[] { candidate, stable },
        };
        var settings = DefaultSettings();
        settings.Channel = "experimental";
        var vm = new UpdateNotificationViewModel(settings, DefaultLogger(), fake);

        await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);

        Assert.True(fake.LastIncludePrereleases);
        Assert.Equal(8, fake.LastListMaxCount);
        Assert.Equal(3, vm.StableVersions.Count);
        var row = vm.StableVersions.Single(v => !v.IsInstalled && v.Version == "2.0.0-r26");
        Assert.True(row.IsPrerelease);
        Assert.Contains("2.0.0-r26", row.DisplayVersion);
        Assert.Contains(VPNRouter.Core.Localization.Strings.PrereleaseLabel, row.DisplayVersion);
        Assert.DoesNotContain(VPNRouter.Core.Localization.Strings.PrereleaseLabel, vm.StableVersions.Single(v => !v.IsInstalled && v.Version == "2.49.3").DisplayVersion);
        Assert.Equal(VPNRouter.Core.Localization.Strings.RollbackSafetyHintCandidates, vm.VersionHistoryMessage);
    }

    [AvaloniaFact]
    public async Task ToggleVersionHistoryCommand_StableChannel_AsksForStableOnlyAndKeepsTheOldLimit()
    {
        var fake = new FakeUpdateSource { StableReleases = new[] { SampleInfo("2.49.2") } };
        var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), fake);

        await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);

        Assert.False(fake.LastIncludePrereleases);
        Assert.Equal(3, fake.LastListMaxCount);
        Assert.Equal(VPNRouter.Core.Localization.Strings.RollbackSafetyHint, vm.VersionHistoryMessage);
        Assert.All(vm.StableVersions.Where(v => !v.IsInstalled),
            v => Assert.DoesNotContain(VPNRouter.Core.Localization.Strings.PrereleaseLabel, v.DisplayVersion));
    }

    [AvaloniaFact]
    public async Task ToggleVersionHistoryCommand_StableResults_ShowsInstalledAndOlderRows()
    {
        var olderA = SampleInfo("2.49.2");
        var olderB = SampleInfo("2.49.1");
        var pending = new TaskCompletionSource<IReadOnlyList<UpdateSourceInfo>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeUpdateSource { PendingStableReleases = pending.Task };
        var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), fake);
        var publishedOnUi = new List<bool>();
        vm.StableVersions.CollectionChanged += (_, args) =>
        {
            if (args.NewItems?.OfType<RollbackReleaseItemViewModel>().Any(row => !row.IsInstalled) == true)
                publishedOnUi.Add(Dispatcher.UIThread.CheckAccess());
        };

        var listing = vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
        Assert.True(vm.IsLoadingVersionHistory);
        pending.SetResult(new[] { olderA, olderB });
        await listing.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(new[] { true, true }, publishedOnUi.ToArray());
        Assert.True(vm.IsVersionHistoryVisible);
        Assert.Equal(1, fake.ListStableCallCount);
        Assert.Equal(3, vm.StableVersions.Count);
        Assert.True(vm.StableVersions[0].IsInstalled);
        Assert.Equal("2.49.2", vm.StableVersions[1].Version);
        Assert.False(vm.StableVersions[1].IsInstalled);
    }

    [AvaloniaFact]
    public async Task VersionHistory_OlderSelection_RequiresExplicitConfirmation()
    {
        var older = SampleInfo("2.49.2");
        var fake = new FakeUpdateSource { StableReleases = new[] { older } };
        var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), fake);
        await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);

        vm.StableVersions[1].SelectCommand.Execute(null);

        Assert.True(vm.IsRollbackConfirmationVisible);
        Assert.True(vm.IsHistoryRollbackConfirmationVisible);
        Assert.False(vm.IsAssistedRollbackConfirmationVisible);
        Assert.Same(older, vm.SelectedRollback);
        Assert.Contains("2.49.2", vm.RollbackConfirmationText);
        Assert.Equal(0, fake.DownloadCallCount);
        Assert.Equal(0, fake.ApplyCallCount);

        vm.CancelRollbackCommand.Execute(null);
        Assert.False(vm.IsRollbackConfirmationVisible);
        Assert.Null(vm.SelectedRollback);
    }

    [AvaloniaFact]
    public async Task ConfirmRollback_UsesSelectedReleaseForDownloadAndApply_ThenExits()
    {
        var older = SampleInfo("2.49.2");
        var fake = new FakeUpdateSource { StableReleases = new[] { older } };
        int? exitCode = null;
        var sink = new InMemoryLogSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var vm = new UpdateNotificationViewModel(
            DefaultSettings(), logger, fake, code => exitCode = code);
        await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
        vm.StableVersions[1].SelectCommand.Execute(null);

        await vm.ConfirmRollbackCommand.ExecuteAsync(null);

        Assert.Same(older, fake.LastDownloadInfo);
        Assert.Same(older, fake.LastApplyInfo);
        Assert.Equal(fake.DownloadReturnPath, fake.LastApplyStagedPath);
        Assert.Equal(0, exitCode);
        Assert.Contains(sink.Messages, m => m.Contains("[UpdateVm] Starting", StringComparison.Ordinal) && m.Contains("2.49.2", StringComparison.Ordinal));
        Assert.Contains(sink.Messages, m => m.Contains("[UpdateVm] Update package downloaded and staged", StringComparison.Ordinal));
        Assert.Contains(sink.Messages, m => m.Contains("[UpdateVm] Update helper started", StringComparison.Ordinal));
    }

    [AvaloniaTheory]
    [InlineData("2.53.2", true, 0, 0)]
    [InlineData("2.53.2", false, 1, 0)]
    [InlineData("2.53.3-r2", true, 1, 1)]
    public async Task HistoryRollback_ChecksTheSelectedVersionAndRechecksPinsBeforeRestart(
        string version, bool pinnedInitially, int downloads, int installs)
    {
        var row = new VlessServerEntry { Protocol = "hysteria2", Server = "edge.invalid" };
        var pin = new string('a', 64);
        if (pinnedInitially) row.HysteriaSpkiSha256 = pin;
        var live = new AppSettings();
        live.Vless.Servers.Add(row);
        live.Update.Channel = "experimental";
        var source = new FakeUpdateSource
        {
            CandidateReleases = [SampleInfo(version) with { IsPrerelease = version.Contains('-') }],
            DownloadHandler = _ =>
            {
                row.HysteriaSpkiSha256 = pin;
                return Task.FromResult("staged");
            },
        };
        var restarts = 0;
        var exits = 0;
        var vm = new UpdateNotificationViewModel(live.Update, DefaultLogger(), source, _ => exits++)
        {
            ActiveConfigIncompatibility = target => RollbackConfigCompatibility.CheckActiveConfig(live, target),
            ReserveRestart = () => { restarts++; return _ => { }; },
        };
        await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
        vm.StableVersions[1].SelectCommand.Execute(null);
        await vm.ConfirmRollbackCommand.ExecuteAsync(null);
        if (installs == 0)
        {
            Assert.Contains("Hysteria2", vm.Message);
            Assert.False(vm.IsDownloading);
            await vm.DownloadAndApplyCommand.ExecuteAsync(null);
        }

        Assert.Equal(downloads, source.DownloadCallCount);
        Assert.Equal(installs, restarts);
        Assert.Equal(installs, source.ApplyCallCount);
        Assert.Equal(installs, exits);
    }

    [AvaloniaTheory]
    [InlineData(0, 0, false)]
    [InlineData(0, 0, true)]
    [InlineData(-1, -1, false)]
    [InlineData(2, 2, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, false)]
    public async Task DpkgOwnership_IsCheckedBeforeDownloadAndBeforeStoppingVpn(
        int firstExit, int finalExit, bool rollback)
    {
        var source = new FakeUpdateSource
        {
            CheckResult = SampleInfo("2.54.0"),
            StableReleases = [SampleInfo("2.53.2")],
        };
        var queries = new List<string>();
        var restarts = 0;
        var exits = 0;
        var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), source, _ => exits++)
        {
            CheckInstallationAsync = _ =>
            {
                UpdateChecker.EnsureLinuxSelfUpdateAllowed("/opt/vpnrouter", path =>
                {
                    queries.Add(path);
                    return queries.Count == 1 ? firstExit : finalExit;
                });
                return Task.CompletedTask;
            },
            ReserveRestart = () => { restarts++; return _ => { }; },
        };
        if (rollback)
        {
            await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
            vm.StableVersions[1].SelectCommand.Execute(null);
            await vm.ConfirmRollbackCommand.ExecuteAsync(null);
        }
        else
        {
            await vm.CheckManuallyCommand.ExecuteAsync(null);
            await vm.DownloadAndApplyCommand.ExecuteAsync(null);
        }

        var allowed = firstExit == 1 && finalExit == 1;
        Assert.Equal(firstExit == 1 ? 2 : 1, queries.Count);
        Assert.All(queries, path => Assert.Equal(Path.Combine("/opt/vpnrouter", "VPNRouter.App"), path));
        Assert.Equal(firstExit == 1 ? 1 : 0, source.DownloadCallCount);
        Assert.Equal(allowed ? 1 : 0, restarts);
        Assert.Equal(allowed ? 1 : 0, source.ApplyCallCount);
        Assert.Equal(allowed ? 1 : 0, exits);
        if (!allowed)
        {
            Assert.True(vm.IsVisible);
            Assert.False(vm.IsDownloading);
            Assert.Contains("dpkg", vm.Message);
            if (finalExit == 0) Assert.Contains("apt install --only-upgrade vpnrouter", vm.Message);
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChannelChange_DuringDownload_StopsBeforeRestartEvenIfTheChannelChangesBack(bool switchBack)
    {
        var settings = DefaultSettings();
        settings.Channel = "experimental";
        var download = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeUpdateSource
        {
            CheckResult = SampleInfo("2.54.0-r4") with { IsPrerelease = true },
            DownloadHandler = _ => download.Task,
        };
        var restarts = 0;
        var exits = 0;
        var vm = new UpdateNotificationViewModel(settings, DefaultLogger(), source, _ => exits++)
        {
            ReserveRestart = () => { restarts++; return _ => { }; },
        };
        await vm.CheckManuallyCommand.ExecuteAsync(null);
        var apply = vm.DownloadAndApplyCommand.ExecuteAsync(null);
        Assert.Equal(1, source.DownloadCallCount);
        settings.Channel = "stable";
        vm.InvalidateChannel();
        if (switchBack)
        {
            settings.Channel = "experimental";
            vm.InvalidateChannel();
        }
        download.SetResult("staged");
        await apply.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await vm.DownloadAndApplyCommand.ExecuteAsync(null);

        Assert.False(vm.IsDownloading);
        Assert.False(vm.IsVisible);
        Assert.Equal(UpdateNotificationViewModel.UpdateCheckState.Default, vm.CheckState);
        Assert.Equal(1, source.DownloadCallCount);
        Assert.Equal(0, restarts);
        Assert.Equal(0, source.ApplyCallCount);
        Assert.Equal(0, exits);
    }

    [AvaloniaFact]
    public async Task SettingsReload_DuringFinalInstallationCheck_RechecksTheLiveChannelBeforeRestart()
    {
        var live = new UpdateSettings { Channel = "experimental" };
        var source = new FakeUpdateSource { CheckResult = SampleInfo("2.54.0-r4") with { IsPrerelease = true } };
        var preflight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        var restarts = 0;
        var vm = new UpdateNotificationViewModel(live, DefaultLogger(), source, _ => { })
        {
            CurrentSettings = () => live,
            CheckInstallationAsync = _ => ++checks == 1 ? Task.CompletedTask : preflight.Task,
            ReserveRestart = () => { restarts++; return _ => { }; },
        };
        await vm.CheckManuallyCommand.ExecuteAsync(null);
        var apply = vm.DownloadAndApplyCommand.ExecuteAsync(null);
        Assert.Equal(2, checks);
        live = DefaultSettings();
        preflight.SetResult();
        await apply.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(vm.IsDownloading);
        Assert.False(vm.IsVisible);
        Assert.Empty(vm.Message);
        Assert.Equal(0, restarts);
        Assert.Equal(0, source.ApplyCallCount);
    }

    [AvaloniaFact]
    public async Task ConfirmRollback_ConcurrentStartupCheck_DoesNotSwapApplyMetadata()
    {
        var older = SampleInfo("2.49.2");
        var newer = SampleInfo("2.50.0");
        var downloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeUpdateSource
        {
            StableReleases = new[] { older },
            CheckResult = newer,
            DownloadHandler = async _ =>
            {
                downloadStarted.SetResult();
                await releaseDownload.Task;
                return "staged-old";
            },
        };
        var vm = new UpdateNotificationViewModel(
            DefaultSettings(), DefaultLogger(), fake, _ => { });
        await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
        vm.StableVersions[1].SelectCommand.Execute(null);

        var confirm = vm.ConfirmRollbackCommand.ExecuteAsync(null);
        await downloadStarted.Task;
        await vm.CheckOnStartupAsync();
        releaseDownload.SetResult();
        await confirm;

        Assert.Same(older, fake.LastDownloadInfo);
        Assert.Same(older, fake.LastApplyInfo);
    }

    [AvaloniaFact]
    public async Task VersionHistory_OpenDuringLanguageSwitch_RecomputesMessage()
    {
        var previousLanguage = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            VPNRouter.App.Localization.Strings.Lang = "en";
            var fake = new FakeUpdateSource { StableReleases = new[] { SampleInfo("2.49.2") } };
            var vm = new UpdateNotificationViewModel(DefaultSettings(), DefaultLogger(), fake);
            await vm.ToggleVersionHistoryCommand.ExecuteAsync(null);
            var english = vm.VersionHistoryMessage;

            VPNRouter.App.Localization.Strings.Lang = "ru";
            vm.NotifyLangChanged();

            Assert.NotEqual(english, vm.VersionHistoryMessage);
            Assert.Equal(VPNRouter.App.Localization.Strings.RollbackSafetyHint, vm.VersionHistoryMessage);
        }
        finally
        {
            VPNRouter.App.Localization.Strings.Lang = previousLanguage;
        }
    }

    private sealed class InMemoryLogSink : Serilog.Core.ILogEventSink
    {
        public List<string> Messages { get; } = new();
        public void Emit(Serilog.Events.LogEvent logEvent) => Messages.Add(logEvent.RenderMessage());
    }
}
