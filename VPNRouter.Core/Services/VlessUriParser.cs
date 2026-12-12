using System.Collections.Specialized;
using System.Globalization;
using System.Web;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public static class VlessUriParser
{
    public static VlessServerEntry Parse(string uri)
    {
        uri = uri.Trim();

        if (!uri.StartsWith("vless://", StringComparison.OrdinalIgnoreCase))
            throw new FormatException($"Invalid VLESS URI: must start with vless://");

        var fakeUri = "https://" + uri.Substring("vless://".Length);

        if (!Uri.TryCreate(fakeUri, UriKind.Absolute, out var parsed))
            throw new FormatException($"Invalid VLESS URI: cannot parse");

        var uuid = Uri.UnescapeDataString(parsed.UserInfo);
        if (string.IsNullOrEmpty(uuid))
            throw new FormatException("Invalid VLESS URI: UUID is missing (expected vless://UUID@server:port)");

        var server = NormalizeHost(parsed.Host);
        var port = (parsed.Port > 0 && parsed.Port <= 65535) ? parsed.Port : 443;

        if (string.IsNullOrEmpty(server))
            throw new FormatException("Invalid VLESS URI: server is missing");

        var query = HttpUtility.ParseQueryString(parsed.Query);
        var security = ReadSecurity(query);
        if (Array.Exists(query.GetValues(null) ?? [], value =>
            string.Equals(value, "ed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "eh", StringComparison.OrdinalIgnoreCase)))
            throw new FormatException("VLESS WebSocket Early Data options require values.");

        var name = Uri.UnescapeDataString(parsed.Fragment.TrimStart('#'));

        var entry = new VlessServerEntry
        {
            Name = name,
            Server = server,
            Port = port,
            Uuid = uuid,
            Flow = query["flow"] ?? string.Empty,
            PacketEncoding = ReadPacketEncoding(query),
            Security = security,
            OutboundId = query["outbound"] ?? string.Empty,
            DetourVia = query["detour"] ?? string.Empty
        };

        var transportType = query["type"] ?? "tcp";
        var grpc = transportType.Equals("grpc", StringComparison.OrdinalIgnoreCase);
        if (grpc && (!string.IsNullOrEmpty(query["authority"]) || (query.GetValues(null) ?? []).Any(value =>
            string.Equals(value, "authority", StringComparison.OrdinalIgnoreCase))))
            throw new UnsupportedServerOptionException("VLESS gRPC authority");
        var webSocket = transportType.Equals("ws", StringComparison.OrdinalIgnoreCase);
        var httpUpgrade = transportType.Equals("httpupgrade", StringComparison.OrdinalIgnoreCase);
        entry.Transport = new VlessTransportConfig
        {
            Type = transportType,
            Path = grpc
                ? query["serviceName"] ?? query["service_name"] ?? ""
                : (webSocket || httpUpgrade ? query["path"] : query["spx"] ?? query["path"]) ?? "/"
        };

        if (webSocket)
            ApplyWebSocketEarlyData(entry.Transport, query, readPathEarlyData: query["ws_path_literal"] != "1");
        else if (query["ed"] != null || query["eh"] != null)
            throw new FormatException("VLESS Early Data requires WebSocket transport.");

        var host = query["host"];
        if (transportType.Equals("xhttp", StringComparison.OrdinalIgnoreCase))
        {
            if (!SingBoxFeatures.XhttpAvailable)
                throw new FormatException(
                    "XHTTP transport requires a sing-box-lx (with_xhttp) build. This build bundles " +
                    "upstream sing-box — use a tcp / ws / grpc VLESS server instead.");

            entry.Transport.Mode = query["mode"] ?? string.Empty;
            entry.Transport.XPaddingBytes = query["x_padding_bytes"] ?? query["xpad"] ?? string.Empty;
            entry.Transport.NoGrpcHeader =
                string.Equals(query["no_grpc_header"], "true", StringComparison.OrdinalIgnoreCase)
                || query["no_grpc_header"] == "1";
            if (!string.IsNullOrEmpty(host)) entry.Transport.Host = host;
        }
        else if (!string.IsNullOrEmpty(host))
        {
            entry.Transport.Headers = new Dictionary<string, string> { ["Host"] = host };
        }

        if (entry.Security.Equals("reality", StringComparison.OrdinalIgnoreCase))
        {
            entry.Reality = new VlessRealityConfig
            {
                Enabled = true,
                ServerName = query["sni"] ?? string.Empty,
                Fingerprint = query["fp"] ?? "firefox",
                PublicKey = query["pbk"] ?? string.Empty,
                ShortId = query["sid"] ?? string.Empty
            };
        }

        if (entry.Security.Equals("tls", StringComparison.OrdinalIgnoreCase))
        {
            entry.Tls = new VlessTlsConfig
            {
                Enabled = true,
                ServerName = query["sni"] ?? server,
                Insecure = query["allowInsecure"] == "1",
                Fingerprint = query["fp"] ?? "",
                Alpn = query["alpn"] ?? ""
            };
        }

        var offendingField = PlaceholderDefense.Inspect(entry);
        if (offendingField != null)
        {
            var offendingValue = offendingField switch
            {
                "reality.public_key" => entry.Reality?.PublicKey ?? string.Empty,
                "reality.short_id"   => entry.Reality?.ShortId ?? string.Empty,
                "server"             => entry.Server,
                _                    => string.Empty,
            };
            throw new PlaceholderConfigException(offendingField, offendingValue);
        }

        return entry;
    }

    internal static bool IsSupportedPacketEncoding(string? encoding) => encoding is "" or "xudp" or "packetaddr";

    private static string ReadSecurity(NameValueCollection query)
    {
        var flags = query.GetValues(null) ?? [];
        if (query.AllKeys.OfType<string>().Concat(flags).Any(VlessSecurityOptions.IsPostQuantumVerification))
            throw new UnsupportedServerOptionException(VlessSecurityOptions.PostQuantumVerification);

        var encryption = query.GetValues("encryption");
        if (flags.Contains("encryption", StringComparer.OrdinalIgnoreCase) ||
            (encryption != null && (encryption is not [var value] || !VlessSecurityOptions.IsNone(value))))
            throw new UnsupportedServerOptionException(VlessSecurityOptions.Encryption);

        var security = query.GetValues("security");
        if (flags.Contains("security", StringComparer.OrdinalIgnoreCase) || security?.Length > 1)
            throw new UnsupportedServerOptionException(VlessSecurityOptions.Security);
        if (security == null) return "tls";
        VlessSecurityOptions.ReadMode(security[0]);
        return security[0];
    }

    private static string? ReadPacketEncoding(NameValueCollection query)
    {
        if ((query.GetValues(null) ?? []).Any(value =>
            string.Equals(value, "packetEncoding", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "packet_encoding", StringComparison.OrdinalIgnoreCase)))
            throw new UnsupportedServerOptionException("VLESS packet_encoding");
        var share = query.GetValues("packetEncoding") ?? [];
        var typed = query.GetValues("packet_encoding") ?? [];
        if (share.Length + typed.Length == 0) return null;
        if (share.Length + typed.Length != 1)
            throw new UnsupportedServerOptionException("VLESS packet_encoding");
        var encoding = share.Length == 0 ? typed[0] : share[0] == "" ? "xudp" : share[0];
        if (!IsSupportedPacketEncoding(encoding))
            throw new UnsupportedServerOptionException("VLESS packet_encoding");
        return encoding == "xudp" ? null : encoding;
    }

    public static List<VlessServerEntry> ParseMultiple(string text)
    {
        var entries = new List<VlessServerEntry>();
        if (string.IsNullOrWhiteSpace(text)) return entries;

        foreach (var lineSpan in MemoryExtensions.EnumerateLines(text.AsSpan()))
        {
            var trimmedSpan = lineSpan.Trim();
            if (!trimmedSpan.StartsWith("vless://", StringComparison.OrdinalIgnoreCase))
                continue;
            var trimmed = trimmedSpan.ToString();
            try { entries.Add(Parse(trimmed)); }
            catch (FormatException) { }
            catch (PlaceholderConfigException) { }
        }

        return entries;
    }

    public static VlessServerEntry? TryParse(string uri)
    {
        try { return Parse(uri); }
        catch (PlaceholderConfigException) { return null; }
        catch (FormatException) { return null; }
        catch { return null; }
    }

    internal static bool IsValidRealityPublicKey(string? pbk)
        => !string.IsNullOrEmpty(pbk) && TryDecodeBase64Url(pbk!, out var b) && b.Length == 32;

    internal static bool IsValidRealityShortId(string? sid)
    {
        if (string.IsNullOrEmpty(sid)) return true;
        if (sid!.Length > 16 || sid.Length % 2 != 0) return false;
        foreach (var c in sid)
            if (!System.Uri.IsHexDigit(c)) return false;
        return true;
    }

    internal static bool TryDecodeBase64Url(string s, out byte[] bytes)
    {
        bytes = System.Array.Empty<byte>();
        try
        {
            var t = s.Replace('-', '+').Replace('_', '/');
            switch (t.Length % 4)
            {
                case 2: t += "=="; break;
                case 3: t += "="; break;
                case 1: return false;
            }
            bytes = System.Convert.FromBase64String(t);
            return true;
        }
        catch { return false; }
    }

    internal static void ApplyWebSocketEarlyData(VlessTransportConfig transport, NameValueCollection query,
        bool readPathEarlyData, string protocol = "VLESS")
    {
        var limitValues = query.GetValues("ed");
        var headerValues = query.GetValues("eh");
        if (limitValues?.Length > 1 || headerValues?.Length > 1)
            throw new FormatException($"Duplicate {protocol} WebSocket Early Data option.");

        uint? pathLimit = null;
        var separator = readPathEarlyData ? transport.Path.IndexOf('?') : -1;
        if (separator >= 0)
        {
            var retained = new List<string>();
            foreach (var parameter in transport.Path[(separator + 1)..].Split('&'))
            {
                var equals = parameter.IndexOf('=');
                if (!IsEarlyDataPathParameter(parameter))
                {
                    retained.Add(parameter);
                    continue;
                }
                if (pathLimit.HasValue)
                    throw new FormatException($"Duplicate {protocol} WebSocket Early Data in path.");
                pathLimit = ParseEarlyDataLimit(equals < 0 ? "" : HttpUtility.UrlDecode(parameter[(equals + 1)..]), protocol);
            }
            if (pathLimit.HasValue)
            {
                var path = separator == 0 ? "/" : transport.Path[..separator];
                transport.Path = retained.Count == 0 ? path : $"{path}?{string.Join('&', retained)}";
            }
        }

        uint? explicitLimit = limitValues is [var limit] ? ParseEarlyDataLimit(limit, protocol) : null;
        if (explicitLimit.HasValue && pathLimit.HasValue && explicitLimit != pathLimit)
            throw new FormatException($"Conflicting {protocol} WebSocket Early Data limits.");

        var header = headerValues is [var value] ? value : null;
        if (!string.IsNullOrEmpty(header) && !header.All(character =>
                char.IsAsciiLetterOrDigit(character) || "!#$%&'*+-.^_`|~".Contains(character)))
            throw new FormatException($"Invalid {protocol} WebSocket Early Data header name.");

        transport.MaxEarlyData = explicitLimit ?? pathLimit ?? 0;
        if (transport.MaxEarlyData != 0)
            transport.EarlyDataHeaderName = header is { Length: 0 } ? null : header ??
                (pathLimit.HasValue ? "Sec-WebSocket-Protocol" : null);
        if (transport.Path.Length == 0) transport.Path = "/";
    }

    private static bool IsEarlyDataPathParameter(string parameter)
    {
        var equals = parameter.IndexOf('=');
        return HttpUtility.UrlDecode(equals < 0 ? parameter : parameter[..equals]) == "ed";
    }

    private static uint ParseEarlyDataLimit(string value, string protocol) =>
        uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit)
            ? limit : throw new FormatException($"Invalid {protocol} WebSocket Early Data limit.");

    internal static string NormalizeHost(string host)
    {
        if (string.IsNullOrEmpty(host)) return host;
        if (host.StartsWith('[') && host.EndsWith(']') && host.Length > 2)
            return host[1..^1];
        return host;
    }
}
