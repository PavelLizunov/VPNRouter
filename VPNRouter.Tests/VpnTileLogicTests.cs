#nullable enable

using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class VpnTileLogicTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);
    private const int Pid = 4242;

    private static VpnStateSnapshot Stored(VpnConnectionState state, int pid = Pid, TimeSpan? age = null, string? reason = null) =>
        new(state, reason, pid, Now - (age ?? TimeSpan.Zero));

    // ---- resolver -------------------------------------------------------------------------------

    [Theory]
    [InlineData(VpnConnectionState.Disconnecting)]
    [InlineData(VpnConnectionState.Connected)]
    [InlineData(VpnConnectionState.Connecting)]
    public void Resolve_LiveStateFromADeadProcess_MeansDisconnected(VpnConnectionState state)
    {
        var r = VpnStateResolver.Resolve(Stored(state, pid: 111), Pid, Now);

        Assert.Equal(VpnConnectionState.Disconnected, r.State);
        Assert.Equal(VpnStateResolver.ReasonInterrupted, r.Reason);
    }

    // ---- codec ----------------------------------------------------------------------------------

    // ---- click planner --------------------------------------------------------------------------

    // ---- appearance -----------------------------------------------------------------------------

    // ---- the tile refreshes itself -------------------------------------------------------------
}
