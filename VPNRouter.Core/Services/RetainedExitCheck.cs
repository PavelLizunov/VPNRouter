namespace VPNRouter.Core.Services;

internal sealed class RetainedExitCheck(AcceptedTunnelInfo tunnel, Func<bool> ownsStart,
    CancellationToken lifetime, Func<CancellationToken, Task<ProbeResult>> probe)
{
    internal AcceptedTunnelInfo Tunnel { get; } = tunnel;
    internal bool IsCurrent => !lifetime.IsCancellationRequested && ownsStart();

    internal async Task<bool?> RetryAsync(CancellationToken cancellation)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, cancellation);
        try
        {
            var result = await VpnEngine.ProbeCurrentStartAsync(() => IsCurrent, probe, linked.Token)
                .ConfigureAwait(false);
            return result == null ? null : !result.IsDead;
        }
        catch (OperationCanceledException) { return null; }
    }
}
