using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Serilog;
using VPNRouter.Core.Interfaces;

namespace VPNRouter.Core.Platform.Windows;

internal enum WfpLayerKind
{
    AleAuthConnectV4,
    AleAuthConnectV6,
    AleAuthRecvAcceptV4,
    AleAuthRecvAcceptV6,
    IpForwardV4,
    IpForwardV6,
}

internal sealed record WfpPlannedFilter(
    string Name,
    WfpLayerKind Layer,
    bool Permit,
    byte Weight,
    bool MatchLoopback = false,
    ulong? MatchLocalInterfaceLuid = null,
    ulong? MatchNextHopInterfaceLuid = null,
    ulong? MatchArrivalInterfaceLuid = null,
    IPAddress? RemoteAddress = null,
    byte? Protocol = null,
    ushort? LocalPort = null,
    ushort? RemotePort = null,
    ushort? RemotePortEnd = null,
    ushort? IcmpType = null,
    string? AppExecutablePath = null,
    bool Temporary = false);

internal interface IWfpGuardBackend
{
    bool CanOpenEngine();
    ulong? ResolveInterfaceLuid(string interfaceAlias);
    SuperStrictGuardResult ApplyPlan(IReadOnlyList<WfpPlannedFilter> filters, bool persistent);
    bool VerifyActive();
    bool Release();
}

internal sealed class WindowsSuperStrictWfpGuard : ISuperStrictFirewall
{
    internal static readonly Guid ProviderKey = new("91c7c285-6210-4f7a-9b7a-63b21911c3f1");
    internal static readonly Guid SubLayerKey = new("f3c04f1e-9582-4a2b-8f26-d86f2d8b35a2");

    private const byte WeightBlockAll = 1;
    private const byte WeightPermitEndpoint = 10;
    private const byte WeightPermitLinkControl = 12;
    private const byte WeightPermitTun = 14;
    private const byte WeightPermitLoopback = 15;

    private readonly object _gate = new();
    private readonly IWfpGuardBackend _backend;
    private readonly ILogger _logger;
    private bool _active;

    public WindowsSuperStrictWfpGuard(ILogger? logger = null, IWfpGuardBackend? backend = null)
    {
        _logger = logger ?? Log.Logger;
        _backend = backend ?? CreateDefaultBackend(_logger);
    }

    private static IWfpGuardBackend CreateDefaultBackend(ILogger logger) =>
        OperatingSystem.IsWindows()
            ? new NativeWindowsWfpBackend(logger)
            : UnsupportedWfpBackend.Instance;

    public bool SupportsSuperStrict()
    {
        lock (_gate)
            return _backend.CanOpenEngine();
    }

    public bool IsSuperStrictActive()
    {
        lock (_gate)
            return _active || _backend.VerifyActive();
    }

    public SuperStrictGuardResult ApplySuperStrict(SuperStrictGuardSpec spec)
    {
        lock (_gate)
        {
            if (!_backend.CanOpenEngine())
            {
                return new SuperStrictGuardResult(
                    Applied: false,
                    Verified: false,
                    Error: "Windows Filtering Platform (WFP) requires Administrator or VPNRouter Service privileges.");
            }

            var tunLuid = _backend.ResolveInterfaceLuid(spec.TunInterfaceName);
            var plan = BuildFilterPlan(spec, tunLuid);
            var res = _backend.ApplyPlan(plan, spec.PersistAcrossBoot);
            if (!res.Applied || !res.Verified)
            {
                _logger.Warning("[WindowsWfpGuard] Super-strict WFP apply failed: {Error}", res.Error);
                return res;
            }

            _active = true;
            _logger.Information(
                "[WindowsWfpGuard] Super-strict WFP guard VERIFIED and ARMED (filters={Count}, tunLuid={Luid}, ipv6={Ipv6}, endpoints={Endpoints})",
                plan.Count, tunLuid?.ToString() ?? "pending", spec.AllowIpv6InTun, spec.UnderlayEndpoints.Count);
            return res;
        }
    }

    public bool VerifySuperStrictActive()
    {
        lock (_gate)
        {
            var verified = _backend.VerifyActive();
            _active = verified;
            return verified;
        }
    }

    public bool ReleaseSuperStrict()
    {
        lock (_gate)
        {
            var ok = _backend.Release();
            if (ok)
            {
                _active = false;
                _logger.Information("[WindowsWfpGuard] Super-strict WFP guard released");
            }
            return ok;
        }
    }

    internal static List<WfpPlannedFilter> BuildFilterPlan(SuperStrictGuardSpec spec, ulong? tunInterfaceLuid)
    {
        var filters = new List<WfpPlannedFilter>
        {
            // Default deny across IPv4/IPv6 host connect, inbound LAN, and IP forwarding (WSL2 / Docker Desktop / Hyper-V NAT).
            new("VPNRouter-SS-BlockAll-OutV4", WfpLayerKind.AleAuthConnectV4, Permit: false, WeightBlockAll),
            new("VPNRouter-SS-BlockAll-OutV6", WfpLayerKind.AleAuthConnectV6, Permit: false, WeightBlockAll),
            new("VPNRouter-SS-BlockAll-InV4", WfpLayerKind.AleAuthRecvAcceptV4, Permit: false, WeightBlockAll),
            new("VPNRouter-SS-BlockAll-InV6", WfpLayerKind.AleAuthRecvAcceptV6, Permit: false, WeightBlockAll),
            new("VPNRouter-SS-BlockAll-FwdV4", WfpLayerKind.IpForwardV4, Permit: false, WeightBlockAll),
            new("VPNRouter-SS-BlockAll-FwdV6", WfpLayerKind.IpForwardV6, Permit: false, WeightBlockAll),

            // Loopback IPC and Clash API remain functional.
            new("VPNRouter-SS-AllowLoopback-OutV4", WfpLayerKind.AleAuthConnectV4, Permit: true, WeightPermitLoopback, MatchLoopback: true),
            new("VPNRouter-SS-AllowLoopback-OutV6", WfpLayerKind.AleAuthConnectV6, Permit: true, WeightPermitLoopback, MatchLoopback: true),
            new("VPNRouter-SS-AllowLoopback-InV4", WfpLayerKind.AleAuthRecvAcceptV4, Permit: true, WeightPermitLoopback, MatchLoopback: true),
            new("VPNRouter-SS-AllowLoopback-InV6", WfpLayerKind.AleAuthRecvAcceptV6, Permit: true, WeightPermitLoopback, MatchLoopback: true),

            // Minimal DHCPv4 link control (no broad RFC1918/LAN allowance).
            new("VPNRouter-SS-AllowDhcp4-Out", WfpLayerKind.AleAuthConnectV4, Permit: true, WeightPermitLinkControl, Protocol: 17, LocalPort: 68, RemotePort: 67),
            new("VPNRouter-SS-AllowDhcp4-In", WfpLayerKind.AleAuthRecvAcceptV4, Permit: true, WeightPermitLinkControl, Protocol: 17, LocalPort: 68, RemotePort: 67),
        };

        if (spec.BootstrapSourcePort is ushort sourcePort && sourcePort >= 1024)
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable))
                throw new InvalidOperationException("Missing bootstrap application identity.");
            filters.Add(new("VPNRouter-SS-Bootstrap", WfpLayerKind.AleAuthConnectV4, true,
                WeightPermitEndpoint, RemoteAddress: IPAddress.Parse(StrictFirstHopDns.Resolver),
                Protocol: 6, LocalPort: sourcePort, RemotePort: 443, AppExecutablePath: executable, Temporary: true));
        }

        var hasIpv6Endpoint = spec.UnderlayEndpoints.Any(e => e.Address.AddressFamily == AddressFamily.InterNetworkV6);
        if (hasIpv6Endpoint)
        {
            filters.Add(new("VPNRouter-SS-AllowDhcp6-Out", WfpLayerKind.AleAuthConnectV6, Permit: true, WeightPermitLinkControl, Protocol: 17, LocalPort: 546, RemotePort: 547));
            filters.Add(new("VPNRouter-SS-AllowDhcp6-In", WfpLayerKind.AleAuthRecvAcceptV6, Permit: true, WeightPermitLinkControl, Protocol: 17, LocalPort: 546, RemotePort: 547));
            filters.Add(new("VPNRouter-SS-AllowNdpRs-Out", WfpLayerKind.AleAuthConnectV6, Permit: true, WeightPermitLinkControl, Protocol: 58, IcmpType: 133));
            filters.Add(new("VPNRouter-SS-AllowNdpNs-Out", WfpLayerKind.AleAuthConnectV6, Permit: true, WeightPermitLinkControl, Protocol: 58, IcmpType: 135));
            filters.Add(new("VPNRouter-SS-AllowNdpNa-Out", WfpLayerKind.AleAuthConnectV6, Permit: true, WeightPermitLinkControl, Protocol: 58, IcmpType: 136));
            filters.Add(new("VPNRouter-SS-AllowNdpRa-In", WfpLayerKind.AleAuthRecvAcceptV6, Permit: true, WeightPermitLinkControl, Protocol: 58, IcmpType: 134));
        }

        // Permit traffic bound to the verified TUN adapter LUID (and guest forwarding into/from TUN).
        if (tunInterfaceLuid.HasValue)
        {
            var luid = tunInterfaceLuid.Value;
            filters.Add(new("VPNRouter-SS-AllowTun-OutV4", WfpLayerKind.AleAuthConnectV4, Permit: true, WeightPermitTun, MatchLocalInterfaceLuid: luid));
            filters.Add(new("VPNRouter-SS-AllowTun-InV4", WfpLayerKind.AleAuthRecvAcceptV4, Permit: true, WeightPermitTun, MatchLocalInterfaceLuid: luid));
            filters.Add(new("VPNRouter-SS-AllowTun-FwdToV4", WfpLayerKind.IpForwardV4, Permit: true, WeightPermitTun, MatchNextHopInterfaceLuid: luid));
            filters.Add(new("VPNRouter-SS-AllowTun-FwdFromV4", WfpLayerKind.IpForwardV4, Permit: true, WeightPermitTun, MatchArrivalInterfaceLuid: luid));

            if (spec.AllowIpv6InTun)
            {
                filters.Add(new("VPNRouter-SS-AllowTun-OutV6", WfpLayerKind.AleAuthConnectV6, Permit: true, WeightPermitTun, MatchLocalInterfaceLuid: luid));
                filters.Add(new("VPNRouter-SS-AllowTun-InV6", WfpLayerKind.AleAuthRecvAcceptV6, Permit: true, WeightPermitTun, MatchLocalInterfaceLuid: luid));
                filters.Add(new("VPNRouter-SS-AllowTun-FwdToV6", WfpLayerKind.IpForwardV6, Permit: true, WeightPermitTun, MatchNextHopInterfaceLuid: luid));
                filters.Add(new("VPNRouter-SS-AllowTun-FwdFromV6", WfpLayerKind.IpForwardV6, Permit: true, WeightPermitTun, MatchArrivalInterfaceLuid: luid));
            }
        }

        // Permit exact first-hop VPN underlay endpoints scoped to sing-box executable when available.
        var appPath = !string.IsNullOrWhiteSpace(spec.SingBoxExecutablePath) ? spec.SingBoxExecutablePath : null;
        int idx = 0;
        foreach (var ep in spec.UnderlayEndpoints)
        {
            var isV6 = ep.Address.AddressFamily == AddressFamily.InterNetworkV6;
            var layer = isV6 ? WfpLayerKind.AleAuthConnectV6 : WfpLayerKind.AleAuthConnectV4;
            var port = ep.Port.HasValue ? (ushort?)ep.Port.Value : null;
            var portEnd = ep.PortEnd.HasValue ? (ushort?)ep.PortEnd.Value : null;

            if (ep.Transport is FirewallTransport.Tcp or FirewallTransport.TcpAndUdp)
            {
                filters.Add(new(
                    $"VPNRouter-SS-AllowEndpoint-Tcp-{idx++}",
                    layer,
                    Permit: true,
                    WeightPermitEndpoint,
                    RemoteAddress: ep.Address,
                    Protocol: 6,
                    RemotePort: port,
                    RemotePortEnd: portEnd,
                    AppExecutablePath: appPath));
            }

            if (ep.Transport is FirewallTransport.Udp or FirewallTransport.TcpAndUdp)
            {
                filters.Add(new(
                    $"VPNRouter-SS-AllowEndpoint-Udp-{idx++}",
                    layer,
                    Permit: true,
                    WeightPermitEndpoint,
                    RemoteAddress: ep.Address,
                    Protocol: 17,
                    RemotePort: port,
                    RemotePortEnd: portEnd,
                    AppExecutablePath: appPath));
            }
        }

        return filters;
    }

    private sealed class UnsupportedWfpBackend : IWfpGuardBackend
    {
        internal static readonly UnsupportedWfpBackend Instance = new();
        public bool CanOpenEngine() => false;
        public ulong? ResolveInterfaceLuid(string interfaceAlias) => null;
        public SuperStrictGuardResult ApplyPlan(IReadOnlyList<WfpPlannedFilter> filters, bool persistent) =>
            new(false, false, "WFP is only supported on Windows.");
        public bool VerifyActive() => false;
        public bool Release() => true;
    }

    [SupportedOSPlatform("windows")]
    private sealed class NativeWindowsWfpBackend : IWfpGuardBackend
    {
        private const uint RPC_C_AUTHN_WINNT = 10;
        private const uint FWP_E_ALREADY_EXISTS = 0x80320009;
        private const uint FWP_E_SUBLAYER_NOT_FOUND = 0x80320007;
        private const uint FWP_E_PROVIDER_NOT_FOUND = 0x80320005;

        private const uint FWPM_PROVIDER_FLAG_PERSISTENT = 0x00000001;
        private const ushort FWPM_SUBLAYER_FLAG_PERSISTENT = 0x0001;
        private const uint FWPM_FILTER_FLAG_PERSISTENT = 0x00000001;

        private const uint FWP_ACTION_BLOCK = 0x00001001;
        private const uint FWP_ACTION_PERMIT = 0x00001002;

        private const uint FWP_UINT8 = 1;
        private const uint FWP_UINT16 = 2;
        private const uint FWP_UINT32 = 3;
        private const uint FWP_UINT64 = 4;
        private const uint FWP_BYTE_ARRAY16_TYPE = 11;
        private const uint FWP_BYTE_BLOB_TYPE = 12;
        private const uint FWP_RANGE_TYPE = 258;

        private const uint FWP_MATCH_EQUAL = 0;
        private const uint FWP_MATCH_RANGE = 5;
        private const uint FWP_MATCH_FLAGS_ALL_SET = 6;
        private const uint FWP_CONDITION_FLAG_IS_LOOPBACK = 0x00000001;

        private static readonly Guid LayerAleAuthConnectV4 = new("c38d57d1-05a7-4c33-904f-7fbceee60e82");
        private static readonly Guid LayerAleAuthConnectV6 = new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
        private static readonly Guid LayerAleAuthRecvAcceptV4 = new("e1cd9fe7-f4b5-4273-96c0-592e487b8650");
        private static readonly Guid LayerAleAuthRecvAcceptV6 = new("a3b42c97-9f04-4672-b87e-cee9c483257f");
        private static readonly Guid LayerIpForwardV4 = new("a82acc24-4ee1-4ee1-b465-fd1d25cb10a4");
        private static readonly Guid LayerIpForwardV6 = new("7b964818-19c7-493a-b71f-832c3684d28c");

        private static readonly Guid CondFlags = new("632ce23b-5167-435c-86d7-e903684aa80c");
        private static readonly Guid CondLocalInterface = new("4cd62a49-59c3-4969-b7f3-bda5d32890a4");
        private static readonly Guid CondForwardInterface = new("1076b8a5-6323-4c5e-9810-e8d3fc9e6136");
        private static readonly Guid CondRemoteAddress = new("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
        private static readonly Guid CondRemotePort = new("c35a604d-d22b-4e1a-91b4-68f674ee674b");
        private static readonly Guid CondLocalPort = new("0c1ba1af-5765-453f-af22-a8f791ac775b");
        private static readonly Guid CondIpProtocol = new("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
        private static readonly Guid CondAleAppId = new("d78e1e87-8644-4ea5-9437-d809ecefc971");

        private readonly ILogger _logger;

        public NativeWindowsWfpBackend(ILogger logger) => _logger = logger;

        public bool CanOpenEngine()
        {
            uint status = FwpmEngineOpen0(null, RPC_C_AUTHN_WINNT, IntPtr.Zero, IntPtr.Zero, out var handle);
            if (status != 0 || handle == IntPtr.Zero)
                return false;
            FwpmEngineClose0(handle);
            return true;
        }

        public ulong? ResolveInterfaceLuid(string interfaceAlias)
        {
            if (string.IsNullOrWhiteSpace(interfaceAlias)) return null;
            uint rc = ConvertInterfaceAliasToLuid(interfaceAlias, out ulong luid);
            return rc == 0 && luid != 0 ? luid : null;
        }

        public SuperStrictGuardResult ApplyPlan(IReadOnlyList<WfpPlannedFilter> filters, bool persistent)
        {
            uint status = FwpmEngineOpen0(null, RPC_C_AUTHN_WINNT, IntPtr.Zero, IntPtr.Zero, out var engine);
            if (status != 0 || engine == IntPtr.Zero)
                return new SuperStrictGuardResult(false, false, $"FwpmEngineOpen0 failed (0x{status:X8}).");

            var allocations = new List<IntPtr>();
            var appIdBlobs = new List<IntPtr>();
            bool inTxn = false;
            try
            {
                status = FwpmTransactionBegin0(engine, 0);
                if (status != 0)
                    return new SuperStrictGuardResult(false, false, $"FwpmTransactionBegin0 failed (0x{status:X8}).");
                inTxn = true;

                EnsureProviderAndSubLayer(engine, persistent, allocations);
                DeleteAllSubLayerFilters(engine);

                var providerKeyPtr = AllocStruct(ProviderKey, allocations);
                foreach (var planned in filters)
                {
                    AddFilter(engine, planned, persistent, providerKeyPtr, allocations, appIdBlobs);
                }

                status = FwpmTransactionCommit0(engine);
                if (status != 0)
                    return new SuperStrictGuardResult(false, false, $"FwpmTransactionCommit0 failed (0x{status:X8}).");
                inTxn = false;

                bool verified = VerifyActiveWithHandle(engine);
                return new SuperStrictGuardResult(
                    Applied: true,
                    Verified: verified,
                    Error: verified ? null : "WFP transaction committed but filter verification did not confirm required block rules.");
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[WindowsWfpGuard] WFP ApplyPlan threw");
                return new SuperStrictGuardResult(false, false, ex.Message);
            }
            finally
            {
                if (inTxn) FwpmTransactionAbort0(engine);
                foreach (var blob in appIdBlobs)
                {
                    var p = blob;
                    FwpmFreeMemory0(ref p);
                }
                foreach (var ptr in allocations) Marshal.FreeHGlobal(ptr);
                FwpmEngineClose0(engine);
            }
        }

        public bool VerifyActive()
        {
            uint status = FwpmEngineOpen0(null, RPC_C_AUTHN_WINNT, IntPtr.Zero, IntPtr.Zero, out var engine);
            if (status != 0 || engine == IntPtr.Zero)
                return false;
            try
            {
                return VerifyActiveWithHandle(engine);
            }
            finally
            {
                FwpmEngineClose0(engine);
            }
        }

        public bool Release()
        {
            uint status = FwpmEngineOpen0(null, RPC_C_AUTHN_WINNT, IntPtr.Zero, IntPtr.Zero, out var engine);
            if (status != 0 || engine == IntPtr.Zero)
                return false;

            bool inTxn = false;
            try
            {
                status = FwpmTransactionBegin0(engine, 0);
                if (status != 0) return false;
                inTxn = true;

                DeleteAllSubLayerFilters(engine);
                var subKey = SubLayerKey;
                var subRc = FwpmSubLayerDeleteByKey0(engine, ref subKey);
                if (subRc != 0 && subRc != FWP_E_SUBLAYER_NOT_FOUND)
                    return false;

                var provKey = ProviderKey;
                var provRc = FwpmProviderDeleteByKey0(engine, ref provKey);
                if (provRc != 0 && provRc != FWP_E_PROVIDER_NOT_FOUND)
                    return false;

                status = FwpmTransactionCommit0(engine);
                inTxn = false;
                return status == 0;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "[WindowsWfpGuard] WFP Release threw");
                return false;
            }
            finally
            {
                if (inTxn) FwpmTransactionAbort0(engine);
                FwpmEngineClose0(engine);
            }
        }

        private static bool VerifyActiveWithHandle(IntPtr engine)
        {
            uint status = FwpmFilterCreateEnumHandle0(engine, IntPtr.Zero, out var enumHandle);
            if (status != 0 || enumHandle == IntPtr.Zero)
                return false;

            bool hasOutV4Block = false;
            bool hasOutV6Block = false;
            bool hasFwdV4Block = false;
            bool hasFwdV6Block = false;

            try
            {
                while (true)
                {
                    status = FwpmFilterEnum0(engine, enumHandle, 128, out var entriesPtr, out uint count);
                    if (status != 0 || (count != 0 && entriesPtr == IntPtr.Zero)) return false;
                    if (count == 0) break;
                    try
                    {
                        for (int i = 0; i < count; i++)
                        {
                            var filterPtr = Marshal.ReadIntPtr(entriesPtr, i * IntPtr.Size);
                            if (filterPtr == IntPtr.Zero) continue;
                            var filter = Marshal.PtrToStructure<FWPM_FILTER0>(filterPtr);
                            if (filter.subLayerKey != SubLayerKey || filter.action.type != FWP_ACTION_BLOCK)
                                continue;
                            if (filter.layerKey == LayerAleAuthConnectV4) hasOutV4Block = true;
                            else if (filter.layerKey == LayerAleAuthConnectV6) hasOutV6Block = true;
                            else if (filter.layerKey == LayerIpForwardV4) hasFwdV4Block = true;
                            else if (filter.layerKey == LayerIpForwardV6) hasFwdV6Block = true;
                        }
                    }
                    finally
                    {
                        FwpmFreeMemory0(ref entriesPtr);
                    }
                }
            }
            finally
            {
                FwpmFilterDestroyEnumHandle0(engine, enumHandle);
            }

            return hasOutV4Block && hasOutV6Block && hasFwdV4Block && hasFwdV6Block;
        }

        private static void EnsureProviderAndSubLayer(IntPtr engine, bool persistent, List<IntPtr> allocations)
        {
            var provider = new FWPM_PROVIDER0
            {
                providerKey = ProviderKey,
                displayData = new FWPM_DISPLAY_DATA0
                {
                    name = AllocString("VPNRouter Super-Strict Provider", allocations),
                    description = AllocString("VPNRouter owned Super-strict WFP enforcement provider", allocations),
                },
                flags = persistent ? FWPM_PROVIDER_FLAG_PERSISTENT : 0u,
            };

            uint pRc = FwpmProviderAdd0(engine, ref provider, IntPtr.Zero);
            if (pRc != 0 && pRc != FWP_E_ALREADY_EXISTS)
                throw new InvalidOperationException($"FwpmProviderAdd0 failed (0x{pRc:X8}).");

            var subLayer = new FWPM_SUBLAYER0
            {
                subLayerKey = SubLayerKey,
                displayData = new FWPM_DISPLAY_DATA0
                {
                    name = AllocString("VPNRouter Super-Strict Sublayer", allocations),
                    description = AllocString("VPNRouter owned Super-strict WFP sublayer", allocations),
                },
                flags = persistent ? FWPM_SUBLAYER_FLAG_PERSISTENT : (ushort)0,
                providerKey = AllocStruct(ProviderKey, allocations),
                weight = ushort.MaxValue,
            };

            uint sRc = FwpmSubLayerAdd0(engine, ref subLayer, IntPtr.Zero);
            if (sRc != 0 && sRc != FWP_E_ALREADY_EXISTS)
                throw new InvalidOperationException($"FwpmSubLayerAdd0 failed (0x{sRc:X8}).");
        }

        private static void DeleteAllSubLayerFilters(IntPtr engine)
        {
            uint status = FwpmFilterCreateEnumHandle0(engine, IntPtr.Zero, out var enumHandle);
            if (status != 0 || enumHandle == IntPtr.Zero)
                throw new InvalidOperationException($"Failed to enumerate WFP filters (0x{status:X8}).");

            var ids = new List<ulong>();
            try
            {
                while (true)
                {
                    status = FwpmFilterEnum0(engine, enumHandle, 128, out var entriesPtr, out uint count);
                    if (status != 0 || (count != 0 && entriesPtr == IntPtr.Zero))
                        throw new InvalidOperationException($"Failed to read WFP filters (0x{status:X8}).");
                    if (count == 0) break;
                    try
                    {
                        for (int i = 0; i < count; i++)
                        {
                            var filterPtr = Marshal.ReadIntPtr(entriesPtr, i * IntPtr.Size);
                            if (filterPtr == IntPtr.Zero) continue;
                            var filter = Marshal.PtrToStructure<FWPM_FILTER0>(filterPtr);
                            if (filter.subLayerKey == SubLayerKey)
                                ids.Add(filter.filterId);
                        }
                    }
                    finally
                    {
                        FwpmFreeMemory0(ref entriesPtr);
                    }
                }
            }
            finally
            {
                FwpmFilterDestroyEnumHandle0(engine, enumHandle);
            }

            foreach (var id in ids)
            {
                status = FwpmFilterDeleteById0(engine, id);
                if (status != 0)
                    throw new InvalidOperationException($"Failed to remove the previous WFP rule (0x{status:X8}).");
            }
        }

        private static void AddFilter(
            IntPtr engine,
            WfpPlannedFilter planned,
            bool persistent,
            IntPtr providerKeyPtr,
            List<IntPtr> allocations,
            List<IntPtr> appIdBlobs)
        {
            var conditions = new List<FWPM_FILTER_CONDITION0>();

            if (planned.MatchLoopback)
            {
                conditions.Add(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = CondFlags,
                    matchType = FWP_MATCH_FLAGS_ALL_SET,
                    conditionValue = new FWP_VALUE0 { type = FWP_UINT32, value = FWP_CONDITION_FLAG_IS_LOOPBACK },
                });
            }

            if (planned.MatchLocalInterfaceLuid.HasValue)
            {
                var ptr = AllocStruct(planned.MatchLocalInterfaceLuid.Value, allocations);
                conditions.Add(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = CondLocalInterface,
                    matchType = FWP_MATCH_EQUAL,
                    conditionValue = new FWP_VALUE0 { type = FWP_UINT64, value = (ulong)ptr.ToInt64() },
                });
            }

            if (planned.MatchNextHopInterfaceLuid.HasValue)
            {
                var ptr = AllocStruct(planned.MatchNextHopInterfaceLuid.Value, allocations);
                conditions.Add(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = CondForwardInterface,
                    matchType = FWP_MATCH_EQUAL,
                    conditionValue = new FWP_VALUE0 { type = FWP_UINT64, value = (ulong)ptr.ToInt64() },
                });
            }

            if (planned.MatchArrivalInterfaceLuid.HasValue)
            {
                var ptr = AllocStruct(planned.MatchArrivalInterfaceLuid.Value, allocations);
                conditions.Add(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = CondLocalInterface,
                    matchType = FWP_MATCH_EQUAL,
                    conditionValue = new FWP_VALUE0 { type = FWP_UINT64, value = (ulong)ptr.ToInt64() },
                });
            }

            if (planned.RemoteAddress != null)
            {
                if (planned.RemoteAddress.AddressFamily == AddressFamily.InterNetwork)
                {
                    var ipv4HostOrder = BinaryPrimitives.ReadUInt32BigEndian(planned.RemoteAddress.GetAddressBytes());
                    conditions.Add(new FWPM_FILTER_CONDITION0
                    {
                        fieldKey = CondRemoteAddress,
                        matchType = FWP_MATCH_EQUAL,
                        conditionValue = new FWP_VALUE0 { type = FWP_UINT32, value = ipv4HostOrder },
                    });
                }
                else
                {
                    var bytes = planned.RemoteAddress.GetAddressBytes();
                    var ptr = Marshal.AllocHGlobal(16);
                    allocations.Add(ptr);
                    Marshal.Copy(bytes, 0, ptr, 16);
                    conditions.Add(new FWPM_FILTER_CONDITION0
                    {
                        fieldKey = CondRemoteAddress,
                        matchType = FWP_MATCH_EQUAL,
                        conditionValue = new FWP_VALUE0 { type = FWP_BYTE_ARRAY16_TYPE, value = (ulong)ptr.ToInt64() },
                    });
                }
            }

            if (planned.Protocol.HasValue)
            {
                conditions.Add(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = CondIpProtocol,
                    matchType = FWP_MATCH_EQUAL,
                    conditionValue = new FWP_VALUE0 { type = FWP_UINT8, value = planned.Protocol.Value },
                });
            }

            if (planned.LocalPort.HasValue)
            {
                conditions.Add(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = CondLocalPort,
                    matchType = FWP_MATCH_EQUAL,
                    conditionValue = new FWP_VALUE0 { type = FWP_UINT16, value = planned.LocalPort.Value },
                });
            }

            if (planned.RemotePort.HasValue)
            {
                if (planned.RemotePortEnd.HasValue && planned.RemotePortEnd.Value > planned.RemotePort.Value)
                {
                    var range = new FWP_RANGE0
                    {
                        valueLow = new FWP_VALUE0 { type = FWP_UINT16, value = planned.RemotePort.Value },
                        valueHigh = new FWP_VALUE0 { type = FWP_UINT16, value = planned.RemotePortEnd.Value },
                    };
                    var ptr = AllocStruct(range, allocations);
                    conditions.Add(new FWPM_FILTER_CONDITION0
                    {
                        fieldKey = CondRemotePort,
                        matchType = FWP_MATCH_RANGE,
                        conditionValue = new FWP_VALUE0 { type = FWP_RANGE_TYPE, value = (ulong)ptr.ToInt64() },
                    });
                }
                else
                {
                    conditions.Add(new FWPM_FILTER_CONDITION0
                    {
                        fieldKey = CondRemotePort,
                        matchType = FWP_MATCH_EQUAL,
                        conditionValue = new FWP_VALUE0 { type = FWP_UINT16, value = planned.RemotePort.Value },
                    });
                }
            }

            if (planned.IcmpType.HasValue)
            {
                conditions.Add(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = CondLocalPort, // FWPM_CONDITION_ICMP_TYPE aliases IP_LOCAL_PORT.
                    matchType = FWP_MATCH_EQUAL,
                    conditionValue = new FWP_VALUE0 { type = FWP_UINT16, value = planned.IcmpType.Value },
                });
            }

            if (planned.RemoteAddress != null)
            {
                if (string.IsNullOrWhiteSpace(planned.AppExecutablePath) || !File.Exists(planned.AppExecutablePath))
                    throw new InvalidOperationException("The VPN runtime executable is unavailable.");
                uint appRc = FwpmGetAppIdFromFileName0(planned.AppExecutablePath, out var blobPtr);
                if (appRc != 0 || blobPtr == IntPtr.Zero)
                    throw new InvalidOperationException($"Cannot bind the endpoint permission to the VPN runtime (0x{appRc:X8}).");
                appIdBlobs.Add(blobPtr);
                conditions.Add(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = CondAleAppId,
                    matchType = FWP_MATCH_EQUAL,
                    conditionValue = new FWP_VALUE0 { type = FWP_BYTE_BLOB_TYPE, value = (ulong)blobPtr.ToInt64() },
                });
            }

            IntPtr condArrayPtr = IntPtr.Zero;
            if (conditions.Count > 0)
            {
                int elemSize = Marshal.SizeOf<FWPM_FILTER_CONDITION0>();
                condArrayPtr = Marshal.AllocHGlobal(elemSize * conditions.Count);
                allocations.Add(condArrayPtr);
                for (int i = 0; i < conditions.Count; i++)
                    Marshal.StructureToPtr(conditions[i], IntPtr.Add(condArrayPtr, i * elemSize), fDeleteOld: false);
            }

            var filter = new FWPM_FILTER0
            {
                displayData = new FWPM_DISPLAY_DATA0
                {
                    name = AllocString(planned.Name, allocations),
                    description = AllocString("VPNRouter Super-strict enforcement rule", allocations),
                },
                flags = persistent && !planned.Temporary ? FWPM_FILTER_FLAG_PERSISTENT : 0u,
                providerKey = providerKeyPtr,
                layerKey = MapLayer(planned.Layer),
                subLayerKey = SubLayerKey,
                weight = new FWP_VALUE0 { type = FWP_UINT8, value = planned.Weight },
                numFilterConditions = (uint)conditions.Count,
                filterCondition = condArrayPtr,
                action = new FWPM_ACTION0 { type = planned.Permit ? FWP_ACTION_PERMIT : FWP_ACTION_BLOCK },
            };

            uint addRc = FwpmFilterAdd0(engine, ref filter, IntPtr.Zero, out _);
            if (addRc != 0)
                throw new InvalidOperationException($"FwpmFilterAdd0('{planned.Name}') failed (0x{addRc:X8}).");
        }

        private static Guid MapLayer(WfpLayerKind kind) => kind switch
        {
            WfpLayerKind.AleAuthConnectV4 => LayerAleAuthConnectV4,
            WfpLayerKind.AleAuthConnectV6 => LayerAleAuthConnectV6,
            WfpLayerKind.AleAuthRecvAcceptV4 => LayerAleAuthRecvAcceptV4,
            WfpLayerKind.AleAuthRecvAcceptV6 => LayerAleAuthRecvAcceptV6,
            WfpLayerKind.IpForwardV4 => LayerIpForwardV4,
            WfpLayerKind.IpForwardV6 => LayerIpForwardV6,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        private static IntPtr AllocString(string text, List<IntPtr> allocations)
        {
            var ptr = Marshal.StringToHGlobalUni(text);
            allocations.Add(ptr);
            return ptr;
        }

        private static IntPtr AllocStruct<T>(T value, List<IntPtr> allocations) where T : struct
        {
            var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<T>());
            allocations.Add(ptr);
            Marshal.StructureToPtr(value, ptr, fDeleteOld: false);
            return ptr;
        }

        [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
        private static extern uint FwpmEngineOpen0(string? serverName, uint authnService, IntPtr authIdentity, IntPtr session, out IntPtr engineHandle);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmEngineClose0(IntPtr engineHandle);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmTransactionBegin0(IntPtr engineHandle, uint flags);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmTransactionCommit0(IntPtr engineHandle);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmTransactionAbort0(IntPtr engineHandle);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmProviderAdd0(IntPtr engineHandle, ref FWPM_PROVIDER0 provider, IntPtr sd);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmProviderDeleteByKey0(IntPtr engineHandle, ref Guid key);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmSubLayerAdd0(IntPtr engineHandle, ref FWPM_SUBLAYER0 subLayer, IntPtr sd);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmSubLayerDeleteByKey0(IntPtr engineHandle, ref Guid key);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmFilterAdd0(IntPtr engineHandle, ref FWPM_FILTER0 filter, IntPtr sd, out ulong id);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmFilterDeleteById0(IntPtr engineHandle, ulong id);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmFilterCreateEnumHandle0(IntPtr engineHandle, IntPtr enumTemplate, out IntPtr enumHandle);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmFilterEnum0(IntPtr engineHandle, IntPtr enumHandle, uint numEntriesRequested, out IntPtr entries, out uint numEntriesReturned);

        [DllImport("fwpuclnt.dll")]
        private static extern uint FwpmFilterDestroyEnumHandle0(IntPtr engineHandle, IntPtr enumHandle);

        [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
        private static extern uint FwpmGetAppIdFromFileName0(string fileName, out IntPtr appId);

        [DllImport("fwpuclnt.dll")]
        private static extern void FwpmFreeMemory0(ref IntPtr p);

        [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint ConvertInterfaceAliasToLuid(string interfaceAlias, out ulong interfaceLuid);

        [StructLayout(LayoutKind.Sequential)]
        private struct FWPM_DISPLAY_DATA0
        {
            public IntPtr name;
            public IntPtr description;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FWP_BYTE_BLOB
        {
            public uint size;
            public IntPtr data;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FWP_VALUE0
        {
            public uint type;
            public ulong value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FWP_RANGE0
        {
            public FWP_VALUE0 valueLow;
            public FWP_VALUE0 valueHigh;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FWPM_PROVIDER0
        {
            public Guid providerKey;
            public FWPM_DISPLAY_DATA0 displayData;
            public uint flags;
            public FWP_BYTE_BLOB providerData;
            public IntPtr serviceName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FWPM_SUBLAYER0
        {
            public Guid subLayerKey;
            public FWPM_DISPLAY_DATA0 displayData;
            public ushort flags;
            public IntPtr providerKey;
            public FWP_BYTE_BLOB providerData;
            public ushort weight;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FWPM_FILTER_CONDITION0
        {
            public Guid fieldKey;
            public uint matchType;
            public FWP_VALUE0 conditionValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FWPM_ACTION0
        {
            public uint type;
            public Guid filterType;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct FWPM_CONTEXT_UNION
        {
            [FieldOffset(0)] public ulong rawContext;
            [FieldOffset(0)] public Guid providerContextKey;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FWPM_FILTER0
        {
            public Guid filterKey;
            public FWPM_DISPLAY_DATA0 displayData;
            public uint flags;
            public IntPtr providerKey;
            public FWP_BYTE_BLOB providerData;
            public Guid layerKey;
            public Guid subLayerKey;
            public FWP_VALUE0 weight;
            public uint numFilterConditions;
            public IntPtr filterCondition;
            public FWPM_ACTION0 action;
            public FWPM_CONTEXT_UNION context;
            public IntPtr reserved;
            public ulong filterId;
            public FWP_VALUE0 effectiveWeight;
        }
    }
}
