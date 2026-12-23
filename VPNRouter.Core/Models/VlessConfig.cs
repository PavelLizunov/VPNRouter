using System.Linq;
using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace VPNRouter.Core.Models;

public class VlessConfig
{
    [YamlMember(Alias = "server")]
    public string Server { get; set; } = string.Empty;

    [YamlMember(Alias = "port")]
    public int Port { get; set; } = 443;

    [YamlMember(Alias = "uuid")]
    public string Uuid { get; set; } = string.Empty;

    [YamlMember(Alias = "flow")]
    public string Flow { get; set; } = string.Empty;

    [YamlMember(Alias = "security")]
    public string Security { get; set; } = "reality";

    [YamlMember(Alias = "reality")]
    public VlessRealityConfig Reality { get; set; } = new();

    [YamlMember(Alias = "tls")]
    public VlessTlsConfig Tls { get; set; } = new();

    [YamlMember(Alias = "transport")]
    public VlessTransportConfig Transport { get; set; } = new();

    [YamlMember(Alias = "servers")]
    public List<VlessServerEntry> Servers { get; set; } = new();

    [YamlMember(Alias = "active_server")]
    public string ActiveServer { get; set; } = string.Empty;

    [YamlMember(Alias = "active_server_row", DefaultValuesHandling = DefaultValuesHandling.OmitNull)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActiveServerRow { get; set; }

    internal bool IsExactActiveServer(VlessServerEntry server) => ActiveServerRow != null &&
        string.Equals(server.Name, ActiveServer, StringComparison.OrdinalIgnoreCase) &&
        SubscriptionEntry.RowKey(server) == ActiveServerRow;

    internal VlessServerEntry? FindConfiguredActiveServer(IEnumerable<VlessServerEntry> servers) =>
        servers.FirstOrDefault(server => server != null && IsExactActiveServer(server)) ?? (string.IsNullOrEmpty(ActiveServer) ? null :
            servers.FirstOrDefault(server => server != null && string.Equals(server.Name, ActiveServer, StringComparison.OrdinalIgnoreCase)));

    public List<VlessServerEntry> GetEffectiveServers()
    {
        if (Servers != null && Servers.Count > 0)
            return Servers;

        return GetLegacyScalarServer() is { } legacy ? [legacy] : [];
    }

    internal VlessServerEntry? GetLegacyScalarServer() => string.IsNullOrEmpty(Server) ? null : new()
    {
        Server = Server,
        Port = Port,
        Uuid = Uuid,
        Flow = Flow,
        Security = Security ?? "reality",
        Reality = Reality ?? new VlessRealityConfig(),
        Tls = Tls ?? new VlessTlsConfig(),
        Transport = Transport ?? new VlessTransportConfig()
    };

    internal void ClearLegacyScalarServer()
    {
        Server = string.Empty;
        Uuid = string.Empty;
        Port = 443;
        Flow = string.Empty;
        Security = "reality";
        Tls = new();
        Reality = new();
        Transport = new();
    }

    public bool AutoSelectBestServer { get; set; } = false;

    public List<VlessServerEntry> GetActiveServers() => GetActiveServers(GetEffectiveServers());

    internal List<VlessServerEntry> GetActiveServers(List<VlessServerEntry> all)
    {
        if (all.Count == 0) return all;

        var active = FindConfiguredActiveServer(all);

        // Never auto-select a TurnRelay hop: it is only meaningful through its target.
        active ??= all.FirstOrDefault(s => !s.IsTurnRelay) ?? all[0];

        if (!string.IsNullOrEmpty(active.DetourVia))
            return WithRequiredHop(active, all);

        if ((active.DirectIpv6 != null || IsExactActiveServer(active)) && !AutoSelectBestServer) return [active];

        if (active.Dnstt != null || active.IsTurnRelay || active.RequiresSingleOutbound() ||
            (!AutoSelectBestServer && (active.IsNativeTransport ||
                string.Equals(active.Protocol, "vmess", StringComparison.OrdinalIgnoreCase))))
            return new List<VlessServerEntry> { active };
        if (all.Count <= 1) return all;

        if (AutoSelectBestServer)
            return BuildAutoSelectPool(all, active);

        var activeIp = active.Server;
        return all.Where(s => s.Server == activeIp && s.Dnstt == null && !s.IsTurnRelay && !s.IsNativeTransport &&
            string.IsNullOrEmpty(s.DetourVia)).ToList();
    }

    internal static List<VlessServerEntry> WithRequiredHop(VlessServerEntry active, IEnumerable<VlessServerEntry> servers)
    {
        if (string.IsNullOrEmpty(active.DetourVia)) return [active];

        if (active.DirectIpv6 != null)
        {
            var hop = active.PairHop;
            return hop != null && servers.Contains(hop) &&
                string.Equals(hop.OutboundId, active.DetourVia, StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrEmpty(hop.DetourVia) ? [active, hop] : [active];
        }

        var upstreams = servers.Where(server =>
            string.IsNullOrEmpty(server.DetourVia) &&
            string.Equals(server.OutboundId, active.DetourVia, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return upstreams.Count == 1 ? [active, upstreams[0]] : [active];
    }

    private List<VlessServerEntry> BuildAutoSelectPool(List<VlessServerEntry> all, VlessServerEntry active)
    {
        var proto = active.Protocol ?? "vless";
        var pool = all.Where(s =>
            string.IsNullOrEmpty(s.DetourVia) && !s.IsTurnRelay &&
            (active.HysteriaSpkiSha256 is null || s.HysteriaSpkiSha256 is not null) &&
            string.Equals(s.Protocol ?? "vless", proto, StringComparison.OrdinalIgnoreCase)).ToList();

        if (!string.IsNullOrEmpty(active.Flow))
        {
            var flowOnly = pool.Where(s => !string.IsNullOrEmpty(s.Flow)).ToList();
            if (flowOnly.Count > 0) pool = flowOnly;
        }

        return pool.Count > 0 ? pool : new List<VlessServerEntry> { active };
    }
}
