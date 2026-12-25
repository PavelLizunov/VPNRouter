#nullable enable

using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests.Fakes;

internal sealed class StubProcessScanner(params string[] processNames) : IProcessScanner
{
    public ScanResult ScanForProfile(Profile profile) =>
        new() { ProcessNames = [.. processNames], ScannedAt = DateTime.Now };
}

internal sealed class StubFirewallManager : IFirewallManager
{
    public int CreateBlockRulesCount;
    public int EnableBlockRulesCount;
    public int DisableBlockRulesCount;
    public int DeleteAllRulesCount;
    public int DisposeCount;

    public void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true) => CreateBlockRulesCount++;
    public void EnableBlockRules() => EnableBlockRulesCount++;
    public void DisableBlockRules() => DisableBlockRulesCount++;
    public void DeleteAllRules() => DeleteAllRulesCount++;
    public void Dispose() => DisposeCount++;
}

internal sealed class StubProcessMonitor : IProcessMonitor
{
    public event EventHandler<ProcessEventArgs>? ProcessStarted;
    public event EventHandler<ProcessEventArgs>? ProcessStopped;
    public int StartCount;
    public int StopCount;
    public int DisposeCount;

    public void Start() => StartCount++;
    public void Stop() => StopCount++;
    public void Dispose() => DisposeCount++;

    public void RaiseDummy()
    {
        ProcessStarted?.Invoke(this, new());
        ProcessStopped?.Invoke(this, new());
    }
}
