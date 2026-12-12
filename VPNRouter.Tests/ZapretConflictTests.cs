#nullable enable

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Serilog;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class ZapretConflictTests : IDisposable
{
    private static readonly ILogger SilentLogger = new LoggerConfiguration().CreateLogger();
    private readonly List<MainWindowViewModel> _models = new();

    public void Dispose()
    {
        ZapretConflictResolver.TestInspectOverride = null;
        ZapretConflictResolver.TestResolveOverride = null;
        foreach (var vm in _models)
        {
            try { vm.Dispose(); }
            catch { }
        }
    }

    private static ZapretServiceOwnership TestPaths =>
        new(@"C:\ProgramData\VPNRouter\zapret\bin",
            @"C:\Program Files\VPNRouter Zapret Runtime\zapret\bin",
            @"C:\Program Files\VPNRouter Zapret Runtime\zapret2\bin");

    [Fact]
    public void FindOwningServiceInAncestors_MatchesDirectAndGrandchildServices_AndHandlesCycles()
    {
        var parents = new Dictionary<int, int>
        {
            [4600] = 4540, // winws2.exe -> nina helper
            [4540] = 3808, // nina helper -> NINA service
            [3808] = 600,  // NINA service -> services.exe
            [1200] = 600,  // winws.exe directly hosted by zapret service
            [5000] = 5001, // standalone bat -> cmd.exe
            [7000] = 7001, // synthetic cycle
            [7001] = 7000,
        };
        var activeServices = new Dictionary<int, (string Name, string DisplayName)>
        {
            [3808] = ("NINA", "NINA"),
            [1200] = ("zapret", "zapret"),
        };

        Assert.Equal(("NINA", "NINA"), ZapretConflictResolver.FindOwningServiceInAncestors(4600, parents, activeServices));
        Assert.Equal(("zapret", "zapret"), ZapretConflictResolver.FindOwningServiceInAncestors(1200, parents, activeServices));
        Assert.Equal((null, null), ZapretConflictResolver.FindOwningServiceInAncestors(5000, parents, activeServices));
        Assert.Equal((null, null), ZapretConflictResolver.FindOwningServiceInAncestors(7000, parents, activeServices));
    }

    [Fact]
    public void InspectCore_DetectsNinaServiceProcessAndDriver_AndIgnoresOwnProtectedDriver()
    {
        var ninaService = new FakeRegistration(new("\"C:\\Program Files\\NINA\\nina.exe\" service", 0x10, 2))
        {
            IsActive = true
        };
        var ninaDriver = new FakeRegistration(new(@"\??\C:\Program Files\NINA\engine\WinDivert64.sys", 1, 4))
        {
            IsActive = true
        };
        var procs = new[]
        {
            new ZapretConflictProcess(4600, 12345, "winws2.exe", @"C:\Program Files\NINA\engine\winws2.exe", "NINA", "NINA")
        };

        var snapshot = ZapretConflictResolver.InspectCore(
            TestPaths,
            _ => procs,
            (name, _) => name switch
            {
                "NINA" => ninaService,
                "WinDivert" => ninaDriver,
                _ => null
            },
            logger: SilentLogger);

        Assert.True(snapshot.HasConflict);
        Assert.True(snapshot.CanResolve);
        Assert.False(snapshot.HasProtectedVpnRouterConflict);
        Assert.Single(snapshot.Processes);
        Assert.Single(snapshot.Services);
        Assert.Equal("NINA", snapshot.Services[0].Name);
        Assert.True(snapshot.Services[0].CanStop);
        Assert.Single(snapshot.Drivers);
        Assert.Equal("WinDivert", snapshot.Drivers[0].Name);

        var details = snapshot.FormatDetails();
        Assert.Contains("winws2.exe", details);
        Assert.Contains("NINA", details);
        Assert.Contains("WinDivert", details);

        var actions = snapshot.FormatPlannedActions();
        Assert.Contains("NINA", actions);
        Assert.Contains("WinDivert", actions);

        // Own protected V2 WinDivert driver must NOT be reported as a conflict.
        var ownDriver = new FakeRegistration(new(@"\??\" + Path.Combine(TestPaths.ProtectedBinV2!, "WinDivert64.sys"), 1, 3))
        {
            IsActive = true
        };
        var clean = ZapretConflictResolver.InspectCore(
            TestPaths,
            _ => Array.Empty<ZapretConflictProcess>(),
            (name, _) => name == "WinDivert" ? ownDriver : null,
            logger: SilentLogger);
        Assert.False(clean.HasConflict);
    }

    [Fact]
    public void ResolveCore_StopsNinaServiceWithoutDeletingIt_AndUnloadsForeignWinDivert()
    {
        bool ninaProcessAlive = true;
        int ninaStops = 0;
        int ninaDeletes = 0;
        int driverStops = 0;
        int driverDeletes = 0;
        bool driverPresent = true;
        int killedProcesses = 0;

        var ninaService = new FakeRegistration(new("\"C:\\Program Files\\NINA\\nina.exe\" service", 0x10, 2))
        {
            IsActive = true,
            OnStop = () =>
            {
                ninaStops++;
                ninaProcessAlive = false;
            },
            OnDelete = () => ninaDeletes++
        };
        var ninaDriver = new FakeRegistration(new(@"\??\C:\Program Files\NINA\engine\WinDivert64.sys", 1, 4))
        {
            IsActive = true,
            OnStop = () => driverStops++,
            OnDelete = () =>
            {
                driverDeletes++;
                driverPresent = false;
            }
        };

        IReadOnlyList<ZapretConflictProcess> EnumProcesses(int? _) =>
            ninaProcessAlive
                ? [new ZapretConflictProcess(4600, 12345, "winws2.exe", @"C:\Program Files\NINA\engine\winws2.exe", "NINA", "NINA")]
                : [];

        IWindowsRegistration? OpenReg(string name, bool _) => name switch
        {
            "NINA" => ninaService,
            "WinDivert" when driverPresent => ninaDriver,
            _ => null
        };

        var initial = ZapretConflictResolver.InspectCore(TestPaths, EnumProcesses, OpenReg, logger: SilentLogger);
        Assert.True(initial.HasConflict);

        var result = ZapretConflictResolver.ResolveCore(
            initial,
            TestPaths,
            EnumProcesses,
            OpenReg,
            proc =>
            {
                if (ninaProcessAlive)
                {
                    killedProcesses++;
                    ninaProcessAlive = false;
                }
                return true;
            },
            logger: SilentLogger);

        Assert.True(result.Cleared);
        Assert.False(result.RemainingConflict.HasConflict);
        Assert.Equal(1, ninaStops);
        Assert.Equal(0, ninaDeletes); // Third-party service is ONLY stopped, NEVER deleted.
        Assert.Equal(0, killedProcesses); // Stopping NINA already exited winws2.exe cleanly.
        Assert.Equal(1, driverStops);
        Assert.Equal(1, driverDeletes);
    }

    [Fact]
    public void ResolveCore_StaleStoppedForeignWinDivert_DeletesRegistration()
    {
        bool driverPresent = true;
        int stops = 0;
        int deletes = 0;
        var staleDriver = new FakeRegistration(new(@"\??\C:\Tools\OtherZapret\bin\WinDivert64.sys", 1, 3))
        {
            IsActive = false,
            OnStop = () => stops++,
            OnDelete = () =>
            {
                deletes++;
                driverPresent = false;
            }
        };

        IWindowsRegistration? OpenReg(string name, bool _) =>
            name == "WinDivert" && driverPresent ? staleDriver : null;

        var initial = ZapretConflictResolver.InspectCore(
            TestPaths, _ => [], OpenReg, logger: SilentLogger);
        Assert.True(initial.HasConflict);
        Assert.True(initial.CanResolve);

        var result = ZapretConflictResolver.ResolveCore(
            initial, TestPaths, _ => [], OpenReg, _ => true, logger: SilentLogger);

        Assert.True(result.Cleared);
        Assert.Equal(0, stops);
        Assert.Equal(1, deletes);
    }

    [Fact]
    public void ResolveCore_BusyWinDivertThatCannotStop_IsNotDeletedAndReportsRemainingConflict()
    {
        int deletes = 0;
        FakeRegistration? busyDriver = null;
        busyDriver = new FakeRegistration(new(@"\??\C:\Tools\OtherApp\WinDivert64.sys", 1, 3))
        {
            IsActive = true,
            OnStop = () =>
            {
                busyDriver!.IsActive = true;
                throw new TimeoutException("Still held by another app");
            },
            OnDelete = () => deletes++
        };

        IWindowsRegistration? OpenReg(string name, bool _) => name == "WinDivert" ? busyDriver : null;

        var initial = ZapretConflictResolver.InspectCore(
            TestPaths, _ => [], OpenReg, logger: SilentLogger);
        var result = ZapretConflictResolver.ResolveCore(
            initial, TestPaths, _ => [], OpenReg, _ => true, logger: SilentLogger);

        Assert.False(result.Cleared);
        Assert.True(result.RemainingConflict.HasConflict);
        Assert.Equal(0, deletes);
        Assert.Equal(Strings.ZapretConflictStillBlocked, result.Summary);
    }

    [Fact]
    public void ResolveCore_NewDriverAndServiceAreOnlyReportedForFreshConsent()
    {
        var initial = new ZapretConflictSnapshot(
            [new ZapretConflictProcess(100, 200, "winws.exe", @"C:\A\winws.exe", null, null)], [], []);
        var service = new FakeRegistration(new(@"C:\B\winws.exe", 0x10, 2)) { IsActive = true };
        var driver = new FakeRegistration(new(@"C:\B\WinDivert64.sys", 1, 3)) { IsActive = true };
        var writableOpens = new List<string>();

        IWindowsRegistration? OpenReg(string name, bool writable)
        {
            if (writable) writableOpens.Add(name);
            return name switch { "zapret" => service, "WinDivert" => driver, _ => null };
        }

        var result = ZapretConflictResolver.ResolveCore(initial, TestPaths, _ => [], OpenReg, _ => true);

        Assert.Empty(writableOpens);
        Assert.False(result.Cleared);
        Assert.Equal("zapret", Assert.Single(result.RemainingConflict.Services).Name);
        Assert.Equal("WinDivert", Assert.Single(result.RemainingConflict.Drivers).Name);
    }

    [Fact]
    public void ResolveCore_ReconfiguredServiceAndDriverRemainUntouched()
    {
        var service = new FakeRegistration(new(@"C:\A\winws.exe", 0x10, 2)) { IsActive = true };
        var driver = new FakeRegistration(new(@"C:\A\WinDivert64.sys", 1, 3)) { IsActive = true };
        IWindowsRegistration? OpenReg(string name, bool _) =>
            name switch { "zapret" => service, "WinDivert" => driver, _ => null };
        IReadOnlyList<ZapretConflictProcess> Processes(int? _) =>
            [new(100, 200, "winws.exe", @"C:\A\winws.exe", "zapret", "zapret")];
        var initial = ZapretConflictResolver.InspectCore(TestPaths, Processes, OpenReg);
        service.Configure(@"C:\B\winws.exe", 2);
        driver.Configure(@"C:\B\WinDivert64.sys", 3);
        var terminations = 0;

        var result = ZapretConflictResolver.ResolveCore(initial, TestPaths, Processes, OpenReg, _ =>
        {
            terminations++;
            return true;
        });

        Assert.Equal(0, terminations);
        Assert.True(service.IsActive);
        Assert.True(driver.IsActive);
        Assert.False(result.Cleared);
        Assert.Equal(service.Config.Image, Assert.Single(result.RemainingConflict.Services).ImagePath);
        Assert.Equal(driver.Config.Image, Assert.Single(result.RemainingConflict.Drivers).ImagePath);
    }

    [Fact]
    public void ResolveCore_DriverReconfiguredDuringStop_IsNotDeleted()
    {
        var deletes = 0;
        FakeRegistration? driver = null;
        driver = new FakeRegistration(new(@"C:\A\WinDivert64.sys", 1, 3))
        {
            IsActive = true,
            OnStop = () => driver!.Configure(@"C:\B\WinDivert64.sys", 3),
            OnDelete = () => deletes++
        };
        IWindowsRegistration? OpenReg(string name, bool _) => name == "WinDivert" ? driver : null;
        var initial = ZapretConflictResolver.InspectCore(TestPaths, _ => [], OpenReg);

        var result = ZapretConflictResolver.ResolveCore(initial, TestPaths, _ => [], OpenReg, _ => true);

        Assert.False(driver.IsActive);
        Assert.Equal(0, deletes);
        Assert.False(result.Cleared);
    }

    [Fact]
    public void InspectAndResolveCore_RefusesToTouchSystemServicesOrVpnRouterBusiness()
    {
        Assert.True(ZapretConflictResolver.IsProtectedSystemOrVpnService("VPNRouterService", @"C:\Program Files\VPNRouter\app\VPNRouter.Service.exe", TestPaths));
        Assert.True(ZapretConflictResolver.IsProtectedSystemOrVpnService("Schedule", @"C:\Windows\system32\svchost.exe -k netsvcs", TestPaths));
        Assert.False(ZapretConflictResolver.IsProtectedSystemOrVpnService("NINA", "\"C:\\Program Files\\NINA\\nina.exe\" service", TestPaths));

        int kills = 0;
        int deletes = 0;
        var businessDriver = new FakeRegistration(new(@"\??\C:\Program Files\VPNRouterBusiness Zapret Runtime\zapret\bin\WinDivert64.sys", 1, 3))
        {
            IsActive = true,
            OnDelete = () => deletes++
        };
        var businessProc = new ZapretConflictProcess(
            9999, 12345, "winws.exe", @"C:\Program Files\VPNRouterBusiness Zapret Runtime\zapret\bin\winws.exe", null, null);

        var snapshot = ZapretConflictResolver.InspectCore(
            TestPaths,
            _ => [businessProc],
            (name, _) => name == "WinDivert" ? businessDriver : null,
            logger: SilentLogger);

        Assert.True(snapshot.HasConflict);
        Assert.True(snapshot.HasProtectedVpnRouterConflict);
        Assert.False(snapshot.CanResolve);

        var result = ZapretConflictResolver.ResolveCore(
            snapshot,
            TestPaths,
            _ => [businessProc],
            (name, _) => name == "WinDivert" ? businessDriver : null,
            _ => { kills++; return true; },
            logger: SilentLogger);

        Assert.False(result.Cleared);
        Assert.Equal(0, kills);
        Assert.Equal(0, deletes);
    }

    [AvaloniaFact]
    public async Task ViewModel_TwoStepConflictConfirmation_WorksAcrossV1AndV2_AndPagesRenderCleanly()
    {
        var sampleConflict = new ZapretConflictSnapshot(
            [new ZapretConflictProcess(4600, 12345, "winws2.exe", @"C:\Program Files\NINA\engine\winws2.exe", "NINA", "NINA")],
            [new ZapretConflictService("NINA", "NINA", @"C:\Program Files\NINA\nina.exe", IsActive: true, CanStop: true)],
            [new ZapretConflictDriver("WinDivert", @"C:\Program Files\NINA\engine\WinDivert64.sys", IsActive: true)]);

        int resolveCalls = 0;
        ZapretConflictResolver.TestInspectOverride = _ => sampleConflict;
        ZapretConflictResolver.TestResolveOverride = (confirmed, _) =>
        {
            Assert.Same(sampleConflict, confirmed);
            resolveCalls++;
            return Task.FromResult(new ZapretConflictResolutionResult(
                true, Strings.ZapretConflictCleared, ZapretConflictSnapshot.Empty));
        };

        var vm = new MainWindowViewModel(new InMemorySettingsStore());
        _models.Add(vm);

        vm.RefreshZapretConflictBanner();
        Assert.True(vm.HasZapretConflict);
        Assert.True(vm.CanResolveZapretConflict);
        Assert.False(vm.IsZapretConflictConfirming);
        Assert.True(vm.ShowZapretConflictInitialActions);
        Assert.Contains("NINA", vm.ZapretConflictDetails);
        Assert.Equal(0, resolveCalls);

        // Step 1: Begin confirmation MUST NOT execute resolution yet.
        vm.BeginResolveZapretConflictCommand.Execute(null);
        Assert.True(vm.IsZapretConflictConfirming);
        Assert.False(vm.ShowZapretConflictInitialActions);
        Assert.Contains("NINA", vm.LblZapretConflictConfirmPrompt);
        Assert.Equal(0, resolveCalls);

        // Mount both pages with confirmation visible to verify compiled bindings & named controls.
        var v1Page = new DpiBypassPage { DataContext = vm };
        var v2Page = new DpiBypass2Page { DataContext = vm };
        var window = new Window { Content = v1Page };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(v1Page.FindControl<Border>("ZapretConflictBanner"));
            Assert.NotNull(v1Page.FindControl<Button>("ZapretConflictStopButton"));
            Assert.NotNull(v1Page.FindControl<Button>("ZapretConflictConfirmButton"));

            window.Content = v2Page;
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(v2Page.FindControl<Border>("Zapret2ConflictBanner"));
            Assert.NotNull(v2Page.FindControl<Button>("Zapret2ConflictStopButton"));
            Assert.NotNull(v2Page.FindControl<Button>("Zapret2ConflictConfirmButton"));
        }
        finally
        {
            window.Close();
        }

        // Cancel leaves conflict visible without resolving.
        vm.CancelResolveZapretConflictCommand.Execute(null);
        Assert.False(vm.IsZapretConflictConfirming);
        Assert.True(vm.HasZapretConflict);
        Assert.Equal(0, resolveCalls);

        // Step 2: Explicit confirm invokes resolver and clears both V1 and V2 status.
        vm.BeginResolveZapretConflictCommand.Execute(null);
        ZapretConflictResolver.TestInspectOverride = _ => ZapretConflictSnapshot.Empty;
        vm.RefreshZapretConflictBanner();
        Assert.Same(sampleConflict, vm.ZapretConflict);
        await vm.ConfirmResolveZapretConflictCommand.ExecuteAsync(null);
        Assert.Equal(1, resolveCalls);
        Assert.False(vm.HasZapretConflict);
        Assert.False(vm.IsZapretConflictConfirming);
        Assert.Equal(Strings.ZapretConflictCleared, vm.ZapretStatus);
        Assert.Equal(Strings.ZapretConflictCleared, vm.Zapret2Vm.ZapretStatus);
    }
}
