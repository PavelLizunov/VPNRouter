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
}
