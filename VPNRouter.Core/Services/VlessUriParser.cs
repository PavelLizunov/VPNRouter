using System.Security.Cryptography;
using System.Text.Json;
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
        if (query["certificate_path"] != null || query["certificatePath"] != null ||
            query["client_certificate"] != null || query["client_key"] != null ||
            query["client_certificate_path"] != null || query["client_key_path"] != null)
            throw new FormatException("Unsupported VLESS TLS file or client certificate option");

        var certificate = query.GetValues("certificate");
        var pins = NormalizeCertificatePins(query.GetValues("certificate_public_key_sha256"));
        if (certificate != null && (pins != null || !IsCertificateChain(certificate)))
            throw new FormatException("Invalid VLESS TLS certificate chain or conflicting pin");
        var packetEncoding = query["packetEncoding"] ?? query["packet_encoding"];
        if (packetEncoding is not (null or "" or "xudp" or "packetaddr")
            || (query["packetEncoding"] is { } camel && query["packet_encoding"] is { } snake && camel != snake))
            throw new FormatException("Invalid VLESS packet encoding");

        var name = Uri.UnescapeDataString(parsed.Fragment.TrimStart('#'));

        var entry = new VlessServerEntry
        {
            Name = name,
            Server = server,
            Port = port,
            Uuid = uuid,
            Flow = query["flow"] ?? string.Empty,
            PacketEncoding = packetEncoding,
            Security = query["security"] ?? "tls",
            OutboundId = query["outbound"] ?? string.Empty,
            DetourVia = query["detour"] ?? string.Empty
        };

        var transportType = query["type"]?.Trim().ToLowerInvariant();
        if (transportType is null or "" or "raw") transportType = "tcp";
        entry.Transport = new VlessTransportConfig
        {
            Type = transportType,
            Path = transportType == "grpc"
                ? query["serviceName"] ?? query["service_name"] ?? ""
                : query["path"] ?? (transportType == "tcp" ? query["spx"] : null) ?? "/"
        };

        var host = query["host"];
        if (query["headers"] is { } headers && transportType is ("ws" or "httpupgrade" or "xhttp"))
            entry.Transport.Headers = ParseHeaders(headers);
        if (transportType == "xhttp")
        {
            if (!SingBoxFeatures.XhttpAvailable)
                throw new FormatException(
                    "XHTTP transport requires a sing-box-lx (with_xhttp) build. This build bundles " +
                    "upstream sing-box — use a tcp / ws / grpc VLESS server instead.");

            var mode = query["mode"] ?? string.Empty;
            if (mode is not ("" or "auto" or "packet-up" or "stream-up" or "stream-one"))
                throw new FormatException("Invalid VLESS XHTTP mode");
            entry.Transport.Mode = mode;
            entry.Transport.XPaddingBytes = query["x_padding_bytes"] ?? query["xpad"] ?? string.Empty;
            entry.Transport.NoGrpcHeader =
                string.Equals(query["no_grpc_header"], "true", StringComparison.OrdinalIgnoreCase)
                || query["no_grpc_header"] == "1";
            if (!string.IsNullOrEmpty(host)) entry.Transport.Host = host;
        }
        else if (!string.IsNullOrEmpty(host))
        {
            if (transportType == "httpupgrade")
                entry.Transport.Host = host;
            else
                entry.Transport.Headers["Host"] = host;
        }

        bool reality = entry.Security.Equals("reality", StringComparison.OrdinalIgnoreCase);
        bool tls = entry.Security.Equals("tls", StringComparison.OrdinalIgnoreCase);
        if (!tls && (certificate != null || pins != null))
            throw new FormatException("VLESS TLS trust options require security=tls");

        if (reality)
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

        if (tls || reality)
        {
            entry.Tls = new VlessTlsConfig
            {
                Enabled = tls,
                ServerName = tls ? query["sni"] ?? server : string.Empty,
                Insecure = tls && (query["allowInsecure"] == "1" ||
                    string.Equals(query["allowInsecure"], "true", StringComparison.OrdinalIgnoreCase)),
                Fingerprint = tls ? query["fp"] ?? string.Empty : string.Empty,
                Alpn = query["alpn"] ?? string.Empty,
                Certificate = certificate?.ToList(),
                CertificatePublicKeySha256 = pins,
                RecordFragment = ParseOptionalBool(query["record_fragment"]),
                Fragment = ParseOptionalBool(query["fragment"]),
                FragmentFallbackDelay = query["fragment_fallback_delay"]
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

    private static bool? ParseOptionalBool(string? value) => value switch
    {
        null => null,
        "1" => true,
        "0" => false,
        _ when bool.TryParse(value, out var enabled) => enabled,
        _ => throw new FormatException("Invalid VLESS TLS fragmentation flag"),
    };

    private static bool IsCertificateChain(IEnumerable<string> parts)
    {
        var pem = string.Join("\n", parts).AsSpan().Trim();
        var found = false;
        while (!pem.IsEmpty)
        {
            if (!PemEncoding.TryFind(pem, out var block) ||
                block.Location.Start.GetOffset(pem.Length) != 0 ||
                !pem[block.Label].SequenceEqual("CERTIFICATE"))
                return false;
            pem = pem[block.Location.End..].Trim();
            found = true;
        }
        return found;
    }

    private static List<string>? NormalizeCertificatePins(string[]? pins)
    {
        if (pins == null) return null;

        var normalized = new List<string>(pins.Length);
        foreach (var pin in pins)
        {
            if (!TryDecodeBase64Url(pin, out var bytes) || bytes.Length != 32)
                throw new FormatException("Invalid VLESS TLS SHA-256 public-key pin");
            normalized.Add(Convert.ToBase64String(bytes));
        }
        return normalized;
    }

    private static Dictionary<string, string> ParseHeaders(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new FormatException("Invalid VLESS transport headers");

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in doc.RootElement.EnumerateObject())
            {
                var value = header.Value;
                if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 1)
                    value = value[0];
                if (value.ValueKind != JsonValueKind.String || !headers.TryAdd(header.Name, value.GetString()!))
                    throw new FormatException("Unsupported VLESS transport header");
            }
            return headers;
        }
        catch (JsonException)
        {
            throw new FormatException("Invalid VLESS transport headers");
        }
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

    internal static string NormalizeHost(string host)
    {
        if (string.IsNullOrEmpty(host)) return host;
        if (host.StartsWith('[') && host.EndsWith(']') && host.Length > 2)
            return host[1..^1];
        return host;
    }
}
