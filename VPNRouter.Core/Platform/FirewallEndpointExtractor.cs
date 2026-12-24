using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Core.Platform;

internal static class FirewallEndpointExtractor
{
    private const string CacheFileName = "super-strict-endpoints.json";

    internal static List<FirewallEndpoint> Extract(
        string configJson,
        Func<string, IReadOnlyList<string>>? resolveHost = null,
        ILogger? logger = null,
        string tag = "SuperStrict")
    {
        var results = new List<FirewallEndpoint>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var log = logger ?? Log.Logger;
        resolveHost ??= host => UnixFirewallServerIps.ResolveHost(host, log, tag);

        void AddEndpoint(string? rawHost, int? port, FirewallTransport transport, int? portEnd = null)
        {
            if (string.IsNullOrWhiteSpace(rawHost)) return;
            var host = rawHost.Trim();

            void Emit(IPAddress ip)
            {
                if (IPAddress.IsLoopback(ip) || IPAddress.Any.Equals(ip) || IPAddress.IPv6Any.Equals(ip))
                    return;
                if (port is not (>= 1 and <= 65535))
                    throw new InvalidOperationException("The VPN transport requires a valid first-hop port.");
                var normalizedPort = port;
                var normalizedEnd = portEnd is >= 1 and <= 65535 && normalizedPort.HasValue && portEnd >= normalizedPort
                    ? portEnd
                    : null;
                var key = $"{ip}|{normalizedPort}|{normalizedEnd}|{(int)transport}";
                if (seen.Add(key))
                    results.Add(new FirewallEndpoint(ip, normalizedPort, transport, normalizedEnd));
            }

            if (IPAddress.TryParse(host, out var parsed))
            {
                Emit(parsed);
                return;
            }

            try
            {
                var resolved = resolveHost(host);
                if (resolved == null) return;
                foreach (var candidate in resolved)
                {
                    if (!string.IsNullOrWhiteSpace(candidate) && IPAddress.TryParse(candidate.Trim(), out var ip))
                        Emit(ip);
                }
            }
            catch (Exception ex)
            {
                log.Warning(ex, "[{Tag}] Could not resolve underlay endpoint host {Host}", tag, host);
            }
        }

        using var doc = JsonDocument.Parse(configJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException($"Expected JSON object root, got {root.ValueKind}.");

        if (root.TryGetProperty("outbounds", out var obs) && obs.ValueKind == JsonValueKind.Array)
        {
            foreach (var ob in obs.EnumerateArray())
            {
                if (ob.ValueKind != JsonValueKind.Object) continue;
                var type = ReadString(ob, "type")?.Trim().ToLowerInvariant() ?? string.Empty;
                if (SuperStrictPolicy.IsNonTransportOutboundType(type))
                    continue;

                // Chained/detoured outbounds dial through their upstream hop, never directly on physical NIC.
                if (!string.IsNullOrWhiteSpace(ReadString(ob, "detour")))
                    continue;

                if (type == "turnrelay")
                {
                    var relay = ReadString(ob, "turn_server");
                    if (TryParseHostPort(relay, out var relayHost, out var relayPort))
                    {
                        var mode = ReadString(ob, "server_type")?.Trim().ToLowerInvariant();
                        var transport = mode == "tcp" ? FirewallTransport.Tcp : FirewallTransport.TcpAndUdp;
                        AddEndpoint(relayHost, relayPort, transport);
                    }
                    continue;
                }

                var server = ReadString(ob, "server");
                if (string.IsNullOrWhiteSpace(server))
                    continue;

                if (type == "mieru" && ob.TryGetProperty("port_bindings", out var bindings) &&
                    bindings.ValueKind == JsonValueKind.Array)
                {
                    foreach (var binding in bindings.EnumerateArray())
                    {
                        if (binding.ValueKind != JsonValueKind.Object) continue;
                        var bPort = ReadInt(binding, "port");
                        var bTransport = string.Equals(ReadString(binding, "transport"), "udp", StringComparison.OrdinalIgnoreCase)
                            ? FirewallTransport.Udp
                            : FirewallTransport.Tcp;
                        AddEndpoint(server, bPort, bTransport);
                    }
                    continue;
                }

                var serverPort = ReadInt(ob, "server_port");
                var obTransport = ResolveOutboundTransport(type, ob);

                if (ob.TryGetProperty("server_ports", out var portRanges) && portRanges.ValueKind == JsonValueKind.Array)
                {
                    bool addedRange = false;
                    foreach (var pr in portRanges.EnumerateArray())
                    {
                        if (pr.ValueKind != JsonValueKind.String) continue;
                        if (TryParsePortRange(pr.GetString(), out var startPort, out var endPort))
                        {
                            AddEndpoint(server, startPort, obTransport, endPort == startPort ? null : endPort);
                            addedRange = true;
                        }
                    }
                    if (addedRange && !serverPort.HasValue)
                        continue;
                }

                AddEndpoint(server, serverPort, obTransport);
            }
        }

        if (root.TryGetProperty("endpoints", out var eps) && eps.ValueKind == JsonValueKind.Array)
        {
            foreach (var ep in eps.EnumerateArray())
            {
                if (ep.ValueKind != JsonValueKind.Object) continue;
                var type = ReadString(ep, "type")?.Trim().ToLowerInvariant();
                if (type != "wireguard") continue;
                if (!string.IsNullOrWhiteSpace(ReadString(ep, "detour"))) continue;

                if (!ep.TryGetProperty("peers", out var peers) || peers.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var peer in peers.EnumerateArray())
                {
                    if (peer.ValueKind != JsonValueKind.Object) continue;
                    var addr = ReadString(peer, "address");
                    var port = ReadInt(peer, "port");
                    AddEndpoint(addr, port, FirewallTransport.Udp);
                }
            }
        }

        return results;
    }

    internal static string PinUnderlayHostnames(
        string configJson,
        Func<string, IReadOnlyList<string>>? resolveHost = null,
        string? cachePath = null,
        ILogger? logger = null)
    {
        var log = logger ?? Log.Logger;
        resolveHost ??= host => OperatingSystem.IsAndroid() ? StrictFirstHopDns.Resolve(host)
            : OperatingSystem.IsLinux() &&
            File.Exists(Linux.LinuxFirewallManager.StrictOwner)
                ? Linux.LinuxFirewallManager.ResolveFirstHop(host)
                : UnixFirewallServerIps.ResolveHost(host, log, "SuperStrict");
        cachePath ??= Path.Combine(AppPaths.DataDir, CacheFileName);

        var root = JsonNode.Parse(configJson) as JsonObject
            ?? throw new JsonException("sing-box config root is not a JSON object.");

        var cache = LoadEndpointCache(cachePath);
        var cacheDirty = false;
        var changed = false;

        string PinHost(string host, bool preferIpv4)
        {
            var trimmed = host.Trim();
            if (IPAddress.TryParse(trimmed, out var literal))
                return literal.ToString();

            var resolved = new List<IPAddress>();
            try
            {
                var candidates = resolveHost(trimmed);
                if (candidates != null)
                {
                    foreach (var c in candidates)
                    {
                        if (!string.IsNullOrWhiteSpace(c) && IPAddress.TryParse(c.Trim(), out var ip) &&
                            !IPAddress.IsLoopback(ip) && !IPAddress.Any.Equals(ip) && !IPAddress.IPv6Any.Equals(ip))
                        {
                            resolved.Add(ip);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not SuperStrictGuardUnavailableException)
            {
                log.Warning(ex, "[SuperStrict] Host resolution failed for {Host}; checking cached endpoint IPs", trimmed);
            }

            if (resolved.Count > 0)
            {
                cache[trimmed] = resolved.Select(ip => ip.ToString()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                cacheDirty = true;
            }
            else if (cache.TryGetValue(trimmed, out var cached) && cached.Count > 0)
            {
                foreach (var c in cached)
                {
                    if (IPAddress.TryParse(c, out var ip))
                        resolved.Add(ip);
                }
            }

            if (resolved.Count == 0)
                throw new InvalidOperationException(
                    $"Super-strict mode could not resolve VPN server hostname '{trimmed}' and has no cached IP.");

            var chosen = preferIpv4
                ? resolved.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork) ?? resolved[0]
                : resolved[0];
            return chosen.ToString();
        }

        if (root["outbounds"] is JsonArray outbounds)
        {
            foreach (var node in outbounds)
            {
                if (node is not JsonObject ob) continue;
                var type = StjNodeHelpers.AsString(ob["type"])?.Trim().ToLowerInvariant() ?? string.Empty;
                if (SuperStrictPolicy.IsNonTransportOutboundType(type))
                    continue;
                if (!string.IsNullOrWhiteSpace(StjNodeHelpers.AsString(ob["detour"])))
                    continue;

                if (type == "turnrelay")
                {
                    var relay = StjNodeHelpers.AsString(ob["turn_server"]);
                    if (TryParseHostPort(relay, out var rHost, out var rPort) && !IPAddress.TryParse(rHost, out _))
                    {
                        var pinnedIp = PinHost(rHost, preferIpv4: true);
                        ob["turn_server"] = pinnedIp.Contains(':', StringComparison.Ordinal)
                            ? $"[{pinnedIp}]:{rPort}"
                            : $"{pinnedIp}:{rPort}";
                        ob.Remove("domain_resolver");
                        changed = true;
                    }
                    continue;
                }

                var server = StjNodeHelpers.AsString(ob["server"]);
                if (string.IsNullOrWhiteSpace(server)) continue;

                if (!IPAddress.TryParse(server.Trim(), out _))
                {
                    var originalHost = server.Trim();
                    PreserveTlsAndTransportHostIdentity(ob, originalHost);
                    ob["server"] = PinHost(originalHost, preferIpv4: true);
                    changed = true;
                }

                if (ob.ContainsKey("domain_resolver"))
                {
                    ob.Remove("domain_resolver");
                    changed = true;
                }
            }
        }

        if (root["endpoints"] is JsonArray endpoints)
        {
            foreach (var node in endpoints)
            {
                if (node is not JsonObject ep) continue;
                var type = StjNodeHelpers.AsString(ep["type"])?.Trim().ToLowerInvariant();
                if (type != "wireguard") continue;
                if (!string.IsNullOrWhiteSpace(StjNodeHelpers.AsString(ep["detour"]))) continue;

                if (ep["peers"] is not JsonArray peers) continue;
                foreach (var pNode in peers)
                {
                    if (pNode is not JsonObject peer) continue;
                    var addr = StjNodeHelpers.AsString(peer["address"]);
                    if (string.IsNullOrWhiteSpace(addr) || IPAddress.TryParse(addr.Trim(), out _))
                        continue;

                    peer["address"] = PinHost(addr.Trim(), preferIpv4: true);
                    changed = true;
                }
            }
        }

        if (cacheDirty)
            SaveEndpointCache(cachePath, cache, log);

        return changed ? root.ToJsonString(CustomConfigInjector.InjectorOutputOptions) : configJson;
    }

    private static void PreserveTlsAndTransportHostIdentity(JsonObject outbound, string originalHost)
    {
        if (outbound["tls"] is JsonObject tls)
        {
            var enabledNode = tls["enabled"];
            bool tlsEnabled = enabledNode is JsonValue v && v.TryGetValue<bool>(out var b) && b;
            if (tlsEnabled && string.IsNullOrWhiteSpace(StjNodeHelpers.AsString(tls["server_name"])))
                tls["server_name"] = originalHost;
        }

        if (outbound["transport"] is JsonObject transport)
        {
            var tType = StjNodeHelpers.AsString(transport["type"])?.Trim().ToLowerInvariant();
            if (tType is "ws" or "httpupgrade")
            {
                var headers = transport["headers"] as JsonObject;
                bool hasHost = headers != null && headers.Any(kv =>
                    string.Equals(kv.Key, "Host", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(StjNodeHelpers.AsString(kv.Value)));
                if (!hasHost)
                {
                    headers ??= new JsonObject();
                    headers["Host"] = originalHost;
                    transport["headers"] = headers;
                }
            }
            else if (tType is "xhttp" or "http")
            {
                if (string.IsNullOrWhiteSpace(StjNodeHelpers.AsString(transport["host"])))
                    transport["host"] = originalHost;
            }
        }
    }

    private static FirewallTransport ResolveOutboundTransport(string type, JsonElement ob) => type switch
    {
        "hysteria2" or "tuic" or "dnstt" or "wireguard" => FirewallTransport.Udp,
        "naive" => ReadBool(ob, "quic") == true ? FirewallTransport.Udp : FirewallTransport.Tcp,
        "trusttunnel" => ReadBool(ob, "quic") == true ? FirewallTransport.TcpAndUdp : FirewallTransport.Tcp,
        "shadowsocks" => ReadString(ob, "network")?.Trim().ToLowerInvariant() switch
        {
            "tcp" => FirewallTransport.Tcp,
            "udp" => FirewallTransport.Udp,
            _ => FirewallTransport.TcpAndUdp,
        },
        _ => FirewallTransport.Tcp,
    };

    private static bool TryParsePortRange(string? raw, out int startPort, out int endPort)
    {
        startPort = 0;
        endPort = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        var sep = s.IndexOfAny([':', '-']);
        if (sep < 0)
        {
            if (int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var single) &&
                single is >= 1 and <= 65535)
            {
                startPort = endPort = single;
                return true;
            }
            return false;
        }
        return int.TryParse(s[..sep], NumberStyles.None, CultureInfo.InvariantCulture, out startPort)
            && int.TryParse(s[(sep + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out endPort)
            && startPort is >= 1 and <= 65535
            && endPort is >= 1 and <= 65535
            && endPort >= startPort;
    }

    private static bool TryParseHostPort(string? raw, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var value = raw.Trim();
        if (!TurnRelayUriParserRules.TryGetHost(value, out host))
            return false;

        var colon = value.LastIndexOf(':');
        return colon > 0 && colon < value.Length - 1 &&
            int.TryParse(value[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port) &&
            port is >= 1 and <= 65535;
    }

    private static string? ReadString(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static int? ReadInt(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var v)
            ? v
            : null;

    private static bool? ReadBool(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var prop) && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False)
            ? prop.GetBoolean()
            : null;

    private static Dictionary<string, List<string>> LoadEndpointCache(string path)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path)) return result;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Array) continue;
                var list = new List<string>();
                foreach (var item in prop.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        list.Add(item.GetString()!.Trim());
                }
                if (list.Count > 0)
                    result[prop.Name] = list;
            }
        }
        catch { }
        return result;
    }

    private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    private static void SaveEndpointCache(string path, Dictionary<string, List<string>> cache, ILogger log)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            var obj = new JsonObject();
            foreach (var (host, ips) in cache)
            {
                var arr = new JsonArray();
                foreach (var ip in ips)
                    arr.Add(ip);
                obj[host] = arr;
            }
            AppPaths.WritePrivateText(path, obj.ToJsonString(IndentedJsonOptions));
        }
        catch (Exception ex)
        {
            log.Debug(ex, "[SuperStrict] Failed to persist endpoint IP cache");
        }
    }
}
