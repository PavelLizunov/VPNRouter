using System.Diagnostics;

namespace VPNRouter.Core.Services;

public enum ComponentRuntimeStatus
{
    Idle,

    Running,

    Failed
}

public static class RuntimeStatusDetector
{
    public sealed record VpnRuntimeProcess(
        int Pid,
        DateTime StartedAt,
        string ExecutablePath);

    public static VpnRuntimeProcess? GetVpnRuntime()
    {
        // No process can count as a tunnel while the reservation is free.
        // An unavailable lock (notably on macOS) still requires the identity checks.
        if ((OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) &&
            TunOwnershipLock.ProbeOwnership() == TunOwnershipStatus.Free)
            return null;

        var child = ProcessOwnership.FindOwnedSingBox(null);
        // The default process name was already searched, even for a different directory.
        if (child is null &&
            ProcessOwnership.ReadConfiguredExecutablePath(AppPaths.ConfigYamlPath) is { } configuredCandidate &&
            !string.Equals(Path.GetFileNameWithoutExtension(configuredCandidate),
                Path.GetFileNameWithoutExtension(AppPaths.SingBoxExePath),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            child = ProcessOwnership.FindOwnedSingBox(configuredCandidate);

        // Recheck after looking up the process. It may have lost ownership meanwhile.
        if (child is not { } live ||
            !IsTunnelPresent(liveTunnelChild: true, ownership: TunOwnershipLock.ProbeOwnership()))
            return null;

        return new VpnRuntimeProcess(
            live.Pid,
            new DateTime(live.StartedAtUtcTicks, DateTimeKind.Utc),
            live.ExecutablePath);
    }

    public static bool IsVpnRunning() => GetVpnRuntime() is not null;

    internal static bool IsTunnelPresent(bool liveTunnelChild, TunOwnershipStatus ownership)
        => liveTunnelChild && ownership != TunOwnershipStatus.Free;

    public static bool PersistedCliStateMatches(int singBoxPid, DateTime stateWrittenAtUtc)
        => ProcessOwnership.PersistedCliStateMatches(singBoxPid, stateWrittenAtUtc);

    public static bool IsPersistedChildAlive(int singBoxPid)
        => ProcessOwnership.PersistedChildIsAlive(singBoxPid);

    public static bool IsZapretRunning()
        => AnyProcessAlive("winws");

    public static bool IsZapret2Running()
        => AnyProcessAlive("winws2");

    public static (bool ZapretRunning, bool Zapret2Running) GetZapretStates()
        => OperatingSystem.IsWindows()
            ? ProcessQuery.AnyAlivePairWindows("winws", "winws2")
            : (false, false);

    private static bool AnyProcessAlive(string processName) => ProcessQuery.AnyAlive(processName);
}
