#nullable enable

using System.Net.Http;
using System.Text;
using VPNRouter.Core;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class VpnEngineDnsLockdownLifecycleTests
{
    [Fact]
    public async Task SplitDriver_StartHook_EngagesInWindowsExcludeMode()
    {
        var fake = new Fakes.FakeSplitTunnelDriver();
        var engine = BuildEngine(new Fakes.NullWindowsDnsHardening(), out _, out _, splitDriver: fake);
        var s = BuildHappyPathSettings("x");
        s.App.RoutingMode = "split";
        s.App.RoutingAppsMode = "exclude";
        s.App.RoutingAppsExclude = new List<string> { "curl.exe" };

        await engine.TryEngageSplitDriverAsync(s, TestContext.Current.CancellationToken);

        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 0, fake.EngageCount);
    }

    [Fact]
    public async Task SplitDriver_StartHook_SkipsIncludeMode()
    {
        var fake = new Fakes.FakeSplitTunnelDriver();
        var engine = BuildEngine(new Fakes.NullWindowsDnsHardening(), out _, out _, splitDriver: fake);
        var s = BuildHappyPathSettings("x");
        s.App.RoutingMode = "split";
        s.App.RoutingAppsMode = "include";
        s.App.RoutingAppsExclude = new List<string> { "curl.exe" };

        await engine.TryEngageSplitDriverAsync(s, TestContext.Current.CancellationToken);

        Assert.Equal(0, fake.EngageCount);
    }

    [Fact]
    public void SplitDriver_Dispose_ReleasesDriver()
    {
        var fake = new Fakes.FakeSplitTunnelDriver();
        var engine = BuildEngine(new Fakes.NullWindowsDnsHardening(), out _, out _, splitDriver: fake);

        engine.Dispose();

        Assert.Equal(1, fake.DisposeCount);
    }

#pragma warning disable CS0618
    private static VpnEngine BuildEngine(
        IWindowsDnsHardening dnsHardening,
        out StubFirewallManager firewall,
        out StubProcessMonitor monitor,
        ISplitTunnelDriver? splitDriver = null)
    {
        var fw = new StubFirewallManager();
        var mon = new StubProcessMonitor();
        firewall = fw;
        monitor = mon;
        return new VpnEngine(
            scanner: new StubProcessScanner(),
            firewallFactory: () => fw,
            monitorFactory: () => mon,
            logger: null,
            dnsHardening: dnsHardening,
            splitDriver: splitDriver);
    }
#pragma warning restore CS0618

    private static AppSettings BuildHappyPathSettings(string singBoxExePath, bool dnsLeakLockdown = false) =>
        VpnEngineTestHarness.BuildSettings(singBoxExePath, dnsLeakLockdown);

    private static string CreateStubExe() => VpnEngineTestHarness.CreateStubExe("vpnrouter-dnslockdown-stub");
    private static FakeProcessRunner BuildTunCleanupFake() => VpnEngineTestHarness.BuildTunCleanupFake();
    private static (FakeProcessRunner runner, FakeProcessHandle handle) BuildSingBoxSpawnFake(int pid = 99401) =>
        VpnEngineTestHarness.BuildSingBoxSpawnFake(pid);

    private static FakeHttpClient BuildWarmupSuccessHttpClient() =>
        new FakeHttpClient().Setup(
            "gstatic.com/generate_204",
            new HttpResponse(
                StatusCode: 200,
                Headers: new Dictionary<string, string>(),
                Body: Array.Empty<byte>(),
                Duration: TimeSpan.FromMilliseconds(1)));

    private static FakeHttpClient BuildWarmupFailureHttpClient() =>
        new FakeHttpClient().ThrowOn(
            "gstatic.com/generate_204",
            new HttpRequestException("simulated TUN-not-routing"));

    private static async Task<bool> WaitForAsync(
        Func<bool> predicate, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (predicate()) return true;
            await Task.Delay(50);
        }
        return predicate();
    }

    private static IDisposable NewCleanup(
        VpnEngine engine, string stubExe, IProcessRunner prevSingBoxRunner, IProcessRunner prevTunDiagRunner, IHttpClient? prevWarmupHttp) =>
        new VpnEngineTestHarness.EngineCleanup(engine, stubExe, prevSingBoxRunner, prevTunDiagRunner,
            restoreWarmupHttp: true, prevWarmupHttp: prevWarmupHttp);

    [Fact]
    public async Task Start_DnsLeakLockdownOn_WarmupSuccess_InvokesEnableLockdown()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart drives SingBoxManager's Windows spawn path; Linux uses pkexec + getcap shell-outs not behind IProcessRunner.");

        var prevSingBoxRunner = SingBoxManager.Runner;
        var prevTunDiagRunner = TunAdapterDiagnostics.Runner;
        var prevWarmupHttp = StartupPipeline.WarmupHttp;
        TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        TunAdapterDiagnostics.SetNetAdapterModuleAvailableForTests(false);

        var (singBoxRunner, handle) = BuildSingBoxSpawnFake();
        SingBoxManager.Runner = singBoxRunner;
        TunAdapterDiagnostics.Runner = BuildTunCleanupFake();

        var fakeWarmupHttp = BuildWarmupSuccessHttpClient();
        StartupPipeline.WarmupHttp = fakeWarmupHttp;

        var stubExe = CreateStubExe();
        var dnsHardening = new NullWindowsDnsHardening();
        var engine = BuildEngine(dnsHardening, out var firewall, out var monitor);

        var settings = BuildHappyPathSettings(stubExe, dnsLeakLockdown: true);

        using var cleanup = NewCleanup(
            engine, stubExe, prevSingBoxRunner, prevTunDiagRunner, prevWarmupHttp);

        await engine.StartAsync(settings, TestContext.Current.CancellationToken, skipVpnConflictCheck: true);

        Assert.Equal(1, dnsHardening.ApplyCount);
        var applyCall = dnsHardening.Calls.First(c => c.Op == "Apply");
        Assert.NotNull(applyCall.Settings);
        Assert.True(applyCall.Settings!.App.DnsLeakLockdown);

        var fired = await WaitForAsync(
            () => dnsHardening.EnableLockdownCount >= 1,
            TimeSpan.FromSeconds(5));

        Assert.True(fired,
            "Expected the BR-7 success branch to fire EnableLockdownIfConfigured within 5s. " +
            $"Actual EnableLockdownCount={dnsHardening.EnableLockdownCount}, " +
            $"FakeHttpClient.SentRequests={fakeWarmupHttp.SentRequests.Count}");

        Assert.Equal(1, dnsHardening.EnableLockdownCount);
        var lockdownCall = dnsHardening.Calls.First(c => c.Op == "EnableLockdownIfConfigured");
        Assert.NotNull(lockdownCall.Settings);
        Assert.True(lockdownCall.Settings!.App.DnsLeakLockdown);

        Assert.True(fakeWarmupHttp.SentRequests.Count >= 1);
        Assert.Contains(
            fakeWarmupHttp.SentRequests,
            r => r.Uri.ToString().Contains("gstatic.com/generate_204"));
    }

    [Fact]
    public async Task Start_DnsLeakLockdownOn_StaleWarmup_DoesNotInvokeEnableLockdown()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart drives SingBoxManager's Windows spawn path; Linux uses pkexec + getcap shell-outs not behind IProcessRunner.");

        var prevSingBoxRunner = SingBoxManager.Runner;
        var prevTunDiagRunner = TunAdapterDiagnostics.Runner;
        var prevWarmupHttp = StartupPipeline.WarmupHttp;
        TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        TunAdapterDiagnostics.SetNetAdapterModuleAvailableForTests(false);

        var (singBoxRunner, handle) = BuildSingBoxSpawnFake();
        SingBoxManager.Runner = singBoxRunner;
        TunAdapterDiagnostics.Runner = BuildTunCleanupFake();

        var fakeWarmupHttp = BuildWarmupSuccessHttpClient();
        StartupPipeline.WarmupHttp = fakeWarmupHttp;

        var stubExe = CreateStubExe();
        var dnsHardening = new NullWindowsDnsHardening();
        var engine = BuildEngine(dnsHardening, out var firewall, out var monitor);

        var settings = BuildHappyPathSettings(stubExe, dnsLeakLockdown: true);

        using var cleanup = NewCleanup(
            engine, stubExe, prevSingBoxRunner, prevTunDiagRunner, prevWarmupHttp);

        await engine.StartAsync(settings, TestContext.Current.CancellationToken, skipVpnConflictCheck: true);

        // A failover restart supersedes this start's generation before its warm-up probe completes.
        engine.ResetFailoverContext(settings);

        var probed = await WaitForAsync(
            () => fakeWarmupHttp.SentRequests.Count >= 1,
            TimeSpan.FromSeconds(5));
        Assert.True(probed, "The warm-up probe never reached the HTTP seam.");

        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(0, dnsHardening.EnableLockdownCount);
    }

    [Fact]
    public async Task Start_DnsLeakLockdownOn_WarmupFailure_DoesNotInvokeEnableLockdown()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "ColdStart prerequisite is Windows-only.");

        var prevSingBoxRunner = SingBoxManager.Runner;
        var prevTunDiagRunner = TunAdapterDiagnostics.Runner;
        var prevWarmupHttp = StartupPipeline.WarmupHttp;
        TunAdapterDiagnostics.ResetRemoveNetAdapterLatchForTests();
        TunAdapterDiagnostics.SetNetAdapterModuleAvailableForTests(false);

        var (singBoxRunner, handle) = BuildSingBoxSpawnFake();
        SingBoxManager.Runner = singBoxRunner;
        TunAdapterDiagnostics.Runner = BuildTunCleanupFake();

        var fakeWarmupHttp = BuildWarmupFailureHttpClient();
        StartupPipeline.WarmupHttp = fakeWarmupHttp;

        var stubExe = CreateStubExe();
        var dnsHardening = new NullWindowsDnsHardening();
        var engine = BuildEngine(dnsHardening, out var firewall, out var monitor);

        var settings = BuildHappyPathSettings(stubExe, dnsLeakLockdown: true);

        using var cleanup = NewCleanup(
            engine, stubExe, prevSingBoxRunner, prevTunDiagRunner, prevWarmupHttp);

        await engine.StartAsync(settings, TestContext.Current.CancellationToken, skipVpnConflictCheck: true);

        Assert.Equal(1, dnsHardening.ApplyCount);

        await Task.Delay(2000, TestContext.Current.CancellationToken);

        engine.Stop();

        Assert.Equal(0, dnsHardening.EnableLockdownCount);
        Assert.Equal(1, dnsHardening.RestoreCount);

        Assert.True(fakeWarmupHttp.SentRequests.Count >= 1,
            $"Expected at least one warmup probe request via the seam, got {fakeWarmupHttp.SentRequests.Count}");
    }
}
