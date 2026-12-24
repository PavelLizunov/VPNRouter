#if PLATFORM_WINDOWS
using Microsoft.Extensions.Logging.Abstractions;
using VPNRouter.Core.Platform;
using VPNRouter.Core.Services;
using VPNRouter.Service;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class VPNRouterServiceShutdownTests
{
    [Fact]
    public async Task WatcherStop_DoesNotTearDownAnIdleEngineOrRestoreForeignPolicy()
    {
        using var owner = new TunOwnershipLock();
        Assert.True(owner.TryReserveForCleanup());
        var dns = new NullWindowsDnsHardening();
#pragma warning disable CS0618
        using var engine = new VpnEngine(PlatformServices.CreateProcessScanner(),
            PlatformServices.CreateFirewallFactory(), PlatformServices.CreateMonitorFactory(), dnsHardening: dns);
#pragma warning restore CS0618
        var statuses = new List<string>();
        engine.StatusChanged += statuses.Add;
        using var service = new VPNRouterService(NullLogger<VPNRouterService>.Instance,
            new InMemorySettingsStore(), CancellationToken.None, new ZapretManager(), (_, _) => { });
        typeof(VPNRouterService).GetField("_engine", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(service, engine);

        await service.StopAsync(new CancellationToken(canceled: true));

        Assert.Empty(statuses);
        Assert.Equal(0, dns.RestoreCount);
        Assert.True(owner.HasOwnership);
    }
}
#endif
