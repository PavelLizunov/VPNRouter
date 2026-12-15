using System.Reflection;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests.Fakes;

internal static class HealthMonitorTestExtensions
{
    // Drive the real delayed callback under the same lock without waiting
    // for wall-clock backoff. A later timer callback must be harmless.
    internal static void ElapseRestartDelay(this HealthMonitor monitor, CancellationToken? previous = null)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        monitor.RunForActiveSettings(() =>
        {
            var pending = typeof(HealthMonitor).GetField("_restartCts", flags)!.GetValue(monitor);
            var token = previous ?? Assert.IsType<CancellationTokenSource>(pending).Token;
            typeof(HealthMonitor).GetMethod("RunScheduledRestart", flags)!.Invoke(monitor, [token]);
        });
    }
}
