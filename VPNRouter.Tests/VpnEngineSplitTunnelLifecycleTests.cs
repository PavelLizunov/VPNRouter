#nullable enable

using VPNRouter.Core;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class VpnEngineSplitTunnelLifecycleTests
{
#pragma warning disable CS0618
    private static VpnEngine BuildEngine(
        IWindowsDnsHardening dnsHardening,
        out StubFirewallManager firewall,
        out StubProcessMonitor monitor)
    {
        var fw = new StubFirewallManager();
        var mon = new StubProcessMonitor();
        firewall = fw;
        monitor = mon;
        return new VpnEngine(
            scanner: new StubProcessScanner("chrome.exe"),
            firewallFactory: () => fw,
            monitorFactory: () => mon,
            logger: null,
            dnsHardening: dnsHardening);
    }
#pragma warning restore CS0618

    private static AppSettings BuildSplitTunnelSettings(string singBoxExePath, string activeProfile = "Browsers") =>
        VpnEngineTestHarness.BuildSettings(singBoxExePath, routingMode: "split", activeProfile: activeProfile);

    private static string CreateStubExe() => VpnEngineTestHarness.CreateStubExe("vpnrouter-split-stub");
    private static FakeProcessRunner BuildTunCleanupFake() => VpnEngineTestHarness.BuildTunCleanupFake();
    private static (FakeProcessRunner runner, FakeProcessHandle handle) BuildSingBoxSpawnFake(int pid = 99201) =>
        VpnEngineTestHarness.BuildSingBoxSpawnFake(pid);

    private static async Task<(VpnEngine engine,
                                NullWindowsDnsHardening dnsHardening,
                                FakeProcessHandle handle,
                                StubFirewallManager firewall,
                                StubProcessMonitor monitor,
                                IDisposable cleanup)>
        StartSplitTunnelHappyPathAsync(string activeProfile = "Browsers")
    {
        var prevSingBoxRunner = SingBoxManager.Runner;
        var prevTunDiagRunner = TunAdapterDiagnostics.Runner;
        TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        TunAdapterDiagnostics.SetNetAdapterModuleAvailableForTests(false);

        var (singBoxRunner, handle) = BuildSingBoxSpawnFake();
        SingBoxManager.Runner = singBoxRunner;
        TunAdapterDiagnostics.Runner = BuildTunCleanupFake();

        var stubExe = CreateStubExe();
        var dnsHardening = new NullWindowsDnsHardening();
        var engine = BuildEngine(dnsHardening, out var firewall, out var monitor);

        var settings = BuildSplitTunnelSettings(stubExe, activeProfile);

        var cleanup = new VpnEngineTestHarness.EngineCleanup(
            engine,
            stubExe,
            prevSingBoxRunner,
            prevTunDiagRunner);

        try
        {
            await engine.StartAsync(settings, default, skipVpnConflictCheck: true);
        }
        catch
        {
            cleanup.Dispose();
            throw;
        }

        return (engine, dnsHardening, handle, firewall, monitor, cleanup);
    }

    [Fact]
    public async Task Start_SplitTunnel_Browsers_FiresLifecycleEvents()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart drives SingBoxManager's Windows spawn path; Linux uses pkexec + getcap shell-outs not behind IProcessRunner.");

        var (engine, dnsHardening, handle, firewall, monitor, cleanup) =
            await StartSplitTunnelHappyPathAsync(activeProfile: "Browsers");
        using var _ = cleanup;

        Assert.Equal(1, dnsHardening.ApplyCount);
        Assert.Equal(0, dnsHardening.RestoreCount);
        Assert.Equal("Apply", dnsHardening.Calls[0].Op);
        Assert.NotNull(dnsHardening.Calls[0].Settings);

        Assert.True(engine.IsRunning);
        Assert.Equal("10.0.0.1", engine.ActiveServerAddress);

        Assert.Equal("Browsers", engine.ActiveProfileName);
        Assert.Equal("split", engine.ActiveRoutingMode);

        Assert.NotEmpty(engine.MonitoredProcesses);
        Assert.Contains("chrome.exe", engine.MonitoredProcesses,
            StringComparer.OrdinalIgnoreCase);

        Assert.Equal(0, firewall.CreateBlockRulesCount);

        Assert.Equal(1, monitor.StartCount);

        Assert.False(handle.HasExited);
    }

    [Fact]
    public async Task Stop_SplitTunnel_FiresRestoreThroughDnsHardening()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only.");

        var (engine, dnsHardening, handle, firewall, monitor, cleanup) =
            await StartSplitTunnelHappyPathAsync(activeProfile: "Browsers");
        try
        {
            Assert.Equal(1, dnsHardening.ApplyCount);
            Assert.Equal(0, dnsHardening.RestoreCount);
            Assert.True(engine.IsRunning);
            Assert.Equal("Browsers", engine.ActiveProfileName);

            engine.Stop();

            Assert.Equal(1, dnsHardening.RestoreCount);
            Assert.Equal("Restore", dnsHardening.Calls.Last().Op);
            Assert.Null(dnsHardening.Calls.Last().Settings);

            Assert.False(engine.IsRunning);
            Assert.True(handle.HasExited);

            Assert.Equal(1, monitor.DisposeCount);

            Assert.Equal(0, firewall.DisableBlockRulesCount);
            Assert.Equal(0, firewall.DeleteAllRulesCount);
        }
        finally
        {
            cleanup.Dispose();
        }
    }
}
