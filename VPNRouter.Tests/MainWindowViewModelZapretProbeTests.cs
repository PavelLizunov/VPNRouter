#nullable enable

#if PLATFORM_WINDOWS
using System.Net;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class MainWindowViewModelZapretProbeTests : IDisposable
{
    private const int FakeWinwsPid = 4242;

    private const string StrategyArgs = "--wf-tcp=443 --tag=\"{0}\"";

    private readonly string _originalDataDir;

    private readonly string _tempDataDir;

    private readonly string _originalLang;

    private readonly Func<ZapretManager, IProgress<ZapretAutoStrategy.StrategyProgress>?, Serilog.ILogger?, CancellationToken,
        Task<ZapretAutoStrategy.StrategySweepResult>> _originalProbe;

    private readonly FakeProcessRunner _runner = new();

    private readonly FakeProcessHandle _handle = new(FakeWinwsPid);

    private readonly InMemorySettingsStore _store = new();

    private readonly Func<bool> _originalAnyWinws = ZapretAutoStrategy.AnyWinwsRunning;

    private readonly Func<HttpMessageHandler> _originalHandler = ZapretAutoStrategy.CreateHandler;

    private readonly List<MainWindowViewModel> _models = new();

    private Func<ZapretManager, IProgress<ZapretAutoStrategy.StrategyProgress>?, CancellationToken,
        Task<ZapretAutoStrategy.StrategySweepResult>>? _probeImpl;

    private int _probeCalls;

    public MainWindowViewModelZapretProbeTests()
    {
        _originalDataDir = AppPaths.DataDir;
        _originalLang = VPNRouter.App.Localization.Strings.Lang;
        _originalProbe = MainWindowViewModel.InstalledProbe;
        SetProbeResponse(HttpStatusCode.ServiceUnavailable);
        ZapretAutoStrategy.AnyWinwsRunning = () => false;
        _tempDataDir = Path.Combine(Path.GetTempPath(), $"vpnrouter-vm-zapret-probe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDataDir);
        AppPaths.OverrideDataDir(_tempDataDir);

        _runner.OnStart(_ => true, _ => _handle);
        MainWindowViewModel.InstalledProbe = (manager, progress, _, ct) =>
        {
            Interlocked.Increment(ref _probeCalls);
            if (_probeImpl is null)
                throw new InvalidOperationException("the sweep was not expected to run in this test");
            return _probeImpl(manager, progress, ct);
        };
    }

    public void Dispose()
    {
        MainWindowViewModel.InstalledProbe = _originalProbe;
        ZapretAutoStrategy.AnyWinwsRunning = _originalAnyWinws;
        VPNRouter.App.Localization.Strings.Lang = _originalLang;
        foreach (var vm in _models)
        {
            try { vm.Dispose(); }
            catch { }
        }
        ZapretAutoStrategy.CreateHandler = _originalHandler;
        AppPaths.OverrideDataDir(_originalDataDir);
        try { Directory.Delete(_tempDataDir, recursive: true); }
        catch { }
    }

    // ---- fixture helpers --------------------------------------------------------------------------
    private static string ZapretPath(params string[] parts) =>
        Path.Combine(new[] { ZapretUpdater.ZapretDir }.Concat(parts).ToArray());

    private static void WriteZapretFile(string content, params string[] parts)
    {
        var path = ZapretPath(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static void WriteStrategy(string name) =>
        WriteZapretFile(
            $"start \"\" \"%BIN%winws.exe\" {string.Format(StrategyArgs, name)}", name + ".bat");

    private static Task InstallZapretFixtureAsync() =>
        new ZapretUpdater(Serilog.Log.Logger, ZapretUpdaterDownloadTests.ReleaseForGuiUpdate(validPackage: true))
            .DownloadAndExtractAsync(TestContext.Current.CancellationToken);

    private MainWindowViewModel NewVm(params string[] strategyNames) => NewVm(true, strategyNames);

    private MainWindowViewModel NewVm(bool installed, params string[] strategyNames)
    {
        if (installed) WriteZapretFile("stub winws for tests", "bin", "winws.exe");
        foreach (var name in strategyNames) WriteStrategy(name);

        var vm = new MainWindowViewModel(_store);
        _models.Add(vm);
        vm.IsRussian = false;
        VPNRouter.App.Localization.Strings.Lang = "en";
        SetField(vm, "_zapret", new ZapretManager(logger: null, runner: _runner));
        return vm;
    }

    private static Task Run(MainWindowViewModel vm)
    {
        var method = typeof(MainWindowViewModel).GetMethod(
            "ProbeAndStartZapretAsync", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return (Task)method!.Invoke(vm, [false])!;
    }

    private static void SetField(MainWindowViewModel vm, string name, object? value)
    {
        var field = typeof(MainWindowViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field!.SetValue(vm, value);
    }

    private static T? GetField<T>(MainWindowViewModel vm, string name)
    {
        var field = typeof(MainWindowViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (T?)field!.GetValue(vm);
    }

    private static ZapretAutoStrategy.StrategySweepResult Sweep(
        string? winner,
        string? diagnostic = null,
        IReadOnlyDictionary<string, ZapretStrategyTestResult>? perStrategy = null,
        string? probeLogPath = null) =>
        new(winner, 1, 1, diagnostic, perStrategy, probeLogPath);

    private void SweepReturns(ZapretAutoStrategy.StrategySweepResult result) =>
        _probeImpl = (_, _, _) => Task.FromResult(result);

    private static void SetProbeResponse(HttpStatusCode status) =>
        ZapretAutoStrategy.CreateHandler = () => new ZapretTestHandler(_ => status);

    // ---- seam ---------------------------------------------------------------------------------------
    [AvaloniaFact]
    public async Task OtherRunningHelper_ReportsConflictWithoutStartingOrStoppingAnyProcess()
    {
        var vm = NewVm("general");
        ZapretAutoStrategy.AnyWinwsRunning = () => true;
        await Run(vm);
        Assert.Equal(VPNRouter.Core.Localization.Strings.ZapretOtherHelper, vm.ZapretStatus);
        Assert.False(vm.ZapretEnabled);
        Assert.Empty(_runner.StartCalls);
        Assert.Equal(0, _handle.KillCallCount);
        Assert.Equal(0, _probeCalls);
    }

    // ---- state while the sweep runs -----------------------------------------------------------------
    // ---- a winner --------------------------------------------------------------------------------------
    // ---- no winner -----------------------------------------------------------------------------------------
    [AvaloniaFact]
    public async Task CancelCommand_WithUnconfirmedTrialExit_KeepsStopPendingUntilExitIsConfirmed()
    {
        var vm = NewVm("general", "general (ALT)");
        _probeImpl = (manager, progress, ct) =>
            ZapretAutoStrategy.ProbeInstalledStrategiesAsync(manager, progress, null, TimeSpan.Zero, ct);
        ZapretAutoStrategy.CreateHandler = () => new ZapretTestHandler(_ =>
        {
            _handle.ExitQueryUnavailable = true;
            vm.CancelZapretProbeCommand.Execute(null);
            return HttpStatusCode.OK;
        });

        try
        {
            await Run(vm);
            vm.SyncZapretWithRuntime(zapretRunning: false);

            Assert.False(vm.IsZapretProbing);
            Assert.False(vm.ZapretEnabled);
            Assert.False(vm.IsZapretFallback);
            Assert.Equal(VPNRouter.Core.Localization.Strings.ZapretStopPending, vm.ZapretStatus);
            Assert.Equal(vm.ZapretStatus, vm.ZapretBadgeTooltip);
            Assert.Equal(Strings.ZapretOneTapStopButton, vm.LblZapretMagicButton);
            Assert.Equal(0, _handle.DisposeCallCount);
            Assert.Single(_runner.StartCalls);
            Assert.Null(ZapretProbeCache.TryLoad());
        }
        finally
        {
            _handle.SignalExit(0);
            _handle.ExitQueryUnavailable = false;
        }

        vm.SyncZapretWithRuntime(zapretRunning: false);
        Assert.Equal(Strings.Stopped, vm.ZapretStatus);
        Assert.Equal(Strings.ZapretOneTapStartButton, vm.LblZapretMagicButton);
    }

    // ---- the cache ------------------------------------------------------------------------------------------
    [AvaloniaFact]
    public async Task RuntimeSync_ClearsOnlyAConfirmedOwnedExitAndKeepsTheServiceRuntimeRunning()
    {
        var vm = NewVm("general");
        await vm.StartZapretWithSelectedStrategyCommand.ExecuteAsync(null);
        _handle.ExitQueryUnavailable = true;
        vm.SyncZapretWithRuntime(zapretRunning: false);
        Assert.True(vm.ZapretEnabled);

        _handle.SignalExit(0);
        _handle.ExitQueryUnavailable = false;
        vm.IsZapretProbing = true;
        vm.SyncZapretWithRuntime(zapretRunning: false);
        Assert.True(vm.ZapretEnabled);

        vm.IsZapretProbing = false;
        vm.SyncZapretWithRuntime(zapretRunning: true);
        Assert.False(vm.ZapretEnabled);
        Assert.Equal(Strings.Stopped, vm.ZapretStatus);
        Assert.Equal(ComponentRuntimeStatus.Running, vm.ZapretRuntimeStatus);
        Assert.Equal(0, _handle.KillCallCount);

        vm.ZapretEnabled = true;
        vm.SyncZapretWithRuntime(zapretRunning: true);
        Assert.True(vm.ZapretEnabled);
        Assert.Equal(ComponentRuntimeStatus.Running, vm.ZapretRuntimeStatus);
    }

    [AvaloniaFact]
    public async Task DriverConflictPreservesCurrentStrategyOnManualRestartAndFreshProbe()
    {
        var vm = NewVm("general");
        bool conflict = false;
        var manager = new ZapretManager(runner: _runner) { HasDriverConflict = () => conflict };
        SetField(vm, "_zapret", manager);
        manager.Start("--wf-tcp=443");
        vm.ZapretStrategyIndex = vm.ZapretStrategies.IndexOf("general");
        vm.ZapretWinningStrategy = "previous";
        vm.ZapretEnabled = true;
        conflict = true;

        await vm.StartZapretWithSelectedStrategyCommand.ExecuteAsync(null);
        await vm.ForceFreshProbeCommand.ExecuteAsync(null);

        Assert.Single(_runner.StartCalls);
        Assert.Equal(0, _handle.KillCallCount);
        Assert.Equal(0, _probeCalls);
        Assert.True(vm.ZapretEnabled);
        Assert.Equal("previous", vm.ZapretWinningStrategy);
        Assert.Equal(VPNRouter.Core.Localization.Strings.ZapretServiceOutcome(ZapretActions.ServiceApply.Conflict), vm.ZapretStatus);
    }

    [AvaloniaTheory]
    [InlineData("lock")]
    [InlineData("driver")]
    [InlineData("late-driver")]
    [InlineData("invalid-package")]
    [InlineData("stop")]
    [InlineData("success")]
    public async Task UpdateCommandStopsOnlyAtVerifiedPublication(string scenario)
    {
        var vm = NewVm("general");
        var conflict = false;
        var checks = 0;
        var manager = new ZapretManager(runner: _runner)
        {
            HasDriverConflict = () => conflict || scenario == "late-driver" && ++checks >= 3
        };
        SetField(vm, "_zapret", manager);
        manager.Start("--wf-tcp=443");
        vm.ZapretEnabled = true;
        vm.ZapretWinningStrategy = "general";
        WriteZapretFile("old", "version.txt");
        var http = ZapretUpdaterDownloadTests.ReleaseForGuiUpdate(scenario != "invalid-package");
        vm.CreateZapretUpdater = logger => new ZapretUpdater(logger, http);
        conflict = scenario == "driver";
        _handle.RefuseKill = scenario == "stop";
        using var pin = scenario == "lock" ? ZapretRuntimeDirectory.LockInstallation(ZapretRuntimeDirectory.Root) : null;
        try
        {
            await vm.UpdateZapretCommand.ExecuteAsync(null);
            if (scenario == "success")
            {
                Assert.False(vm.ZapretEnabled);
                Assert.Equal(1, _handle.DisposeCallCount);
                Assert.Equal("1.10.4", ZapretUpdater.GetLocalVersion());
            }
            else
            {
                Assert.True(vm.ZapretEnabled);
                Assert.Equal("general", vm.ZapretWinningStrategy);
                Assert.Equal(_handle.Pid, manager.Pid);
                Assert.Equal(0, _handle.DisposeCallCount);
                Assert.Equal("old", ZapretUpdater.GetLocalVersion());
                if (scenario == "driver") Assert.Empty(http.SentRequests);
            }
            Assert.Equal(scenario is "stop" or "success" ? 1 : 0, _handle.KillCallCount);
        }
        finally { _handle.RefuseKill = false; }
    }

    [AvaloniaTheory]
    [InlineData("1.10.4", false)]
    [InlineData("v1.10.4", false)]
    [InlineData("v2.0.0", false)]
    [InlineData(null, false)]
    [InlineData("1.9.7b", true)]
    [InlineData("1.9.7b", false)]
    public async Task OneClickProbesInstalledPackageAndOnlyUpdatesOlderVersionsWhenEnabled(string? localVersion, bool shouldUpdate)
    {
        await InstallZapretFixtureAsync();
        var vm = NewVm(installed: false);
        if (localVersion == null) File.Delete(ZapretUpdater.VersionFilePath);
        else WriteZapretFile(localVersion, "version.txt");
        vm.ZapretAutoUpdateCheck = shouldUpdate;
        vm.DiscordHostsInstalled = true;
        vm.FlowsealHostsInstalled = true;
        SweepReturns(Sweep(null));
        var http = ZapretUpdaterDownloadTests.ReleaseForGuiUpdate(validPackage: true);
        int updaterCreations = 0;
        vm.CreateZapretUpdater = logger =>
        {
            updaterCreations++;
            return new ZapretUpdater(logger, http);
        };

        // A fresh cache entry exposes the old latest-release decision without contacting GitHub.
        Directory.CreateDirectory(AppPaths.CacheDir);
        var cachedLatest = new Dictionary<string, RemoteVersionCacheEntry>
        {
            ["Flowseal/zapret-discord-youtube"] = new() { LatestTag = "2.0.0", LastCheckUtc = DateTime.UtcNow },
        };
        File.WriteAllText(Path.Combine(AppPaths.CacheDir, "remote_versions.json"), JsonSerializer.Serialize(cachedLatest));

        await vm.ZapretOneClickCommand.ExecuteAsync(null);

        Assert.Equal(1, _probeCalls);
        Assert.Equal(shouldUpdate ? 1 : 0, updaterCreations);
        Assert.Equal(updaterCreations, http.SentRequests.Count);
        Assert.Equal(updaterCreations, http.SentStreamingRequests.Count);
        Assert.Equal(shouldUpdate ? "1.10.4" : localVersion, ZapretUpdater.GetLocalVersion());
    }

    [AvaloniaTheory]
    [InlineData("WinDivert.dll")]
    [InlineData("winws.exe")]
    public async Task OneClickRepairsDamagedCurrentPackageWithAutomaticUpdatesOff(string component)
    {
        await InstallZapretFixtureAsync();
        var vm = NewVm(installed: false);
        vm.ZapretAutoUpdateCheck = false;
        vm.DiscordHostsInstalled = vm.FlowsealHostsInstalled = true;
        var missing = ZapretPath("bin", component);
        File.Delete(missing);
        var http = ZapretUpdaterDownloadTests.ReleaseForGuiUpdate(validPackage: true);
        vm.CreateZapretUpdater = logger => new ZapretUpdater(logger, http);
        SweepReturns(Sweep(null));

        await vm.ZapretOneClickCommand.ExecuteAsync(null);

        Assert.Single(http.SentStreamingRequests);
        Assert.Equal(1, _probeCalls);
        Assert.Equal("1.10.4", ZapretUpdater.GetLocalVersion());
        Assert.True(File.Exists(missing));
        Assert.False(ZapretActions.IsAutoUpdateCheckEnabled());
        Assert.False(vm.ZapretAutoUpdateCheck);
    }

    [AvaloniaTheory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(true, true, 0)]
    public async Task OneClickOnUnavailableReleaseOnlyProbesAnInstalledPackageWithoutDriverConflict(
        bool installed, bool driverConflict, int expectedProbes)
    {
        if (installed) await InstallZapretFixtureAsync();
        var vm = NewVm(installed: false);
        if (installed) WriteZapretFile("1.9.7b", "version.txt");
        vm.DiscordHostsInstalled = true;
        vm.FlowsealHostsInstalled = true;
        SetField(vm, "_zapret", new ZapretManager(runner: _runner) { HasDriverConflict = () => driverConflict });
        SweepReturns(Sweep(null));
        var http = new FakeHttpClient().Setup("/releases/tags/1.10.4", "{}", statusCode: 404);
        vm.CreateZapretUpdater = logger => new ZapretUpdater(logger, http);

        await vm.ZapretOneClickCommand.ExecuteAsync(null);

        if (driverConflict) Assert.Empty(http.SentRequests);
        else Assert.NotEmpty(http.SentRequests);
        Assert.Empty(http.SentStreamingRequests);
        Assert.Equal(expectedProbes, _probeCalls);
        Assert.Equal(installed ? "1.9.7b" : null, ZapretUpdater.GetLocalVersion());
    }

    [AvaloniaTheory]
    [InlineData(true, "Download already in progress — wait for it to finish.")]
    [InlineData(false, "No ZIP asset with the expected name was found in the Flowseal release.")]
    public async Task OneClickReturnsWithoutWaitingWhenAnExternalLockAppearsAfterSelection(bool validMetadata, string expectedStatus)
    {
        await InstallZapretFixtureAsync();
        var vm = NewVm(installed: false);
        WriteZapretFile("1.9.7b", "version.txt");
        vm.DiscordHostsInstalled = true;
        vm.FlowsealHostsInstalled = true;
        var http = validMetadata ? ZapretUpdaterDownloadTests.ReleaseForGuiUpdate(validPackage: true)
            : new FakeHttpClient().Setup("/releases/tags/1.10.4", """{"tag_name":"1.10.4","assets":[]}""");
        FileStream? otherInstaller = null;
        vm.CreateZapretUpdater = logger =>
        {
            var updater = new ZapretUpdater(logger, http);
            updater.StatusChanged += status =>
            {
                if (status == "Fetching release info...")
                    otherInstaller = File.Open(Path.Combine(ZapretRuntimeDirectory.Root, "install.lock"),
                        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            };
            return updater;
        };

        var originalObserver = ZapretRuntimeDirectory.TestLockContended;
        // Release the lock if a regression enters the retry loop, so the test fails promptly.
        ZapretRuntimeDirectory.TestLockContended = () => Interlocked.Exchange(ref otherInstaller, null)?.Dispose();
        try
        {
            await vm.ZapretOneClickCommand.ExecuteAsync(null);

            Assert.NotNull(otherInstaller);
            Assert.Equal(expectedStatus, vm.ZapretStatus);
            Assert.Single(http.SentRequests);
            Assert.Empty(http.SentStreamingRequests);
            Assert.Equal(0, _probeCalls);
            Assert.Empty(_runner.StartCalls);
        }
        finally
        {
            otherInstaller?.Dispose();
            ZapretRuntimeDirectory.TestLockContended = originalObserver;
        }
        Assert.Null(ZapretActions.GetConfiguredGameFilterMode());
        Assert.Equal("1.9.7b", ZapretUpdater.GetLocalVersion());
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task UpdateAndOneClickRetainTheProtectedWinws2Package(bool oneClick, bool hasWinws)
    {
        var vm = NewVm(installed: hasWinws);
        WriteZapretFile("incompatible binary fixture", "bin", "winws2.exe");
        WriteZapretFile("2.0.0", "version.txt");
        WriteZapretFile("existing list", "lists", "list-general-user.txt");
        vm.DiscordHostsInstalled = true;
        vm.FlowsealHostsInstalled = true;
        vm.CreateZapretUpdater = logger => new ZapretUpdater(logger, ZapretUpdaterDownloadTests.ReleaseForGuiUpdate(validPackage: true));

        await (oneClick ? vm.ZapretOneClickCommand : vm.UpdateZapretCommand).ExecuteAsync(null);

        Assert.Contains("winws2.exe", vm.ZapretStatus);
        Assert.Equal("2.0.0", ZapretUpdater.GetLocalVersion());
        Assert.Equal("incompatible binary fixture", File.ReadAllText(ZapretPath("bin", "winws2.exe")));
        Assert.Equal("existing list", File.ReadAllText(ZapretPath("lists", "list-general-user.txt")));
        if (hasWinws) Assert.Equal("stub winws for tests", File.ReadAllText(ZapretUpdater.WinwsExePath));
        else Assert.False(File.Exists(ZapretUpdater.WinwsExePath));
        Assert.False(Directory.Exists(ZapretUpdater.PackageDisplayPath + ".previous"));
        Assert.Null(ZapretActions.GetConfiguredGameFilterMode());
        Assert.Equal(0, _probeCalls);
        Assert.Empty(_runner.StartCalls);
    }

    [AvaloniaFact]
    public void FailedPackageReplacementRestartsThePreviouslySelectedInstalledStrategy()
    {
        var vm = NewVm("general");
        var second = new FakeProcessHandle(3277);
        var handles = new Queue<FakeProcessHandle>(new[] { _handle, second });
        var runner = new FakeProcessRunner().OnStart(_ => true, _ => handles.Dequeue());
        var manager = new ZapretManager(runner: runner) { HasDriverConflict = () => false };
        SetField(vm, "_zapret", manager);
        var bat = ZapretPath("general.bat");
        manager.StartFromBat(bat, "unused");
        WriteZapretFile("previous", "version.txt");
        var staged = Directory.CreateDirectory(Path.Combine(ZapretRuntimeDirectory.Root, "staged")).FullName;
        using var pin = ZapretRuntimeDirectory.LockInstallation(ZapretRuntimeDirectory.Root);
        Assert.Throws<IOException>(() => ZapretUpdater.PublishVerifiedPackage(staged, () =>
        {
            Assert.False(manager.HasOwnedProcess);
            Assert.False(File.Exists(bat));
            throw new IOException("fixture publication failure");
        }, manager));

        Assert.Equal("previous", ZapretUpdater.GetLocalVersion());
        Assert.Equal(second.Pid, manager.Pid);
        Assert.Equal(1, _handle.DisposeCallCount);
        Assert.Equal(runner.StartCalls[0].Arguments.ToArray(), runner.StartCalls[1].Arguments.ToArray());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestartMenusRefuseBeforeLaunchResetAndExitAndCanRetry(bool reset)
    {
        var vm = NewVm("general");
        var manager = GetField<ZapretManager>(vm, "_zapret")!;
        manager.Start("--wf-tcp=443");
        var settings = _store.Load();
        settings.App.ZapretStrategy = "keep-until-reset";
        _store.Save(settings);
        int launches = 0, exits = 0;
        vm.LaunchRestart = info =>
        {
            Assert.Equal(!reset, info.ArgumentList.Contains("--safe"));
            Assert.False(manager.HasOwnedProcess);
            launches++;
        };
        vm.ExitAfterMenuRestart = _ => exits++;
        void Restart()
        {
            if (!reset) vm.RestartInSafeModeCommand.Execute(null);
            else
            {
                vm.ResetConfigCommand.Execute(null);
                vm.ResetConfigCommand.Execute(null);
            }
        }
        _handle.RefuseKill = true;
        try
        {
            Restart();
            Assert.Equal((0, 0), (launches, exits));
            Assert.Equal("keep-until-reset", _store.Load().App.ZapretStrategy);
            Assert.Equal(_handle.Pid, manager.Pid);
        }
        finally { _handle.RefuseKill = false; }
        Restart();
        Assert.Equal((1, 1), (launches, exits));
        Assert.Equal(!reset, _store.Load().App.ZapretStrategy == "keep-until-reset");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppUpdateRequiresOwnedStopAndRestoresStrategyWhenApplyFails(bool installStarts)
    {
        WriteZapretFile("stub", "bin", "winws.exe");
        var source = new FakeUpdateSource
        {
            CheckResult = new("99.0.0", "https://example.test/release", "app.zip", "https://example.test/app.zip",
                42, new string('a', 64), false, "fixture"),
            ApplyReturnValue = installStarts
        };
        int exits = 0;
        var vm = new MainWindowViewModel(_store, logger: null, updateSource: source, exitApplication: _ => exits++);
        _models.Add(vm);
        var restored = new FakeProcessHandle(3276);
        var handles = new Queue<FakeProcessHandle>(new[] { _handle, restored });
        var runner = new FakeProcessRunner().OnStart(_ => true, _ => handles.Dequeue());
        var manager = new ZapretManager(runner: runner) { HasDriverConflict = () => false };
        SetField(vm, "_zapret", manager);
        manager.Start("--wf-tcp=443");
        vm.ZapretEnabled = true;
        await vm.UpdateVm.CheckManuallyCommand.ExecuteAsync(null);
        _handle.RefuseKill = true;
        try
        {
            await vm.UpdateVm.DownloadAndApplyCommand.ExecuteAsync(null);
            Assert.Equal(0, source.ApplyCallCount);
            Assert.False(vm.UpdateVm.IsDownloading);
            Assert.Equal(0, exits);
            Assert.Equal(_handle.Pid, manager.Pid);
        }
        finally { _handle.RefuseKill = false; }

        await vm.UpdateVm.DownloadAndApplyCommand.ExecuteAsync(null);
        Assert.Equal(1, source.ApplyCallCount);
        Assert.Equal(installStarts ? 1 : 0, exits);
        Assert.Equal(1, _handle.DisposeCallCount);
        if (installStarts) Assert.False(manager.HasOwnedProcess);
        else
        {
            Assert.Equal(restored.Pid, manager.Pid);
            Assert.Equal(runner.StartCalls[0].Arguments.ToArray(), runner.StartCalls[1].Arguments.ToArray());
        }
    }

    [AvaloniaFact]
    public async Task BusyInstallationPreservesTheRunningStrategyOnFreshProbe()
    {
        var vm = NewVm("general");
        var manager = GetField<ZapretManager>(vm, "_zapret")!;
        manager.Start("--wf-tcp=443");
        vm.ZapretWinningStrategy = "previous";
        vm.ZapretEnabled = true;
        using var pin = ZapretRuntimeDirectory.LockInstallation(ZapretRuntimeDirectory.Root);

        await vm.ForceFreshProbeCommand.ExecuteAsync(null);

        Assert.Equal(0, _probeCalls);
        Assert.Equal(0, _handle.KillCallCount);
        Assert.Equal(_handle.Pid, manager.Pid);
        Assert.True(vm.ZapretEnabled);
        Assert.Equal("previous", vm.ZapretWinningStrategy);
        Assert.False(vm.IsZapretProbing);
        Assert.StartsWith("Error:", vm.ZapretStatus);
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void QuitOrDisposeKeepsUnconfirmedHandleUntilExplicitRetry(bool dispose, bool unknown)
    {
        var vm = NewVm("general");
        var manager = GetField<ZapretManager>(vm, "_zapret")!;
        manager.Start("--wf-tcp=443");
        var shutdowns = 0;
        vm.RequestDesktopShutdown = () => shutdowns++;
        _handle.RefuseKill = !unknown;
        _handle.ExitQueryUnavailable = unknown;
        try
        {
            if (dispose) Assert.Throws<InvalidOperationException>(vm.Dispose);
            else vm.QuitCommand.Execute(null);

            Assert.Same(manager, GetField<ZapretManager>(vm, "_zapret"));
            Assert.True(manager.HasOwnedProcess);
            if (unknown) Assert.Null(manager.Pid);
            Assert.Equal(0, _handle.DisposeCallCount);
            Assert.Equal(unknown ? 0 : 1, _handle.KillCallCount);
            Assert.Equal(0, shutdowns);
            Assert.False(vm.IsShutdownPrepared);
            Assert.Equal(VPNRouter.Core.Localization.Strings.ZapretQuitPending, vm.StatusText);
        }
        finally
        {
            _handle.RefuseKill = _handle.ExitQueryUnavailable = false;
        }

        if (dispose) vm.Dispose();
        else vm.QuitCommand.Execute(null);
        Assert.Null(GetField<ZapretManager>(vm, "_zapret"));
        Assert.Equal(1, _handle.DisposeCallCount);
        Assert.True(vm.IsShutdownPrepared);
        Assert.Equal(dispose ? 0 : 1, shutdowns);
    }

    [AvaloniaFact]
    public async Task QuitDuringProbeCancelsBeforeAllowingShutdownOnRetry()
    {
        var vm = NewVm("general");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _probeImpl = async (_, _, ct) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return Sweep(null);
        };
        var shutdowns = 0;
        vm.RequestDesktopShutdown = () => shutdowns++;
        var probe = vm.ForceFreshProbeCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);

        vm.QuitCommand.Execute(null);
        Assert.Equal(0, shutdowns);
        await probe;
        Assert.False(vm.IsZapretProbing);
        vm.QuitCommand.Execute(null);
        Assert.Equal(1, shutdowns);
    }

    [AvaloniaFact]
    public void RefreshIpSetModeFromDisk_DoesNotOverwriteLoadedListOnReadErrorOrAnyReturn()
    {
        const string expectedList = "1.2.3.4/32\n5.6.7.8/32\n";
        WriteZapretFile(expectedList, "lists", "ipset-all.txt");
        var ipsetPath = ZapretPath("lists", "ipset-all.txt");
        var backupPath = ipsetPath + ".backup";
        var vm = NewVm("general");
        Assert.Equal((int)ZapretActions.IpSetMode.Loaded, vm.IpSetModeIndex);

        // Even if a read-back yields Any, refreshing the UI property must not write to disk.
        vm.RefreshIpSetModeFromDisk(() => ZapretActions.IpSetMode.Any);
        Assert.Equal(expectedList, File.ReadAllText(ipsetPath));
        Assert.False(File.Exists(backupPath));
        Assert.Equal(ZapretActions.IpSetMode.Loaded, ZapretActions.GetIpSetMode());

        // Restore Loaded in UI and simulate a real locked-file read failure on disk.
        vm.RefreshIpSetModeFromDisk(() => ZapretActions.IpSetMode.Loaded);
        using (new FileStream(ipsetPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(ZapretActions.TryGetIpSetMode(out _));
            vm.RefreshIpSetModeFromDisk();
            Assert.Equal((int)ZapretActions.IpSetMode.Loaded, vm.IpSetModeIndex);
        }
        Assert.Equal(expectedList, File.ReadAllText(ipsetPath));
        Assert.False(File.Exists(backupPath));
        Assert.Equal(ZapretActions.IpSetMode.Loaded, ZapretActions.GetIpSetMode());

        // Explicit user changes via the bound property must still persist to disk.
        vm.IpSetModeIndex = (int)ZapretActions.IpSetMode.None;
        Assert.Equal(ZapretActions.IpSetMode.None, ZapretActions.GetIpSetMode());
        Assert.True(File.Exists(backupPath));
    }
}
#endif
