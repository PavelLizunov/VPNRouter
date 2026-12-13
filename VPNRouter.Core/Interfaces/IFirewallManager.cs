using System.Net;

namespace VPNRouter.Core.Interfaces;

public interface IFirewallManager : IDisposable
{
    void CreateBlockRules(IEnumerable<string> processNames, bool isFullTunnel = true);
    void EnableBlockRules();
    void DisableBlockRules();
    void DeleteAllRules();
}

internal interface ICommittedFirewallConfig
{
    void UpdateCommittedConfig(string configJson, bool enabledForFullTunnel);
}

public enum FirewallTransport
{
    Tcp = 1,
    Udp = 2,
    TcpAndUdp = 3,
}

public sealed record FirewallEndpoint(
    IPAddress Address,
    int? Port,
    FirewallTransport Transport,
    int? PortEnd = null);

public sealed record SuperStrictGuardSpec(
    string TunInterfaceName,
    bool AllowIpv6InTun,
    IReadOnlyList<FirewallEndpoint> UnderlayEndpoints,
    string? SingBoxExecutablePath = null,
    bool PersistAcrossBoot = true)
{
    internal ushort? BootstrapSourcePort { get; init; }
}

public sealed record SuperStrictGuardResult(
    bool Applied,
    bool Verified,
    string? Error = null);

public interface ISuperStrictFirewall
{
    bool SupportsSuperStrict();
    bool IsSuperStrictActive();
    SuperStrictGuardResult ApplySuperStrict(SuperStrictGuardSpec spec);
    bool VerifySuperStrictActive();
    bool ReleaseSuperStrict();
}
