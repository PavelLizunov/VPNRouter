#nullable enable
using System.Buffers;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

internal static class SingBoxJsonSubscription
{
    private static readonly HashSet<string> StructuralTypes =
        new(StringComparer.OrdinalIgnoreCase) { "selector", "urltest", "direct", "block", "dns" };

    internal static bool LooksLikeSingBoxConfig(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty("outbounds", out var outbounds)
        && outbounds.ValueKind == JsonValueKind.Array;

    internal static List<string> ParseOutboundsToUris(JsonElement root, ILogger? logger = null) =>
        ParseOutboundsToUris(root, out _, logger);

    internal static List<string> ParseOutboundsToUris(JsonElement root, out bool skippedChains, ILogger? logger = null)
    {
        skippedChains = false;
        if (!LooksLikeSingBoxConfig(root)) return new List<string>();

        var rows = new NativeSubscriptionRows();
        // Endpoints share the tag namespace with outbounds.
        if (root.TryGetProperty("endpoints", out var endpoints) && endpoints.ValueKind == JsonValueKind.Array)
        {
            foreach (var endpoint in endpoints.EnumerateArray())
                rows.Add(Str(endpoint, "tag"), null, false, null);
        }

        var proxies = 0;
        foreach (var ob in root.GetProperty("outbounds").EnumerateArray())
        {
            if (ob.ValueKind != JsonValueKind.Object) continue;
            string? tag = null;
            string? via = null;
            string? uri = null;
            bool canChain = false;
            try
            {
                tag = Str(ob, "tag");
                var type = Str(ob, "type")?.ToLowerInvariant();
                if (!string.IsNullOrEmpty(type) && !StructuralTypes.Contains(type))
                {
                    proxies++;
                    via = ReadDetour(ob);
                    uri = MapOutbound(ob, type, out var skipReason);
                    if (uri is null)
                        logger?.Information("[SingBox] Skipped outbound ({Reason})", skipReason);
                    else
                        canChain = type switch
                        {
                            "vless" => CanChainVless(ob),
                            "vmess" => IsMappableVmess(ob),
                            "turnrelay" => CanChainTurnRelay(ob),
                            _ => false,
                        };
                }
            }
            catch (Exception)
            {
                uri = null;
                logger?.Warning("[SingBox] Skipped invalid outbound");
            }
            rows.Add(tag, via, canChain, uri);
        }

        var uris = rows.ToShareUris(out skippedChains);
        logger?.Debug("[SingBox] mapped {Count}/{Total} proxy outbounds to share URIs", uris.Count, proxies);
        return uris;
    }

    private static string? ReadDetour(JsonElement ob)
    {
        string? tag = null;
        var seen = false;
        foreach (var field in ob.EnumerateObject())
        {
            if (!field.Name.Equals("detour", StringComparison.OrdinalIgnoreCase)) continue;
            // A non-null empty dependency rejects an ambiguous or malformed declaration.
            if (seen || !field.NameEquals("detour")) return string.Empty;
            seen = true;
            if (field.Value.ValueKind == JsonValueKind.Null) continue;
            if (field.Value.ValueKind != JsonValueKind.String) return string.Empty;
            tag = field.Value.GetString();
        }
        return string.IsNullOrEmpty(tag) ? null : tag;
    }

    // Only link hops whose explicit dial, TLS and transport options survive the VLESS share-link mapping.
    private static bool CanChainVless(JsonElement ob) =>
        NativeSubscriptionRows.IsValidHost(Str(ob, "server")) && ob.EnumerateObject().All(p => p.Name switch
        {
            "type" or "tag" or "server" or "server_port" or "uuid" or "detour" => true,
            "flow" => p.Value.ValueKind == JsonValueKind.String,
            "packet_encoding" => p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() == "xudp",
            "tcp_keep_alive" or "tcp_keep_alive_interval" =>
                p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() == "30s",
            "tls" => CanChainTls(p.Value),
            "transport" => CanChainTransport(p.Value),
            _ => false,
        });

    private static bool CanChainTransport(JsonElement transport)
    {
        if (transport.ValueKind == JsonValueKind.Null) return true;
        if (transport.ValueKind != JsonValueKind.Object) return false;
        return Str(transport, "type") switch
        {
            null or "" or "tcp" => transport.EnumerateObject().All(p =>
                p.Name == "type" && p.Value.ValueKind == JsonValueKind.String),
            "grpc" => transport.EnumerateObject().All(p =>
                (p.Name is "type" or "service_name") && p.Value.ValueKind == JsonValueKind.String),
            "ws" => transport.EnumerateObject().All(p => p.Name == "headers"
                ? CanChainWsHeaders(p.Value)
                : (p.Name is "type" or "path") && p.Value.ValueKind == JsonValueKind.String),
            _ => false,
        };
    }

    private static bool CanChainWsHeaders(JsonElement headers) =>
        headers.ValueKind == JsonValueKind.Object && headers.EnumerateObject().Count() <= 1 &&
        headers.EnumerateObject().All(p => p.Name.Equals("Host", StringComparison.OrdinalIgnoreCase) &&
            (p.Value.ValueKind == JsonValueKind.String || (p.Value.ValueKind == JsonValueKind.Array &&
                p.Value.GetArrayLength() == 1 && p.Value[0].ValueKind == JsonValueKind.String)));

    private static bool CanChainTls(JsonElement tls)
    {
        if (tls.ValueKind == JsonValueKind.Null) return true;
        if (tls.ValueKind != JsonValueKind.Object) return false;
        var reality = Bool(Obj(tls, "reality") ?? default, "enabled");
        if (reality && (!Bool(tls, "enabled") || !Bool(Obj(tls, "utls") ?? default, "enabled")))
            return false;
        return tls.EnumerateObject().All(p => p.Name switch
        {
            "enabled" => p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "server_name" => p.Value.ValueKind == JsonValueKind.String,
            "insecure" => p.Value.ValueKind == JsonValueKind.False ||
                (!reality && p.Value.ValueKind == JsonValueKind.True),
            "alpn" => !reality && (CanMapAlpn(p.Value) ||
                (p.Value.ValueKind == JsonValueKind.Array && p.Value.EnumerateArray().All(CanMapAlpn))),
            "reality" => p.Value.ValueKind == JsonValueKind.Object && p.Value.EnumerateObject()
                .All(field => field.Name switch
                {
                    "enabled" => field.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                    "public_key" => field.Value.ValueKind == JsonValueKind.String,
                    "short_id" => field.Value.ValueKind == JsonValueKind.String &&
                        VlessUriParser.IsValidRealityShortId(field.Value.GetString()),
                    _ => false,
                }),
            "utls" => p.Value.ValueKind == JsonValueKind.Object && p.Value.EnumerateObject().All(field =>
                (field.Name == "fingerprint" && field.Value.ValueKind == JsonValueKind.String) ||
                (field.Name == "enabled" && field.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)) &&
                Bool(p.Value, "enabled") == !string.IsNullOrEmpty(Str(p.Value, "fingerprint")),
            _ => false,
        });
    }

    private static bool CanMapAlpn(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } s &&
        !s.Contains(',') && s.Trim() == s;

    private static string? MapOutbound(JsonElement ob, string type, out string? skipReason)
    {
        skipReason = null;

        var server = Str(ob, "server");
        if (string.IsNullOrWhiteSpace(server)) { skipReason = "missing server"; return null; }

        var port = Int(ob, "server_port");
        var mieruTransport = type == "mieru" ? Str(ob, "transport") : null;
        if (type == "mieru" && ob.TryGetProperty("port_bindings", out var bindings))
        {
            if (port != null || bindings.ValueKind != JsonValueKind.Array || bindings.GetArrayLength() != 1 ||
                bindings[0].ValueKind != JsonValueKind.Object ||
                bindings[0].EnumerateObject().Any(p => p.Name is not ("port" or "transport")))
                return Unsupported(out skipReason);
            port = Int(bindings[0], "port");
            mieruTransport = Str(bindings[0], "transport") ?? mieruTransport;
        }

        if (port is not { } serverPort || serverPort < 1 || serverPort > 65535)
        {
            skipReason = "missing or invalid server_port";
            return null;
        }

        var name = Str(ob, "tag");
        if (string.IsNullOrWhiteSpace(name)) name = server;

        var host = server.Contains(':') && !server.StartsWith('[') ? $"[{server}]" : server;
        var hostPort = $"{host}:{serverPort.ToString(CultureInfo.InvariantCulture)}";

        return type switch
        {
            "vless" => MapVless(ob, hostPort, name, out skipReason),
            "vmess" => MapVmess(ob, server, serverPort, name, out skipReason),
            "hysteria2" => MapHysteria2(ob, hostPort, name, out skipReason),
            "tuic" => MapTuic(ob, hostPort, name, out skipReason),
            "shadowsocks" => MapShadowsocks(ob, hostPort, name, out skipReason),
            "turnrelay" => MapTurnRelay(ob, server, serverPort, name, out skipReason),
            "trusttunnel" or "mieru" => MapNativeTransport(ob, type, hostPort, name, mieruTransport, out skipReason),
            _ => Unsupported(out skipReason),
        };
    }

    private static string? MapNativeTransport(JsonElement ob, string type, string hostPort, string name,
        string? mieruTransport, out string? skipReason)
    {
        var user = Str(ob, "username");
        var password = Str(ob, "password");
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(password))
            return Unsupported(out skipReason);

        var prefix = $"{type}://{Enc(user)}:{Enc(password)}@{hostPort}";
        if (type == "mieru")
        {
            if (ob.TryGetProperty("port_range", out _))
                return Unsupported(out skipReason);
            skipReason = null;
            return $"{prefix}?transport={Enc(mieruTransport ?? "tcp")}&multiplexing={Enc(Str(ob, "multiplexing") ?? "default")}"
                + $"&handshake={Enc(Str(ob, "handshake_mode") ?? "default")}#{Enc(name)}";
        }

        if (Obj(ob, "tls") is not { } tls || !Bool(tls, "enabled") || Bool(tls, "insecure") ||
            tls.EnumerateObject().Any(field => field.Name is not ("enabled" or "insecure" or "server_name" or "certificate_public_key_sha256")))
            return Unsupported(out skipReason);
        var query = new List<string>();
        if (Str(tls, "server_name") is { Length: > 0 } sni)
            query.Add($"sni={Enc(sni)}");
        query.Add(Bool(ob, "quic") ? "quic=1" : "quic=0");
        query.Add(ob.TryGetProperty("udp", out var udp) && udp.ValueKind == JsonValueKind.False ? "udp=0" : "udp=1");
        if (tls.TryGetProperty("certificate_public_key_sha256", out var pinValue))
        {
            if (pinValue.ValueKind == JsonValueKind.Array && pinValue.GetArrayLength() == 1)
                pinValue = pinValue[0];
            if (pinValue.ValueKind != JsonValueKind.String || pinValue.GetString() is not { } pin)
                return Unsupported(out skipReason);
            Span<byte> digest = stackalloc byte[32];
            if (!Convert.TryFromBase64String(pin, digest, out var written) || written != digest.Length)
                return Unsupported(out skipReason);
            query.Add($"pk_sha256={Convert.ToHexString(digest)}");
        }
        skipReason = null;
        return $"{prefix}?{string.Join("&", query)}#{Enc(name)}";
    }

    private static string? Unsupported(out string? skipReason)
    {
        skipReason = "unsupported protocol";
        return null;
    }

    private static string? MapVless(JsonElement ob, string hostPort, string name, out string? skipReason)
    {
        if (!HasSupportedFields(ob, CanMapVlessOutboundField))
        {
            skipReason = "unsupported VLESS outbound options";
            return null;
        }

        skipReason = null;
        var uuid = Str(ob, "uuid");
        if (string.IsNullOrEmpty(uuid)) { skipReason = "missing uuid"; return null; }

        var q = new List<(string Key, string? Val)>();

        ob.TryGetProperty("transport", out var transport);
        var transportType = Str(transport, "type")?.ToLowerInvariant();
        if (!CanMapVlessTransport(transport, transportType))
        {
            skipReason = "unsupported VLESS transport options";
            return null;
        }

        switch (transportType)
        {
            case null:
            case "":
            case "tcp":
                q.Add(("type", "tcp"));
                break;
            case "ws":
                q.Add(("type", "ws"));
                q.Add(("path", Str(transport, "path")));
                break;
            case "httpupgrade":
                q.Add(("type", "httpupgrade"));
                q.Add(("path", Str(transport, "path")));
                q.Add(("host", Str(transport, "host")));
                break;
            case "grpc":
                q.Add(("type", "grpc"));
                q.Add(("serviceName", Str(transport, "service_name")));
                break;
            case "xhttp":
                q.Add(("type", "xhttp"));
                q.Add(("mode", Str(transport, "mode")));
                q.Add(("path", Str(transport, "path")));
                q.Add(("host", Str(transport, "host") ?? HeaderValue(Obj(transport, "headers"), "Host")));
                q.Add(("x_padding_bytes", Str(transport, "x_padding_bytes")));
                if (Bool(transport, "no_grpc_header")) q.Add(("no_grpc_header", "1"));
                break;
            default:
                skipReason = "unsupported transport";
                return null;
        }

        if ((transportType is "ws" or "httpupgrade" or "xhttp") &&
            transport.TryGetProperty("headers", out var headers) &&
            !AddVlessHeaders(q, headers))
        {
            skipReason = "unsupported VLESS transport headers";
            return null;
        }

        q.Add(("packetEncoding", Str(ob, "packet_encoding")));

        ob.TryGetProperty("tls", out var tls);
        if (!MapVlessTlsOptions(tls, q))
        {
            skipReason = "unsupported VLESS TLS options";
            return null;
        }

        var tlsEnabled = Bool(tls, "enabled");
        var reality = Obj(tls, "reality") ?? default;
        var utls = Obj(tls, "utls") ?? default;
        var fingerprint = Str(utls, "fingerprint");
        if (string.IsNullOrEmpty(fingerprint)) fingerprint = "chrome";
        if (!Bool(utls, "enabled")) fingerprint = null;

        if (tlsEnabled && Bool(reality, "enabled"))
        {
            q.Add(("security", "reality"));
            q.Add(("sni", Str(tls, "server_name")));
            q.Add(("fp", fingerprint));
            q.Add(("pbk", Str(reality, "public_key")));
            q.Add(("sid", Str(reality, "short_id")));
        }
        else if (tlsEnabled)
        {
            q.Add(("security", "tls"));
            q.Add(("sni", Str(tls, "server_name")));
            q.Add(("fp", fingerprint));
            if (Bool(tls, "insecure")) q.Add(("allowInsecure", "1"));
        }
        else
        {
            q.Add(("security", "none"));
        }

        q.Add(("flow", Str(ob, "flow")));

        return $"vless://{Enc(uuid)}@{hostPort}{Query(q, "packetEncoding")}#{Enc(name)}";
    }

    private static bool CanMapVlessOutboundField(JsonProperty field) => field.Name switch
    {
        "type" or "tag" or "server" or "server_port" or "uuid" or "tls" or "transport" => true,
        "flow" or "detour" => IsOptionalString(field.Value),
        "packet_encoding" => field.Value.ValueKind == JsonValueKind.Null ||
            (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() is "" or "packetaddr" or "xudp"),
        "network" => IsDefaultVlessNetwork(field.Value),
        "multiplex" => !Bool(field.Value, "enabled") && HasSupportedFields(field.Value, option => option.Name switch
        {
            "enabled" or "padding" => IsOptionalBoolean(option.Value),
            "protocol" => IsOptionalString(option.Value),
            "max_connections" or "min_streams" or "max_streams" => IsOptionalInteger(option.Value),
            "brutal" => HasSupportedFields(option.Value, brutal => brutal.Name switch
            {
                "enabled" => IsOptionalBoolean(brutal.Value),
                "up_mbps" or "down_mbps" => IsOptionalInteger(brutal.Value),
                _ => false,
            }),
            _ => false,
        }),
        // UDP-over-TCP is not a VLESS field in sing-box. Some legacy feeds include an off switch.
        "udp_over_tcp" => IsOff(field.Value) || HasSupportedFields(field.Value, option => option.Name switch
        {
            "enabled" => IsOff(option.Value),
            "version" => option.Value.ValueKind == JsonValueKind.Null ||
                (option.Value.ValueKind == JsonValueKind.Number && option.Value.TryGetByte(out _)),
            _ => false,
        }),
        // Match the resolver and keepalive settings the app writes when rebuilding a VLESS outbound.
        "domain_resolver" => field.Value.ValueKind == JsonValueKind.Null ||
            (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() is "" or "local-dns") ||
            (Str(field.Value, "server") == "local-dns" && HasSupportedFields(field.Value, option => option.Name switch
            {
                "server" => true,
                "strategy" => option.Value.ValueKind == JsonValueKind.Null ||
                    (option.Value.ValueKind == JsonValueKind.String && option.Value.GetString() is "" or "as_is"),
                _ => false,
            })),
        "tcp_keep_alive" or "tcp_keep_alive_interval" => IsDefaultDuration(field.Value) ||
            (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() == "30s"),
        "connect_timeout" or "fallback_delay" => IsDefaultDuration(field.Value),
        "bind_interface" or "protect_path" or "netns" => field.Value.ValueKind == JsonValueKind.Null ||
            (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() == ""),
        "bind_address_no_port" or "reuse_addr" or "tcp_fast_open" or "tcp_multi_path" or
            "disable_tcp_keep_alive" or "udp_fragment" => IsOff(field.Value),
        "routing_mark" => field.Value.ValueKind == JsonValueKind.Null || IsZero(field.Value),
        "inet4_bind_address" or "inet6_bind_address" or "network_strategy" => field.Value.ValueKind == JsonValueKind.Null,
        "network_type" or "fallback_network_type" => field.Value.ValueKind == JsonValueKind.Null ||
            (field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() == 0),
        "domain_strategy" => field.Value.ValueKind == JsonValueKind.Null ||
            (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() is "" or "as_is"),
        _ => false,
    };

    private static bool IsDefaultVlessNetwork(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind != JsonValueKind.Array) return false;
        if (value.GetArrayLength() == 0) return true;
        return value.GetArrayLength() == 2 && value[0].ValueKind == JsonValueKind.String &&
            value[1].ValueKind == JsonValueKind.String &&
            (value[0].GetString(), value[1].GetString()) is ("tcp", "udp") or ("udp", "tcp");
    }

    private static bool CanMapVlessTransport(JsonElement transport, string? type) =>
        transport.ValueKind == JsonValueKind.Undefined || HasSupportedFields(transport, field => field.Name switch
        {
            "type" => IsOptionalString(field.Value),
            "path" when type is "ws" or "httpupgrade" or "xhttp" => IsOptionalString(field.Value),
            "headers" when type is "ws" or "httpupgrade" or "xhttp" => true,
            // The WebSocket client only consults the header name when MaxEarlyData is positive.
            "max_early_data" when type == "ws" => field.Value.ValueKind == JsonValueKind.Null || IsZero(field.Value),
            "early_data_header_name" when type == "ws" => IsOptionalString(field.Value),
            "service_name" when type == "grpc" => IsOptionalString(field.Value),
            "idle_timeout" or "ping_timeout" when type == "grpc" => IsDefaultDuration(field.Value),
            "permit_without_stream" when type == "grpc" => IsOff(field.Value),
            "host" when type is "httpupgrade" or "xhttp" => IsOptionalString(field.Value),
            "mode" or "x_padding_bytes" when type == "xhttp" => IsOptionalString(field.Value),
            "no_grpc_header" when type == "xhttp" => IsOptionalBoolean(field.Value),
            "xmux" when type == "xhttp" => HasSupportedFields(field.Value, _ => false),
            _ => false,
        });

    private static bool AddVlessHeaders(List<(string Key, string? Val)> q, JsonElement headers)
    {
        var values = new JsonObject();
        if (!HasSupportedFields(headers, header =>
        {
            var value = header.Value;
            if (value.ValueKind == JsonValueKind.Null ||
                (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0)) return true;
            if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 1) value = value[0];
            if (value.ValueKind != JsonValueKind.String) return false;
            values.Add(header.Name, value.GetString());
            return true;
        })) return false;

        if (values.Count > 0) q.Add(("headers", values.ToJsonString()));
        return true;
    }

    private static bool IsOff(JsonElement value) =>
        value.ValueKind is JsonValueKind.False or JsonValueKind.Null;

    private static bool IsOptionalInteger(JsonElement value) => value.ValueKind == JsonValueKind.Null ||
        (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _));

    private static bool IsDefaultDuration(JsonElement value) => value.ValueKind == JsonValueKind.Null ||
        (value.ValueKind == JsonValueKind.String && value.GetString() is "0" or "0s");

    private static bool MapVlessTlsOptions(JsonElement tls, List<(string Key, string? Val)> q)
    {
        if (tls.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return true;
        if (tls.ValueKind != JsonValueKind.Object ||
            !TryReadUniqueProperty(tls, "enabled", out var enabled) ||
            (enabled.ValueKind != JsonValueKind.Undefined && !IsOptionalBoolean(enabled)))
            return false;
        if (enabled.ValueKind != JsonValueKind.True) return true;

        var reality = Obj(tls, "reality") ?? default;
        var usesReality = Bool(reality, "enabled");
        if (usesReality && (!Bool(Obj(tls, "utls") ?? default, "enabled") ||
            !VlessUriParser.IsValidRealityShortId(Str(reality, "short_id"))))
            return false;
        if (!HasSupportedFields(tls, field => field.Name switch
        {
            "enabled" or "fragment" or "record_fragment" => IsOptionalBoolean(field.Value),
            "server_name" => IsOptionalString(field.Value),
            "insecure" => IsOptionalBoolean(field.Value) && (!usesReality || field.Value.ValueKind != JsonValueKind.True),
            "alpn" => field.Value.ValueKind == JsonValueKind.Null || CanMapAlpn(field.Value) ||
                (field.Value.ValueKind == JsonValueKind.Array && field.Value.EnumerateArray().All(CanMapAlpn)),
            "fragment_fallback_delay" => field.Value.ValueKind == JsonValueKind.String,
            "certificate" or "certificate_public_key_sha256" => true,
            "utls" => HasSupportedFields(field.Value, option => option.Name switch
            {
                "enabled" => IsOptionalBoolean(option.Value),
                "fingerprint" => IsOptionalString(option.Value),
                _ => false,
            }),
            "reality" => HasSupportedFields(field.Value, option => option.Name switch
            {
                "enabled" => IsOptionalBoolean(option.Value),
                "public_key" or "short_id" => IsOptionalString(option.Value),
                _ => false,
            }),
            "ech" => HasSupportedFields(field.Value, option => option.Name switch
            {
                "enabled" => option.Value.ValueKind is JsonValueKind.False or JsonValueKind.Null,
                "pq_signature_schemes_enabled" or "dynamic_record_sizing_disabled" => IsOptionalBoolean(option.Value),
                "config" or "config_path" or "query_server_name" => true,
                _ => false,
            }),
            "disable_sni" or "kernel_tx" or "kernel_rx" =>
                field.Value.ValueKind is JsonValueKind.False or JsonValueKind.Null,
            "engine" => field.Value.ValueKind == JsonValueKind.Null ||
                (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() is "" or "go"),
            "handshake_timeout" => field.Value.ValueKind == JsonValueKind.String &&
                field.Value.GetString() is "0" or "0s",
            "min_version" or "max_version" or "certificate_path" or "client_certificate_path" or
                "client_key_path" or "spoof" or "spoof_method" =>
                field.Value.ValueKind == JsonValueKind.Null ||
                (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() == ""),
            "client_certificate" or "client_key" => field.Value.ValueKind == JsonValueKind.Null ||
                (field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() == 0) ||
                (field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() == ""),
            "cipher_suites" or "curve_preferences" =>
                field.Value.ValueKind == JsonValueKind.Null ||
                (field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() == 0),
            _ => false,
        })) return false;

        q.Add(("alpn", StrList(tls, "alpn")));
        foreach (var key in new[] { "record_fragment", "fragment" })
        {
            if (tls.TryGetProperty(key, out var flag) && flag.ValueKind != JsonValueKind.Null)
                q.Add((key, flag.GetBoolean() ? "true" : "false"));
        }
        q.Add(("fragment_fallback_delay", Str(tls, "fragment_fallback_delay")));

        return AddTlsMaterial(q, tls, "certificate") &&
            AddTlsMaterial(q, tls, "certificate_public_key_sha256");
    }

    private static bool TryReadUniqueProperty(JsonElement obj, string name, out JsonElement value)
    {
        value = default;
        foreach (var field in obj.EnumerateObject())
        {
            if (!field.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (field.Name != name || value.ValueKind != JsonValueKind.Undefined) return false;
            value = field.Value;
        }
        return true;
    }

    private static bool HasSupportedFields(JsonElement value, Func<JsonProperty, bool> supported)
    {
        if (value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return value.EnumerateObject().All(field => names.Add(field.Name) && supported(field));
    }

    private static bool IsOptionalBoolean(JsonElement value) =>
        value.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null;

    private static bool IsOptionalString(JsonElement value) =>
        value.ValueKind is JsonValueKind.String or JsonValueKind.Null;

    private static bool AddTlsMaterial(List<(string Key, string? Val)> q, JsonElement tls, string key)
    {
        if (!tls.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind == JsonValueKind.String && value.GetString() is { } material)
        {
            if (material.Length == 0) return key == "certificate";
            q.Add((key, material));
            return true;
        }

        if (value.ValueKind != JsonValueKind.Array) return false;
        bool hasMaterial = value.GetArrayLength() == 0;
        foreach (var part in value.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.String || part.GetString() is not { } text) return false;
            if (text.Length == 0 && key != "certificate") return false;
            hasMaterial |= !string.IsNullOrWhiteSpace(text);
            q.Add((key, text));
        }
        return hasMaterial;
    }

    private static string? MapVmess(
        JsonElement ob, string server, int port, string name, out string? skipReason)
    {
        skipReason = null;
        if (!IsMappableVmess(ob))
        {
            skipReason = "unsupported VMess option";
            return null;
        }

        var uuid = Str(ob, "uuid");
        if (!Guid.TryParse(uuid, out _)) { skipReason = "invalid uuid"; return null; }
        if (!VmessUriParser.TryNormalizeAeadSecurity(Str(ob, "security"), out var security))
        {
            skipReason = "non-AEAD VMess security";
            return null;
        }

        var transport = Obj(ob, "transport") ?? default;
        var transportType = Str(transport, "type")?.ToLowerInvariant();
        var net = "tcp";
        var path = string.Empty;
        var host = string.Empty;
        if (transportType is "ws")
        {
            net = "ws";
            path = Str(transport, "path") ?? "/";
            host = HeaderValue(Obj(transport, "headers"), "Host") ?? string.Empty;
        }

        var tls = Obj(ob, "tls") ?? default;
        var tlsEnabled = Bool(tls, "enabled");
        var sni = Str(tls, "server_name") ?? string.Empty;
        if (string.IsNullOrEmpty(host) && tlsEnabled) host = sni;

        var entry = new VlessServerEntry
        {
            Name = name,
            Protocol = "vmess",
            Server = server,
            Port = port,
            Uuid = uuid!,
            Security = tlsEnabled ? "tls" : "none",
            VmessSecurity = security,
            AlterId = 0,
            Tls = new VlessTlsConfig
            {
                Enabled = tlsEnabled,
                ServerName = tlsEnabled
                    ? (string.IsNullOrEmpty(sni) ? server : sni)
                    : string.Empty,
                Insecure = tlsEnabled && Bool(tls, "insecure"),
                Fingerprint = Str(Obj(tls, "utls") ?? default, "fingerprint") ?? string.Empty,
                Alpn = StrList(tls, "alpn") ?? string.Empty,
            },
            Transport = new VlessTransportConfig
            {
                Type = net,
                Path = net == "ws" ? (string.IsNullOrEmpty(path) ? "/" : path) : string.Empty,
                Headers = net == "ws" && !string.IsNullOrEmpty(host)
                    ? new Dictionary<string, string> { ["Host"] = host }
                    : new Dictionary<string, string>(),
            },
        };

        return VmessUriParser.BuildShareUri(entry);
    }

    private static bool IsMappableVmess(JsonElement ob) =>
        ob.EnumerateObject().All(p => p.Name switch
        {
            "type" or "tag" or "server" or "server_port" or "uuid" or "detour" => true,
            "security" => p.Value.ValueKind == JsonValueKind.String &&
                VmessUriParser.TryNormalizeAeadSecurity(p.Value.GetString(), out _),
            "alter_id" => IsZero(p.Value),
            "global_padding" => p.Value.ValueKind == JsonValueKind.False,
            "authenticated_length" => p.Value.ValueKind == JsonValueKind.False,
            "domain_resolver" => p.Value.ValueKind == JsonValueKind.String &&
                p.Value.GetString() == "local-dns",
            "packet_encoding" => p.Value.ValueKind == JsonValueKind.String &&
                string.IsNullOrEmpty(p.Value.GetString()),
            "tcp_keep_alive" or "tcp_keep_alive_interval" =>
                p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() == "30s",
            "tls" => CanMapVmessTls(p.Value),
            "transport" => CanMapVmessTransport(p.Value),
            _ => false,
        });

    private static bool IsZero(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)) return n == 0;
        return value.ValueKind == JsonValueKind.String && value.GetString() == "0";
    }

    private static bool CanMapVmessTls(JsonElement tls)
    {
        if (tls.ValueKind == JsonValueKind.Null) return true;
        if (tls.ValueKind != JsonValueKind.Object) return false;
        return tls.EnumerateObject().All(p => p.Name switch
        {
            "enabled" => p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "server_name" => p.Value.ValueKind == JsonValueKind.String,
            "insecure" => p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "alpn" => p.Value.ValueKind == JsonValueKind.String ||
                (p.Value.ValueKind == JsonValueKind.Array &&
                    p.Value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String)),
            "utls" => p.Value.ValueKind == JsonValueKind.Object &&
                p.Value.EnumerateObject().All(field =>
                    (field.Name == "fingerprint" && field.Value.ValueKind == JsonValueKind.String) ||
                    (field.Name == "enabled" && field.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)) &&
                Bool(p.Value, "enabled") == !string.IsNullOrEmpty(Str(p.Value, "fingerprint")),
            _ => false,
        });
    }

    private static bool CanMapVmessTransport(JsonElement transport)
    {
        if (transport.ValueKind == JsonValueKind.Null) return true;
        if (transport.ValueKind != JsonValueKind.Object) return false;
        return Str(transport, "type")?.ToLowerInvariant() switch
        {
            null or "" or "tcp" => transport.EnumerateObject().All(p =>
                p.Name == "type" && p.Value.ValueKind == JsonValueKind.String),
            "ws" => transport.EnumerateObject().All(p => p.Name switch
            {
                "type" or "path" => p.Value.ValueKind == JsonValueKind.String,
                "headers" => CanChainWsHeaders(p.Value),
                "max_early_data" => IsZero(p.Value),
                _ => false,
            }),
            _ => false,
        };
    }

    // Only a complete turnrelay document that survives the URI round trip may
    // become a chain upstream. Unknown fields reject the hop instead of silently
    // dropping dialer, TLS or credential options.
    private static bool CanChainTurnRelay(JsonElement ob)
    {
        if (!TurnRelayConfig.IsLiteralIp(Str(ob, "server")) ||
            Int(ob, "server_port") is not { } port || port is < 1 or > 65535 ||
            string.IsNullOrEmpty(Str(ob, "password")) ||
            string.IsNullOrEmpty(Str(ob, "turn_username")) ||
            string.IsNullOrEmpty(Str(ob, "turn_password")) ||
            !TurnRelayUriParserRules.IsValidHostPort(Str(ob, "turn_server")) ||
            Str(ob, "server_fingerprint") is not { } fingerprint ||
            !TurnRelayConfig.IsFingerprint(fingerprint))
            return false;

        var mode = Str(ob, "mode");
        if (!string.IsNullOrEmpty(mode) && mode is not ("srtp" or "dtls")) return false;
        var provider = Str(ob, "provider");
        if (!string.IsNullOrEmpty(provider) && provider != TurnRelayConfig.DefaultProvider) return false;
        var serverType = Str(ob, "server_type");
        if (!string.IsNullOrEmpty(serverType) && serverType != TurnRelayConfig.DefaultServerType) return false;
        if (Int(ob, "connections") is { } connections && (connections < 0 || connections > 60)) return false;

        return ob.EnumerateObject().All(property => property.Name switch
        {
            "type" or "tag" or "server" or "turn_server" or "turn_username" or
                "turn_password" or "password" or "server_fingerprint" or "provider" or
                "server_type" or "mode" => property.Value.ValueKind == JsonValueKind.String,
            "server_port" or "connections" => property.Value.ValueKind == JsonValueKind.Number,
            "udp" => property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "domain_resolver" => CanMapTurnRelayResolver(property.Value),
            _ => false,
        });
    }

    private static bool CanMapTurnRelayResolver(JsonElement resolver) =>
        (resolver.ValueKind == JsonValueKind.String && resolver.GetString() == "local-dns") ||
        (resolver.ValueKind == JsonValueKind.Object &&
            resolver.EnumerateObject().All(property => property.Name switch
            {
                "server" => property.Value.ValueKind == JsonValueKind.String &&
                    property.Value.GetString() == "local-dns",
                "strategy" => property.Value.ValueKind == JsonValueKind.String &&
                    property.Value.GetString() == "prefer_ipv4",
                _ => false,
            }));

    private static string? MapTurnRelay(
        JsonElement ob, string server, int port, string name, out string? skipReason)
    {
        skipReason = null;
        if (!TurnRelayUriParser.IsValidId(Str(ob, "tag")))
        {
            skipReason = "turnrelay tag is not a valid outbound id";
            return null;
        }
        if (!CanChainTurnRelay(ob))
        {
            skipReason = "unsupported turnrelay option";
            return null;
        }
        if (!TurnRelayConfig.IsLiteralIp(server))
        {
            skipReason = "turnrelay server is not an IP literal";
            return null;
        }

        var connections = Int(ob, "connections") ?? 0;
        if (connections == 0) connections = TurnRelayConfig.DefaultConnections;
        var mode = Str(ob, "mode");
        if (string.IsNullOrEmpty(mode)) mode = TurnRelayConfig.DefaultMode;
        var provider = Str(ob, "provider");
        if (string.IsNullOrEmpty(provider)) provider = TurnRelayConfig.DefaultProvider;
        var serverType = Str(ob, "server_type");
        if (string.IsNullOrEmpty(serverType)) serverType = TurnRelayConfig.DefaultServerType;

        var buffer = new ArrayBufferWriter<byte>();
        try
        {
            using var writer = new Utf8JsonWriter(buffer);
            writer.WriteStartObject();
            writer.WriteString("id", Str(ob, "tag"));
            writer.WriteString("provider", provider);
            writer.WriteString("server_type", serverType);
            writer.WriteString("server", server);
            writer.WriteNumber("server_port", port);
            writer.WriteString("turn_server", Str(ob, "turn_server"));
            writer.WriteString("turn_username", Str(ob, "turn_username"));
            writer.WriteString("turn_password", Str(ob, "turn_password"));
            writer.WriteString("password", Str(ob, "password"));
            writer.WriteString("server_fingerprint", Str(ob, "server_fingerprint")!.ToLowerInvariant());
            writer.WriteNumber("connections", connections);
            writer.WriteString("mode", mode);
            writer.WriteBoolean("udp", !ob.TryGetProperty("udp", out var udpNode) || udpNode.GetBoolean());
            writer.WriteEndObject();
            writer.Flush();
            return $"{TurnRelayUriParser.Prefix}{TurnRelayUriParser.Base64UrlEncode(buffer.WrittenSpan)}#{Enc(name)}";
        }
        finally
        {
            buffer.Clear();
        }
    }

    private static string? MapHysteria2(JsonElement ob, string hostPort, string name, out string? skipReason)
    {
        skipReason = null;
        var password = Str(ob, "password");
        if (string.IsNullOrEmpty(password)) { skipReason = "missing password"; return null; }

        var tls = Obj(ob, "tls") ?? default;
        var obfs = Obj(ob, "obfs") ?? default;
        var q = new List<(string Key, string? Val)>
        {
            ("sni", Str(tls, "server_name")),
            ("obfs", Str(obfs, "type")),
            ("obfs-password", Str(obfs, "password")),
        };
        if (Bool(tls, "insecure")) q.Add(("insecure", "1"));
        var up = Int(ob, "up_mbps");
        if (up is > 0) q.Add(("up", up.Value.ToString(CultureInfo.InvariantCulture)));
        var down = Int(ob, "down_mbps");
        if (down is > 0) q.Add(("down", down.Value.ToString(CultureInfo.InvariantCulture)));

        return $"hysteria2://{Enc(password)}@{hostPort}{Query(q)}#{Enc(name)}";
    }

    private static string? MapTuic(JsonElement ob, string hostPort, string name, out string? skipReason)
    {
        skipReason = null;
        var uuid = Str(ob, "uuid");
        if (string.IsNullOrEmpty(uuid)) { skipReason = "missing uuid"; return null; }

        var tls = Obj(ob, "tls") ?? default;
        var q = new List<(string Key, string? Val)>
        {
            ("sni", Str(tls, "server_name")),
            ("congestion_control", Str(ob, "congestion_control")),
            ("udp_relay_mode", Str(ob, "udp_relay_mode")),
            ("alpn", StrList(tls, "alpn")),
        };
        if (Bool(tls, "insecure")) q.Add(("insecure", "1"));

        return $"tuic://{Enc(uuid)}:{Enc(Str(ob, "password") ?? string.Empty)}@{hostPort}{Query(q)}#{Enc(name)}";
    }

    private static string? MapShadowsocks(JsonElement ob, string hostPort, string name, out string? skipReason)
    {
        skipReason = null;
        var method = Str(ob, "method");
        var password = Str(ob, "password");
        if (string.IsNullOrEmpty(method) || string.IsNullOrEmpty(password))
        {
            skipReason = "missing method or password";
            return null;
        }

        var plugin = Str(ob, "plugin");
        var pluginOpts = Str(ob, "plugin_opts");
        var q = new List<(string Key, string? Val)>();
        if (!string.IsNullOrEmpty(plugin))
            q.Add(("plugin", string.IsNullOrEmpty(pluginOpts) ? plugin : $"{plugin};{pluginOpts}"));

        return $"ss://{Enc(method)}:{Enc(password)}@{hostPort}{Query(q)}#{Enc(name)}";
    }

    private static string? Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static JsonElement? Obj(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object
            ? v
            : null;

    private static bool Bool(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int? Int(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String
            && int.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var s)) return s;
        return null;
    }

    private static string? StrList(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.String) return v.GetString();
        if (v.ValueKind != JsonValueKind.Array) return null;
        var items = v.EnumerateArray()
            .Where(e => e.ValueKind == JsonValueKind.String)
            .Select(e => e.GetString())
            .Where(s => !string.IsNullOrEmpty(s));
        var joined = string.Join(",", items);
        return joined.Length == 0 ? null : joined;
    }

    private static string? HeaderValue(JsonElement? headers, string name)
    {
        if (headers is not { ValueKind: JsonValueKind.Object } h) return null;
        foreach (var p in h.EnumerateObject())
        {
            if (!p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
            if (p.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in p.Value.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(item.GetString()))
                        return item.GetString();
            }
        }
        return null;
    }

    private static string Enc(string s) => Uri.EscapeDataString(s);

    private static string Query(List<(string Key, string? Val)> parts, string? keepEmptyKey = null)
    {
        var joined = string.Join("&", parts
            .Where(kv => !string.IsNullOrEmpty(kv.Val) || (kv.Val != null && kv.Key == keepEmptyKey))
            .Select(kv => $"{kv.Key}={Enc(kv.Val!)}"));
        return joined.Length == 0 ? string.Empty : "?" + joined;
    }
}
