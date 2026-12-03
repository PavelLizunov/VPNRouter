using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VPNRouter.Core.Json;
using VPNRouter.Core.Services;
using YamlDotNet.Serialization;

namespace VPNRouter.Core.Models;

public class SubscriptionEntry
{
    internal readonly record struct RouteIdentity(string Key, (string Server, int Port)? VlessUpstream = null,
        string? CredentialRotationKey = null)
    {
        // A route can be renamed without changing its strict identity.
        public bool Equals(RouteIdentity other) => Key == other.Key;
        public override int GetHashCode() => Key == null ? 0 : StringComparer.Ordinal.GetHashCode(Key);
    }

    private static readonly Regex ZeroDuration = new(
        @"\A[+-]?(?:0|(?:(?:0+(?:\.0*)?|\.0+)(?:ns|us|µs|μs|ms|s|m|h|d))+)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static string RowKey(VlessServerEntry entry)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entry, AppJsonContext.Default.VlessServerEntry);
        try { return Convert.ToHexString(SHA256.HashData(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    // Native imports issue fresh opaque IDs for the same detour on every refresh. Compare the
    // outbound and its resolved hop to recognize that route when its exact stored row was replaced.
    internal static RouteIdentity RouteKey(VlessServerEntry entry, IEnumerable<VlessServerEntry> siblings) =>
        BuildRouteIdentity(entry, siblings, useRenderedOptions: true);

    internal static string LegacyRouteKey(VlessServerEntry entry, IEnumerable<VlessServerEntry> siblings) =>
        BuildRouteIdentity(entry, siblings, useRenderedOptions: false).Key;

    private static RouteIdentity BuildRouteIdentity(VlessServerEntry entry, IEnumerable<VlessServerEntry> siblings,
        bool useRenderedOptions)
    {
        var route = useRenderedOptions ? RouteOutbound(entry) : Outbound(entry);
        if (string.IsNullOrEmpty(entry.DetourVia)) return new(Hash(route));

        var upstream = siblings.Where(s => string.IsNullOrEmpty(s.DetourVia) &&
            string.Equals(s.OutboundId, entry.DetourVia, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        if (upstream.Count != 1)
        {
            route[nameof(entry.DetourVia)] = JsonValue.Create(entry.DetourVia);
            return new(Hash(route));
        }

        var hop = upstream[0];
        var hopRoute = useRenderedOptions ? RouteOutbound(hop) : Outbound(hop);
        route[nameof(entry.DetourVia)] = hopRoute;
        var key = Hash(route);
        var vlessHop = UsesVlessOutbound(hop);
        (string Server, int Port)? vlessUpstream = vlessHop ? (hop.Server, hop.Port) : null;
        var vlessExit = UsesVlessOutbound(entry);
        if (!useRenderedOptions || (!vlessExit && !vlessHop)) return new(key, vlessUpstream);

        // Rotation requires the same labels on both legs and only ignores VLESS credentials.
        route[nameof(entry.Name)] = entry.Name;
        hopRoute[nameof(hop.Name)] = hop.Name;
        if (vlessExit) route.Remove("uuid");
        if (vlessHop) hopRoute.Remove("uuid");
        return new(key, vlessUpstream, Hash(route));
    }

    internal static string OutboundKey(VlessServerEntry entry) => Hash(Outbound(entry));

    internal static string OutboundRouteKey(VlessServerEntry entry, bool ignoreVlessUuid = false) =>
        Hash(RouteOutbound(entry, ignoreVlessUuid));

    internal static string? DirectCredentialRotationKey(VlessServerEntry entry)
    {
        if (UsesVlessOutbound(entry)) return OutboundRouteKey(entry, ignoreVlessUuid: true);

        if (string.Equals(entry.Protocol, "vmess", StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParse(entry.Uuid, out _))
        {
            var outbound = Outbound(entry);
            outbound.Remove(nameof(entry.Uuid));
            return Hash(outbound);
        }

        if (entry.Awg is not { PrivateKey.Length: > 0 } ||
            (!"amneziawg".Equals(entry.Protocol, StringComparison.OrdinalIgnoreCase) &&
                !"awg".Equals(entry.Protocol, StringComparison.OrdinalIgnoreCase))) return null;
        var route = Outbound(entry);
        var awg = route[nameof(entry.Awg)]!.AsObject();
        // Retain the peer public key and all tunnel settings when the client's keys rotate.
        awg.Remove(nameof(AwgConfig.PrivateKey));
        awg.Remove(nameof(AwgConfig.PresharedKey));
        return Hash(route);
    }

    internal static bool UsesVlessOutbound(VlessServerEntry server) =>
        string.Equals(server.Protocol ?? "vless", "vless", StringComparison.OrdinalIgnoreCase) &&
        server.Awg == null && server.Dnstt == null && !server.IsDnsTunnel && !server.IsTurnRelay;

    private static JsonObject RouteOutbound(VlessServerEntry server, bool ignoreVlessUuid = false)
    {
        if (!UsesVlessOutbound(server)) return Outbound(server);

        // Use the generated options so import formats and rendered defaults share one identity.
        var outbound = ConfigGenerator.BuildVlessOutboundCore(server, string.Empty);
        outbound.PacketEncoding ??= "xudp";
        if (ignoreVlessUuid) outbound.Uuid = null;
        if (outbound.Tls is { } tls)
        {
            if (tls.Fragment == false) tls.Fragment = null;
            if (tls.RecordFragment == false) tls.RecordFragment = null;
            // sing-box decodes omitted and zero delays to the same 500 ms fallback.
            if (tls.FragmentFallbackDelay is { } delay && (delay == "500ms" || ZeroDuration.IsMatch(delay)))
                tls.FragmentFallbackDelay = null;
        }
        if (outbound.Transport is { Headers: { } headers } transport)
            transport.Headers = headers.OrderBy(header => header.Key, StringComparer.Ordinal)
                .ToDictionary(header => header.Key, header => header.Value);

        var route = JsonSerializer.SerializeToNode(outbound, AppJsonContext.Default.SingBoxOutbound)!.AsObject();
        if (server.UseAsSingleOutbound) route[nameof(server.UseAsSingleOutbound)] = true;
        return route;
    }

    private static JsonObject Outbound(VlessServerEntry server)
    {
        var json = JsonSerializer.SerializeToNode(server, AppJsonContext.Default.VlessServerEntry)!.AsObject();
        json.Remove(nameof(server.Name));
        json.Remove(nameof(server.OutboundId));
        json.Remove(nameof(server.DetourVia));
        return json;
    }

    private static string Hash(JsonObject route)
    {
        var buffer = new ArrayBufferWriter<byte>();
        try
        {
            using var writer = new Utf8JsonWriter(buffer);
            route.WriteTo(writer);
            writer.Flush();
            return Convert.ToHexString(SHA256.HashData(buffer.WrittenSpan));
        }
        finally { buffer.Clear(); }
    }

    internal VlessServerEntry? FindExactRow(string? name, string? key) => key == null ? null :
        Servers.FirstOrDefault(row => row.Name == name && RowKey(row) == key);

    private string _id = Guid.NewGuid().ToString("N");

    private bool _hasExplicitId;

    internal bool HasExplicitId() => _hasExplicitId;

    [YamlMember(Alias = "id")]
    public string Id
    {
        get => _id;
        set
        {
            _id = value;
            _hasExplicitId = true;
        }
    }

    [YamlMember(Alias = "name")]
    public string Name { get; set; } = string.Empty;

    [YamlMember(Alias = "url")]
    public string Url { get; set; } = string.Empty;

    [YamlMember(Alias = "enabled")]
    public bool Enabled { get; set; } = true;

    [YamlMember(Alias = "last_refreshed_at")]
    public DateTimeOffset? LastRefreshedAt { get; set; }

    [YamlMember(Alias = "last_server_count")]
    public int LastServerCount { get; set; }

    [YamlMember(Alias = "servers")]
    public List<VlessServerEntry> Servers { get; set; } = new();

    [YamlMember(Alias = "user_info")]
    public string? UserInfo { get; set; }
}
