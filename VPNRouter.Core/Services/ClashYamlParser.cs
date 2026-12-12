#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Text;
using Serilog;
using VPNRouter.Core.Models;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NodeDeserializers;
using YamlDotNet.Serialization.ObjectFactories;

namespace VPNRouter.Core.Services;

internal static class ClashYamlParser
{
    internal static bool LooksLikeClashYaml(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return false;
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("proxies:", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    internal static List<string> ParseProxiesToUris(string body, ILogger? logger = null)
        => ParseProxiesToUris(body, out _, logger);

    internal static List<string> ParseProxiesToUris(string body, out bool skippedChains, ILogger? logger = null) =>
        ParseProxiesToUris(body, out skippedChains, out _, logger);

    internal static List<string> ParseProxiesToUris(string body, out bool skippedChains,
        out string? rejectedOption, ILogger? logger = null)
    {
        skippedChains = false;
        rejectedOption = null;

        const int MaxBodyChars = 8 * 1024 * 1024;
        if (body.Length > MaxBodyChars)
        {
            logger?.Warning("[Clash] YAML body too large ({Len} chars > {Max}) — skipping parse",
                body.Length, MaxBodyChars);
            return [];
        }

        Dictionary<object, object>? document;
        var scalarTypes = new Dictionary<string, Type>(ReferenceEqualityComparer.Instance);
        try
        {
            var factory = new DefaultObjectFactory();
            var de = new DeserializerBuilder().IgnoreUnmatchedProperties()
                .WithObjectFactory(type => type == typeof(Dictionary<object, object>) || type == typeof(IDictionary<object, object>)
                    ? new ProxyMap() : factory.Create(type))
                .WithAttemptingUnquotedStringTypeDeserialization()
                .WithNodeDeserializer(inner => new RecordScalarTypes(inner, scalarTypes),
                    registration => registration.InsteadOf<ScalarNodeDeserializer>())
                .Build();
            document = de.Deserialize<Dictionary<object, object>>(body);
        }
        catch (Exception)
        {
            logger?.Warning("[Clash] YAML deserialize failed");
            return [];
        }

        var mergeBudget = 100_000;
        var root = ReadRoutingMap(document, ref mergeBudget, out var rootResolved);
        if (root is null || !root.TryGetValue("proxies", out var proxiesObj)
            || proxiesObj is not IEnumerable<object> proxies)
        {
            return [];
        }

        var rows = new NativeSubscriptionRows();
        var allowChains = rootResolved || root.ContainsKey("proxy-groups");
        // Clash groups and built-ins are routing choices, never concrete upstream proxies.
        foreach (var name in new[] { "DIRECT", "REJECT", "REJECT-DROP", "PASS", "COMPATIBLE", "GLOBAL" })
            rows.Add(name, null, false, null);
        if (root.TryGetValue("proxy-groups", out var groupsObj) && groupsObj is IEnumerable<object> groups)
        {
            foreach (var group in groups)
            {
                if (ReadRoutingMap(group, ref mergeBudget, out var resolved) is not { } groupMap) continue;
                var groupName = Str(groupMap, "name");
                allowChains &= resolved || groupName != null;
                rows.Add(groupName, null, false, null);
            }
        }

        foreach (var p in proxies)
        {
            var securityMaps = new List<Dictionary<object, object>>();
            if (ReadRoutingMap(p, ref mergeBudget, out var resolved, securityMaps) is not { } proxy) continue;
            var name = Str(proxy, "name");
            string? via = null;
            if (!resolved)
            {
                allowChains &= name != null;
                via = string.Empty;
            }
            else if (proxy.TryGetValue("dialer-proxy", out var dialer) && dialer is not "")
                via = dialer as string ?? string.Empty;

            string? uri = null;
            try
            {
                var isVless = Str(proxy, "type")?.Equals("vless", StringComparison.OrdinalIgnoreCase) == true;
                if (isVless && securityMaps.Any(map => map is ProxyMap tracked && tracked.RepeatedKeys.Contains("<<")))
                    throw new UnsupportedServerOptionException(VlessSecurityOptions.Security);
                if (resolved)
                {
                    var mode = isVless ? ReadVlessSecurity(proxy, securityMaps, scalarTypes) : null;
                    uri = MapProxyToUri(proxy, mode);
                }
            }
            catch (UnsupportedServerOptionException ex)
            {
                rejectedOption = VlessSecurityOptions.PreferRejection(rejectedOption, ex.Option);
                logger?.Information("[Clash] Skipped unsupported option {Option}", ex.Option);
            }
            catch (Exception)
            {
                logger?.Warning("[Clash] Skipped invalid proxy entry");
            }
            rows.Add(name, via, uri != null && CanChain(proxy), uri);
        }

        var uris = rows.ToShareUris(out skippedChains, allowChains);
        logger?.Debug("[Clash] mapped {Count}/{Total} proxies to share URIs", uris.Count, proxies.Count());
        return uris;
    }

    // The document-wide YamlDotNet merge parser rejects inline merge maps. Resolve
    // only root, proxy and group fields so an unsupported merge does not discard other rows.
    private static Dictionary<string, object>? ReadRoutingMap(object? value, ref int budget, out bool resolved,
        List<Dictionary<object, object>>? sourceMaps = null)
    {
        resolved = true;
        if (value is not Dictionary<object, object> local) return null;
        string? dialerSpelling = null;
        if (!local.ContainsKey("<<"))
        {
            sourceMaps?.Add(local);
            resolved = HasConsistentDialerKey(local, ref dialerSpelling);
            return ToStringMap(local);
        }

        var fields = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<object>();
        pending.Push(local);
        while (pending.TryPop(out var node))
        {
            if (node is Dictionary<object, object> source && source.Count < budget)
            {
                budget -= 1 + source.Count;
                sourceMaps?.Add(source);
                if (!HasConsistentDialerKey(source, ref dialerSpelling)) break;
                // Explicit keys win, even if the merge appears after them.
                foreach (var pair in source)
                    if (pair.Key is string key && key != "<<") fields.TryAdd(key, pair.Value);
                if (source.TryGetValue("<<", out var merge)) pending.Push(merge);
            }
            else if (node is List<object> sources && sources.Count < budget)
            {
                budget -= 1 + sources.Count;
                if (!sources.All(item => item is Dictionary<object, object>)) break;
                for (int i = sources.Count - 1; i >= 0; i--) pending.Push(sources[i]);
            }
            else
            {
                break;
            }
            if (pending.Count == 0)
                return fields.Where(pair => pair.Value != null)
                    .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        }
        resolved = false;
        return ToStringMap(local);
    }

    private static bool HasConsistentDialerKey(Dictionary<object, object> map, ref string? spelling)
    {
        foreach (var key in map.Keys)
        {
            if (key is not string text || !text.Equals("dialer-proxy", StringComparison.OrdinalIgnoreCase)) continue;
            if (spelling != null && text != spelling) return false;
            spelling = text;
        }
        return true;
    }

    // A stand-alone URI can use the existing best-effort importer. Both hops of a
    // chain must retain all their effective transport, TLS and dialing options.
    private static bool CanChain(Dictionary<string, object> proxy)
    {
        var network = Str(proxy, "network") ?? "tcp";
        if (Str(proxy, "type") != "vless" || network is not ("tcp" or "ws" or "grpc")
            || !NativeSubscriptionRows.IsValidHost(Str(proxy, "server"))
            || !ushort.TryParse(Str(proxy, "port"), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port == 0)
            return false;

        return proxy.All(pair => pair.Key switch
        {
            "name" or "type" or "server" or "uuid" or "flow" or "network" or "dialer-proxy"
                or "sni" or "servername" or "client-fingerprint" => pair.Value is string,
            "port" => true,
            "security" or "encryption" => true,
            "tls" => bool.TryParse(pair.Value.ToString(), out _),
            "udp" => Bool(proxy, "udp"),
            "packet-encoding" or "packet-addr" or "xudp" => true,
            "skip-cert-verify" => bool.TryParse(pair.Value.ToString(), out var skip) && !skip,
            "alpn" => Bool(proxy, "tls") && !proxy.ContainsKey("reality-opts")
                && (CanMapAlpn(pair.Value) || (pair.Value is IEnumerable<object> alpn && alpn.All(CanMapAlpn))),
            "reality-opts" => ToStringMap(pair.Value) is { } reality && reality.All(option =>
                option.Value is string s && (option.Key == "public-key"
                    || (option.Key == "short-id" && VlessUriParser.IsValidRealityShortId(s)))),
            "grpc-opts" => network == "grpc" && ToStringMap(pair.Value) is { } grpc
                && grpc.All(option => option.Key == "grpc-service-name" && option.Value is string),
            "ws-opts" => network == "ws" && ToStringMap(pair.Value) is { } ws && CanMapWsOptions(ws),
            _ => false,
        });
    }

    private static bool CanMapWsOptions(Dictionary<string, object> ws) => ws.All(option => option.Key switch
    {
        "path" or "early-data-header-name" => option.Value is string,
        "max-early-data" => uint.TryParse(option.Value.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out _),
        "v2ray-http-upgrade" or "v2ray-http-upgrade-fast-open" => bool.TryParse(option.Value.ToString(), out _),
        "headers" => ToStringMap(option.Value) is { Count: <= 1 } headers && headers.All(header =>
            header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) && header.Value is string),
        _ => false,
    });

    private static bool CanMapAlpn(object value) =>
        value is string { Length: > 0 } s && !s.Contains(',') && s.Trim() == s;

    private static string? MapProxyToUri(Dictionary<string, object> p, string? vlessSecurity)
    {
        var type = Str(p, "type")?.ToLowerInvariant();
        var server = Str(p, "server");
        var port = Str(p, "port");
        var name = Str(p, "name") ?? server ?? "node";
        if (string.IsNullOrEmpty(server)) return null;
        if (type is "hysteria2" or "hy2") return MapHysteria2(p, server, port, name);
        if (string.IsNullOrEmpty(port)) return null;

        return type switch
        {
            "vless" => MapVless(p, server!, port!, name, vlessSecurity!),
            "tuic" => MapTuic(p, server!, port!, name),
            "ss" or "shadowsocks" => MapShadowsocks(p, server!, port!, name),
            _ => null,
        };
    }

    private static string? MapVless(Dictionary<string, object> p, string server, string port, string name, string security)
    {
        var uuid = Str(p, "uuid") ?? "";
        var q = new List<(string, string?)>();

        var network = Str(p, "network") ?? "tcp";
        var transport = network;
        var sni = Str(p, "servername") ?? Str(p, "sni");
        var encoding = Str(p, "packet-encoding");
        if ((encoding != null && encoding is not ("" or "xudp" or "packetaddr" or "packet")) ||
            (p.ContainsKey("packet-addr") && !bool.TryParse(Str(p, "packet-addr"), out _)) ||
            (p.ContainsKey("xudp") && !bool.TryParse(Str(p, "xudp"), out _)))
            throw new UnsupportedServerOptionException("VLESS packet_encoding");
        if (encoding is "packetaddr" or "packet" || Bool(p, "packet-addr")) q.Add(("packetEncoding", "packetaddr"));

        var reality = SubMap(p, "reality-opts");
        bool tls = Bool(p, "tls");
        q.Add(("security", security));
        if (reality is not null)
        {
            q.Add(("pbk", Str(reality, "public-key")));
            q.Add(("sid", Str(reality, "short-id")));
        }

        q.Add(("flow", Str(p, "flow")));
        q.Add(("fp", Str(p, "client-fingerprint")));
        var alpn = StrList(p, "alpn");
        if (alpn is not null) q.Add(("alpn", alpn));

        if (network == "ws")
        {
            var ws = SubMap(p, "ws-opts");
            if (p.ContainsKey("ws-opts") && (ws == null || ws.ContainsKey("<<")))
                throw new UnsupportedServerOptionException("VLESS WebSocket options");
            if (ws is not null)
            {
                var rawOptions = (Dictionary<object, object>)p["ws-opts"];
                var upgrade = ReadWsFlag(rawOptions, "v2ray-http-upgrade");
                var fastOpen = ReadWsFlag(rawOptions, "v2ray-http-upgrade-fast-open");
                if (!upgrade && ws.TryGetValue("early-data-header-name", out var header) && header is not string)
                    return null;
                var headers = SubMap(ws, "headers");
                if (ws.ContainsKey("headers") && (headers == null || headers.Count > 1 ||
                    headers.Any(header => !header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) || header.Value is not string)))
                    throw new UnsupportedServerOptionException("VLESS WebSocket headers");
                var path = Str(ws, "path");
                var host = headers?.Values.SingleOrDefault() as string;
                var earlyData = Str(ws, "max-early-data");
                var earlyDataHeader = Str(ws, "early-data-header-name");
                if (upgrade)
                {
                    if (fastOpen) throw new UnsupportedServerOptionException("VLESS HTTPUpgrade fast open");
                    if (!CanChain(p) || (!tls && (reality is not null || string.IsNullOrEmpty(host))))
                        throw new UnsupportedServerOptionException("VLESS HTTPUpgrade options");
                    transport = "httpupgrade";
                    path = MapUpgradePath(path, earlyData, earlyDataHeader);
                    if (string.IsNullOrEmpty(host)) host = server;
                    if (tls && string.IsNullOrEmpty(sni)) sni = host;
                }
                else
                {
                    q.Add(("ed", earlyData));
                    q.Add(("eh", earlyDataHeader));
                }
                q.Add(("path", path));
                q.Add(("host", host));
            }
        }
        else if (network == "grpc")
        {
            var grpc = SubMap(p, "grpc-opts");
            if (p.ContainsKey("grpc-authority") || p.ContainsKey("authority") ||
                grpc?.Keys.Any(key => key is "grpc-authority" or "authority") == true)
                throw new UnsupportedServerOptionException("VLESS gRPC authority");
            if (p.ContainsKey("grpc-opts") && (grpc == null ||
                grpc.Any(option => option.Key != "grpc-service-name" || option.Value is not string)))
                throw new UnsupportedServerOptionException("VLESS gRPC options");
            if (grpc is not null) q.Add(("serviceName", Str(grpc, "grpc-service-name")));
        }

        q.Add(("type", transport));
        q.Add(("sni", sni));
        if (!server.StartsWith('[') && Uri.CheckHostName(server) == UriHostNameType.IPv6)
            server = $"[{server}]";
        return $"vless://{Enc(uuid)}@{server}:{port}?{Query(q)}#{Enc(name)}";
    }

    private static string ReadVlessSecurity(Dictionary<string, object> proxy,
        List<Dictionary<object, object>> sourceMaps, Dictionary<string, Type> scalarTypes)
    {
        const string tlsOption = VlessSecurityOptions.Tls;
        const string realityOption = VlessSecurityOptions.Reality;
        bool IsText(object? value) => value is string text && !scalarTypes.ContainsKey(text);
        bool TryReadBoolean(object? value, out bool enabled) =>
            bool.TryParse(value?.ToString(), out enabled) &&
            (value is bool || value is string text && scalarTypes.GetValueOrDefault(text) == typeof(bool));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sourceMaps)
        {
            foreach (var field in ReadSecurityFields(source, seen, reality: false))
            {
                switch (field.Key)
                {
                    case "encryption" when field.Value is not string encryption || !VlessSecurityOptions.IsNone(encryption):
                        throw new UnsupportedServerOptionException(VlessSecurityOptions.Encryption);
                    case "security" when !IsText(field.Value):
                        throw new UnsupportedServerOptionException(VlessSecurityOptions.Security);
                    case "tls" when !TryReadBoolean(field.Value, out _):
                    case "skip-cert-verify" when !TryReadBoolean(field.Value, out var skip) || skip:
                    case "servername" or "sni" or "client-fingerprint" when !IsText(field.Value):
                    case "alpn" when !IsText(field.Value) &&
                        (field.Value is not IEnumerable<object> alpn || alpn.Any(item => !IsText(item))):
                        throw new UnsupportedServerOptionException(tlsOption);
                    case "reality-opts":
                        if (field.Value is not Dictionary<object, object> reality || reality.ContainsKey("<<") ||
                            ReadSecurityFields(reality, new(StringComparer.OrdinalIgnoreCase), reality: true)
                                .Any(option => !IsText(option.Value)))
                            throw new UnsupportedServerOptionException(realityOption);
                        break;
                }
            }
        }

        var hasReality = proxy.ContainsKey("reality-opts");
        if (hasReality && ((proxy.ContainsKey("tls") && !Bool(proxy, "tls")) ||
            (proxy.TryGetValue("alpn", out var realityAlpn) &&
                (realityAlpn is string { Length: > 0 } || realityAlpn is IEnumerable<object> protocols && protocols.Any()))))
            throw new UnsupportedServerOptionException(realityOption);
        var mode = hasReality ? "reality" : Bool(proxy, "tls") ? "tls" : "none";
        if (Str(proxy, "security") is { } declared && VlessSecurityOptions.ReadMode(declared) != mode)
            throw new UnsupportedServerOptionException(VlessSecurityOptions.Security);
        return mode;
    }

    private static IEnumerable<KeyValuePair<string, object?>> ReadSecurityFields(Dictionary<object, object> map,
        HashSet<string> seen, bool reality)
    {
        foreach (var field in map)
        {
            if (field.Key is not string name) continue;
            if (VlessSecurityOptions.IsPostQuantumVerification(name))
                throw new UnsupportedServerOptionException(VlessSecurityOptions.PostQuantumVerification);
            var key = name.ToLowerInvariant();
            var option = key switch
            {
                "encryption" when !reality => VlessSecurityOptions.Encryption,
                "security" when !reality => VlessSecurityOptions.Security,
                "tls" or "skip-cert-verify" or "servername" or "sni" or "client-fingerprint" or "alpn" when !reality =>
                    VlessSecurityOptions.Tls,
                "reality-opts" when !reality => VlessSecurityOptions.Reality,
                "public-key" or "short-id" when reality => VlessSecurityOptions.Reality,
                _ when !reality && IsUnsupportedVlessTlsKey(key) =>
                    throw new UnsupportedServerOptionException(VlessSecurityOptions.Tls),
                "reality" or "reality_opts" or "realityopts" or "server_name" or "server-name" or
                    "client_fingerprint" or "clientfingerprint" when !reality =>
                    throw new UnsupportedServerOptionException(VlessSecurityOptions.Security),
                _ when reality => throw new UnsupportedServerOptionException(VlessSecurityOptions.Reality),
                _ => null
            };
            if (option == null) continue;
            if (!seen.Add(key == "sni" ? "servername" : key) ||
                (map is ProxyMap tracked && tracked.RepeatedKeys.Contains(name)))
                throw new UnsupportedServerOptionException(option);
            yield return new(key, field.Value);
        }
    }

    private static bool IsUnsupportedVlessTlsKey(string key) =>
        key.Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal) is
            "skipcertverify" or "fingerprint" or "namecertverify" or "certificate" or "privatekey" or "pinsha256" or
            "echopts" or "shadowtlsopts" or "restlsopts" or "jlsopts";

    // Keep row-local duplicate evidence through YamlDotNet's last-write-wins mapping.
    private sealed class ProxyMap : Dictionary<object, object>, System.Collections.IDictionary, IDictionary<object, object>
    {
        internal HashSet<object> RepeatedKeys { get; } = [];

        object? System.Collections.IDictionary.this[object key]
        {
            get => TryGetValue(key, out var value) ? value : null;
            set => SetValue(key, value!);
        }

        object IDictionary<object, object>.this[object key]
        {
            get => this[key];
            set => SetValue(key, value);
        }

        void System.Collections.IDictionary.Add(object key, object? value) => SetValue(key, value!);
        void IDictionary<object, object>.Add(object key, object value) => SetValue(key, value);

        private void SetValue(object key, object value)
        {
            if (ContainsKey(key)) RepeatedKeys.Add(key);
            this[key] = value;
        }
    }

    // Preserve the original strings consumed by the converters and keep the
    // inferred type available to the VLESS validator.
    private sealed class RecordScalarTypes(INodeDeserializer inner, Dictionary<string, Type> types) : INodeDeserializer
    {
        public bool Deserialize(IParser reader, Type expectedType, Func<IParser, Type, object?> nestedObjectDeserializer,
            out object? value, ObjectDeserializer rootDeserializer)
        {
            var scalar = reader.Current as Scalar;
            if (!inner.Deserialize(reader, expectedType, nestedObjectDeserializer, out value, rootDeserializer)) return false;
            if (expectedType == typeof(object) && scalar != null && value != null && value is not string)
            {
                var copy = new string(scalar.Value.AsSpan());
                types.Add(copy, value.GetType());
                value = copy;
            }
            return true;
        }
    }

    private static bool ReadWsFlag(Dictionary<object, object> options, string name)
    {
        bool? flag = null;
        foreach (var option in options)
        {
            if (!string.Equals(option.Key?.ToString(), name, StringComparison.OrdinalIgnoreCase)) continue;
            if (!bool.TryParse(option.Value?.ToString(), out var enabled) || (flag.HasValue && flag != enabled))
                throw new UnsupportedServerOptionException("VLESS HTTPUpgrade options");
            flag = enabled;
        }
        return flag == true;
    }

    private static string MapUpgradePath(string? path, string? earlyData, string? header)
    {
        var transport = new VlessTransportConfig { Path = path ?? "/" };
        var options = new NameValueCollection();
        if (earlyData != null) options.Add("ed", earlyData);
        if (header != null) options.Add("eh", header);
        try
        {
            VlessUriParser.ApplyWebSocketEarlyData(transport, options, readPathEarlyData: true);
        }
        catch (FormatException)
        {
            throw new UnsupportedServerOptionException("VLESS HTTPUpgrade Early Data");
        }
        if (transport.MaxEarlyData > 0) throw new UnsupportedServerOptionException("VLESS HTTPUpgrade Early Data");
        return transport.Path;
    }

    private static string? MapHysteria2(Dictionary<string, object> p, string server, string? port, string name)
    {
        if (p.ContainsKey("hop-interval") || p.ContainsKey("hop-interval-max"))
            throw new UnsupportedServerOptionException("Hysteria2 hop_interval");
        string? portRanges = null;
        if (p.ContainsKey("ports"))
        {
            var spec = StrList(p, "ports") ?? throw new UnsupportedServerOptionException("Hysteria2 server_ports");
            portRanges = Hysteria2PortRanges.Normalize(spec, out var firstPort);
            port ??= firstPort.ToString(CultureInfo.InvariantCulture);
        }
        if (string.IsNullOrEmpty(port)) return null;
        if (!server.StartsWith('[') && Uri.CheckHostName(server) == UriHostNameType.IPv6) server = $"[{server}]";
        var password = Str(p, "password") ?? Str(p, "auth") ?? "";
        var q = new List<(string, string?)>
        {
            ("ports", portRanges),
            ("sni", Str(p, "sni") ?? Str(p, "servername")),
            ("obfs", Str(p, "obfs")),
            ("obfs-password", Str(p, "obfs-password")),
            ("up", Str(p, "up")),
            ("down", Str(p, "down")),
        };
        if (p.Keys.Any(key => key.Equals("fingerprint", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("pinSHA256", StringComparison.OrdinalIgnoreCase)))
            throw new UnsupportedServerOptionException("Hysteria2 fingerprint");
        if (Bool(p, "skip-cert-verify")) q.Add(("insecure", "1"));
        return $"hysteria2://{Enc(password)}@{server}:{port}?{Query(q)}#{Enc(name)}";
    }

    private static string MapTuic(Dictionary<string, object> p, string server, string port, string name)
    {
        var uuid = Str(p, "uuid") ?? "";
        var password = Str(p, "password") ?? "";
        var q = new List<(string, string?)>
        {
            ("sni", Str(p, "sni") ?? Str(p, "servername")),
            ("congestion-controller", Str(p, "congestion-controller")),
            ("congestion_control", Str(p, "congestion-control")),
            ("alpn", StrList(p, "alpn")),
            ("udp_relay_mode", Str(p, "udp-relay-mode")),
        };
        if (Bool(p, "skip-cert-verify")) q.Add(("allow_insecure", "1"));
        return $"tuic://{Enc(uuid)}:{Enc(password)}@{server}:{port}?{Query(q)}#{Enc(name)}";
    }

    private static string MapShadowsocks(Dictionary<string, object> p, string server, string port, string name)
    {
        var cipher = Str(p, "cipher") ?? "";
        var password = Str(p, "password") ?? "";
        var userInfo = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{cipher}:{password}"))
                              .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var query = new List<(string, string?)>();
        var plugin = Str(p, "plugin");
        if (!string.IsNullOrEmpty(plugin) || p.ContainsKey("plugin-opts"))
        {
            var options = SubMap(p, "plugin-opts");
            if (options == null || plugin is not ("obfs" or "v2ray-plugin"))
                throw new UnsupportedServerOptionException("Shadowsocks plugin-opts");

            var mode = Str(options, "mode");
            var host = Str(options, "host") ?? "bing.com";
            if (plugin == "obfs")
            {
                if (mode is not ("http" or "tls") || options.Keys.Any(key => key.ToLowerInvariant() is not ("mode" or "host")))
                    throw new UnsupportedServerOptionException("Shadowsocks plugin-opts");
                query.Add(("plugin", "obfs-local"));
                query.Add(("pluginopts", $"obfs={mode};obfs-host={EscapePluginOption(host)}"));
            }
            else
            {
                if (mode != "websocket" || options.Keys.Any(key => key.ToLowerInvariant() is not ("mode" or "host" or "path" or "tls" or "mux")))
                    throw new UnsupportedServerOptionException("Shadowsocks plugin-opts");
                var values = new List<string> { "mode=websocket", $"host={EscapePluginOption(host)}" };
                if (Str(options, "path") is { Length: > 0 } path) values.Add($"path={EscapePluginOption(path)}");
                if (ShadowsocksBoolean(options, "tls", false)) values.Add("tls");
                values.Add(ShadowsocksBoolean(options, "mux", true) ? "mux=1" : "mux=0");
                query.Add(("plugin", plugin));
                query.Add(("pluginopts", string.Join(';', values)));
            }
        }

        var uotVersion = Str(p, "udp-over-tcp-version");
        if (uotVersion is not (null or "0" or "1" or "2"))
            throw new UnsupportedServerOptionException("Shadowsocks udp-over-tcp-version");
        if (ShadowsocksBoolean(p, "udp-over-tcp", false))
        {
            query.Add(("uot", "1"));
            query.Add(("uot_version", uotVersion == "2" ? "2" : "1"));
        }
        if (!server.StartsWith('[') && Uri.CheckHostName(server) == UriHostNameType.IPv6) server = $"[{server}]";
        return $"ss://{userInfo}@{server}:{port}?{Query(query)}#{Enc(name)}";
    }

    private static string EscapePluginOption(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace(";", "\\;", StringComparison.Ordinal).Replace("=", "\\=", StringComparison.Ordinal);

    private static bool ShadowsocksBoolean(Dictionary<string, object> map, string key, bool fallback) =>
        !map.ContainsKey(key) ? fallback : bool.TryParse(Str(map, key), out var enabled) ? enabled :
            throw new UnsupportedServerOptionException($"Shadowsocks {key}");

    private static Dictionary<string, object>? ToStringMap(object? o)
    {
        if (o is Dictionary<object, object> raw)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in raw)
                if (kv.Key is not null && kv.Value is not null) d[kv.Key.ToString()!] = kv.Value;
            return d;
        }
        return null;
    }

    private static Dictionary<string, object>? SubMap(Dictionary<string, object> d, string key)
        => d.TryGetValue(key, out var v) ? ToStringMap(v) : null;

    private static string? Str(Dictionary<string, object> d, string key)
        => d.TryGetValue(key, out var v) && v is not null ? v.ToString() : null;

    private static bool Bool(Dictionary<string, object> d, string key)
        => d.TryGetValue(key, out var v) && v is not null
           && bool.TryParse(v.ToString(), out var b) && b;

    private static string? StrList(Dictionary<string, object> d, string key)
    {
        if (!d.TryGetValue(key, out var v) || v is null) return null;
        if (v is IEnumerable<object> seq)
        {
            var items = seq.Where(x => x is not null).Select(x => x!.ToString()).Where(s => !string.IsNullOrEmpty(s));
            var joined = string.Join(",", items);
            return string.IsNullOrEmpty(joined) ? null : joined;
        }
        return v.ToString();
    }

    private static string Enc(string s) => Uri.EscapeDataString(s);

    private static string Query(List<(string Key, string? Val)> parts)
        => string.Join("&", parts
            .Where(kv => kv.Val is not null && (kv.Val.Length != 0 || kv.Key is "ed" or "eh"))
            .Select(kv => $"{kv.Key}={Enc(kv.Val!)}"));
}
