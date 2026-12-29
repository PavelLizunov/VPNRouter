using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public sealed class UnsupportedSubscriptionChainException : InvalidOperationException
{
    public UnsupportedSubscriptionChainException()
        : base("No servers could be imported. The subscription uses an unsupported proxy chain.") { }
}

public static class SubscriptionFetcher
{
    internal const string UnsupportedChainOption = "proxy chain";

    internal static Exception CreateRejection(string option) => option == UnsupportedChainOption
        ? new UnsupportedSubscriptionChainException()
        : new UnsupportedServerOptionException(option);

    public static IHttpClient Http { get; set; } = PolicyHttpClient.Shared;

    private static readonly IReadOnlyDictionary<string, string> SubscriptionHeaders =
        new Dictionary<string, string>
        {
            ["X-VPNRouter-Capabilities"] = "detour-v1, vmess-v1"
        };

    private static IReadOnlyDictionary<string, string> GetSubscriptionHeaders(bool secure, bool autoHints)
    {
        if (!secure) return SubscriptionHeaders;

        var capabilities = new List<string> { "detour-v1" };
        if (SingBoxFeatures.DnsttAvailable) capabilities.Add("dnstt-v1");
        if (SingBoxFeatures.TurnRelayAvailable) capabilities.Add("turnrelay-v1");
        capabilities.Add("vmess-v1");
        if (SingBoxFeatures.TrustTunnelAvailable) capabilities.Add("trusttunnel-v1");
        if (SingBoxFeatures.MieruAvailable) capabilities.Add("mieru-v1");
        capabilities.Add("hy2-spki-v1");
        if (autoHints) capabilities.Add(ProviderAutoHints.Capability);
        return new Dictionary<string, string>
        {
            ["X-VPNRouter-Capabilities"] = string.Join(", ", capabilities),
        };
    }

    public static async Task<List<VlessServerEntry>> FetchAsync(string url, ILogger? logger = null, CancellationToken ct = default)
    {
        var result = await FetchWithDiagnosticsAsync(url, logger, ct);
        if (result.Entries.Count == 0)
        {
            if (result.SkippedChains && !VlessSecurityOptions.IsRejection(result.RejectedOption))
                throw new UnsupportedSubscriptionChainException();
            if (result.RejectedOption is { } rejected) throw CreateRejection(rejected);
        }
        return result.Entries;
    }

    private static async Task<(List<VlessServerEntry> Entries, int DroppedPlaceholders, string? UserInfo,
        bool SkippedChains, string? RejectedOption, string? AutoHints, bool OfficialOrigin)>
        FetchWithDiagnosticsAsync(string url, ILogger? logger = null, CancellationToken ct = default)
    {
        var result = new List<VlessServerEntry>();
        var droppedPlaceholders = 0;
        var skippedChains = false;
        string? rejectedOption = null;
        string? userInfo = null;
        string? autoHints = null;
        var officialOrigin = false;

        if (string.IsNullOrWhiteSpace(url))
            return (result, 0, userInfo, false, null, null, false);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUri) ||
            (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
        {
            logger?.Warning("[Subscription] Refusing non-http(s) subscription URL");
            return (result, 0, userInfo, false, null, null, false);
        }

        var secure = parsedUri.Scheme == Uri.UriSchemeHttps;
        try
        {
            logger?.Information("[Subscription] Fetching server list");

            var http = Http;
            var official = secure && parsedUri.Host == "ninitux.com" && SubscriptionAssistantClient.IsEligible(url) &&
                (http is IDirectHttpClient || ReferenceEquals(http, PolicyHttpClient.Shared) && ProviderAutoHints.Shared.MatchesUplink != null);
            var request = new HttpRequest(HttpMethod.Get, parsedUri, Headers: GetSubscriptionHeaders(secure, official),
                Timeout: TimeSpan.FromSeconds(15));
            var (httpResp, direct, firstHop) = official
                ? await SubscriptionHintRequest.SendAsync(http, request, GetSubscriptionHeaders(secure, false), ct)
                : (await http.SendAsync(request, ct), false, false);
            if (!httpResp.IsSuccess())
            {
                logger?.Warning("[Subscription] Fetch returned HTTP {Status}", httpResp.StatusCode);
                return (result, 0, userInfo, false, null, null, false);
            }
            officialOrigin = firstHop && httpResp.StatusCode == 200 &&
                httpResp.FinalUri is { IsAbsoluteUri: true } final && final.AbsoluteUri == parsedUri.AbsoluteUri;
            if (httpResp.Headers != null)
            {
                var acceptHints = direct && officialOrigin;
                foreach (var kv in httpResp.Headers)
                {
                    if (string.Equals(kv.Key, "subscription-userinfo", StringComparison.OrdinalIgnoreCase))
                        userInfo ??= kv.Value;
                    if (acceptHints && string.Equals(kv.Key, ProviderAutoHints.Header, StringComparison.OrdinalIgnoreCase))
                        autoHints = autoHints == null ? kv.Value : string.Empty;
                }
            }
            var response = httpResp.AsString();
            if (string.IsNullOrWhiteSpace(response))
            {
                logger?.Warning("[Subscription] Empty response");
                return (result, 0, userInfo, false, null, null, false);
            }

            var allowSecureTransports = secure && (httpResp.FinalUri ?? parsedUri).Scheme == Uri.UriSchemeHttps;
            result = ParseBody(response, out droppedPlaceholders, out skippedChains, out rejectedOption,
                logger, allowSecureTransports);

            if (droppedPlaceholders > 0)
            {
                logger?.Warning(
                    "[Subscription] Dropped {DroppedCount} entries with placeholder credentials",
                    droppedPlaceholders);
            }

            logger?.Information("[Subscription] Fetched {Count} servers", result.Count);
        }
        catch (Exception ex)
        {
            logger?.Error("[Subscription] Fetch failed ({ExceptionType})", ex.GetType().Name);
        }

        return (result, droppedPlaceholders, userInfo, skippedChains, rejectedOption, autoHints, officialOrigin);
    }

    internal static List<VlessServerEntry> ParseBody(string responseBody, ILogger? logger = null) =>
        ParseBody(responseBody, out _, logger);

    internal static List<VlessServerEntry> ParseBody(
        string responseBody, out int droppedPlaceholders, ILogger? logger = null) =>
        ParseBody(responseBody, out droppedPlaceholders, out _, out _, logger);

    private static List<VlessServerEntry> ParseBody(
        string responseBody, out int droppedPlaceholders, out bool skippedChains, out string? rejectedOption,
        ILogger? logger, bool allowSecureTransports = true)
    {
        var lines = DecodeToShareUris(responseBody, logger, out skippedChains, out var rejectedStructuredOption);
        if (skippedChains)
            logger?.Warning("[Subscription] Skipped entries with an unsupported proxy chain");
        var rows = ParseShareUris(lines, logger, out droppedPlaceholders, out var rejectedUriOption, allowSecureTransports);
        DualStackRoutes.Fold(rows);
        var result = DeduplicateServers(rows, logger);
        DualStackRoutes.BindHops(result);
        rejectedOption = VlessSecurityOptions.PreferRejection(rejectedStructuredOption, rejectedUriOption);

        if (result.Count >= 500)
            logger?.Warning("[Subscription] Large subscription: {Count} servers — may impact performance", result.Count);

        return result;
    }

    private static IEnumerable<string> DecodeToShareUris(string responseBody, ILogger? logger, out bool skippedChains,
        out string? rejectedOption)
    {
        skippedChains = false;
        rejectedOption = null;
        if (string.IsNullOrWhiteSpace(responseBody)) return Array.Empty<string>();
        var trimmed = responseBody.Trim();
        string decoded;

        if (trimmed.StartsWith("{"))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.TryGetProperty("config", out var configEl))
                {
                    var b64 = configEl.GetString() ?? "";
                    decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                    logger?.Debug("[Subscription] Parsed JSON wrapper, config decoded ({Len} chars)", decoded.Length);
                }
                else if (SingBoxJsonSubscription.LooksLikeSingBoxConfig(doc.RootElement))
                {
                    var uris = SingBoxJsonSubscription.ParseOutboundsToUris(doc.RootElement, out skippedChains,
                        out rejectedOption, logger);
                    logger?.Information("[Subscription] sing-box JSON detected — {N} proxy outbounds mapped to share URIs", uris.Count);
                    return uris;
                }
                else
                {
                    logger?.Warning("[Subscription] JSON response has no 'config' field");
                    return Array.Empty<string>();
                }
            }
            catch (Exception)
            {
                logger?.Warning("[Subscription] Failed to parse JSON response");
                decoded = trimmed;
            }
        }
        else
        {
            try
            {
                decoded = Encoding.UTF8.GetString(Convert.FromBase64String(trimmed));
            }
            catch (FormatException)
            {
                decoded = trimmed;
            }
        }

        if (ClashYamlParser.LooksLikeClashYaml(decoded))
        {
            var clashUris = ClashYamlParser.ParseProxiesToUris(decoded, out skippedChains, out rejectedOption, logger);
            logger?.Information("[Subscription] Clash YAML detected — {N} proxies mapped to share URIs", clashUris.Count);
            return clashUris;
        }

        return decoded.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static List<VlessServerEntry> ParseShareUris(
        IEnumerable<string> lines, ILogger? logger, out int droppedPlaceholders, out string? rejectedOption,
        bool allowSecureTransports)
    {
        droppedPlaceholders = 0;
        rejectedOption = null;
        var result = new List<VlessServerEntry>();

        var skippedPinnedHysteria = false;
        foreach (var line in lines)
        {
            if (!allowSecureTransports && (line.StartsWith(DnsttUriParser.Prefix, StringComparison.OrdinalIgnoreCase)
                || line.StartsWith(TurnRelayUriParser.Prefix, StringComparison.OrdinalIgnoreCase)
                || NativeTransportUriParser.HasScheme(line)))
                continue;
            if (!ServerUriParser.IsSupportedScheme(line))
                continue;

            try
            {
                var entry = ServerUriParser.Parse(line);
                if (!allowSecureTransports && entry.HysteriaSpkiSha256 is not null)
                {
                    skippedPinnedHysteria = true;
                    continue;
                }

                if (PlaceholderDefense.IsPlaceholder(entry))
                {
                    droppedPlaceholders++;
                    continue;
                }

                result.Add(entry);
            }
            catch (PlaceholderConfigException)
            {
                droppedPlaceholders++;
            }
            catch (UnsupportedServerOptionException ex)
            {
                rejectedOption = VlessSecurityOptions.PreferRejection(rejectedOption, ex.Option);
                logger?.Information("[Subscription] Skipped unsupported option {Option}", ex.Option);
            }
            catch (Exception)
            {
                logger?.Warning("[Subscription] Skipped invalid server URI");
            }
        }

        if (skippedPinnedHysteria)
            logger?.Warning("[Subscription] Skipped pinned Hysteria2 entries because the subscription requires HTTPS");
        return result;
    }

    private static List<VlessServerEntry> DeduplicateServers(List<VlessServerEntry> result, ILogger? logger)
    {
        var deduped = result.DistinctBy(row => (DedupeKey(row), row.DirectIpv6)).ToList();
        if (deduped.Count < result.Count)
            logger?.Information("[Subscription] Deduplicated {Before}→{After} servers",
                result.Count, deduped.Count);
        return deduped;
    }

    private readonly record struct ServerDedupKey(
        string Protocol,
        string Server,
        int Port,
        string Uuid,
        string Flow,
        string Username,
        string Password,
        string OutboundId,
        string DetourVia,
        string? VmessSecurity,
        int? AlterId,
        bool? TlsEnabled,
        string? TlsServerName,
        bool? TlsInsecure,
        string? TlsFingerprint,
        string? TlsAlpn,
        string? VlessSecurity,
        (string ServerName, string Fingerprint, string PublicKey, string ShortId)? VlessReality,
        string? VlessPacketEncoding,
        string? TransportType,
        string? TransportPath,
        string? TransportHost,
        (string Mode, string Padding, bool NoGrpcHeader)? XhttpOptions,
        uint? MaxEarlyData,
        string? EarlyDataHeaderName,
        (string Congestion, string UdpRelay)? TuicOptions,
        (string Method, string Plugin, string PluginOpts, byte? UotVersion)? ShadowsocksOptions,
        (string Type, string Password, int UpMbps, int DownMbps, string? PortRanges, string Pair, string? Spki)? Hysteria2Options,
        string? DnsttDomain,
        string? DnsttNoiseKey,
        string? DnsttSshHostKey,
        string? DnsttSshPrivateKey,
        string? TurnRelayProvider,
        string? TurnRelayServerType,
        string? TurnRelayServer,
        string? TurnRelayUsername,
        string? TurnRelayPassword,
        string? TurnRelayTargetPassword,
        string? TurnRelayFingerprint,
        int? TurnRelayConnections,
        string? TurnRelayMode,
        bool? TurnRelayUdp,
        TrustTunnelProfile? TrustTunnel,
        MieruProfile? Mieru,
        string? AwgRow);

    private static ServerDedupKey DedupeKey(VlessServerEntry entry)
    {
        var protocol = (entry.Protocol ?? "vless").Trim().ToLowerInvariant();
        var isVmess = protocol == "vmess";
        var isHysteria2 = protocol is "hysteria2" or "hy2";
        var isTuic = protocol == "tuic";
        var isShadowsocks = protocol is "ss" or "shadowsocks";
        var transportType = entry.Transport?.Type;
        var isVless = protocol == "vless";
        var isV2RayWs = (isVless || isVmess) && string.Equals(transportType, "ws", StringComparison.OrdinalIgnoreCase);
        var hasVlessTransport = isVless && !string.IsNullOrEmpty(transportType) &&
            !string.Equals(transportType, "tcp", StringComparison.OrdinalIgnoreCase);
        var vlessSecurity = isVless ? (entry.Security ?? "reality").ToLowerInvariant() : null;
        var tlsMatters = isVmess || isHysteria2 || isTuic || vlessSecurity == "tls";
        var reality = vlessSecurity == "reality" ? entry.Reality : null;
        var isTrustTunnel = protocol == "trusttunnel";
        return new ServerDedupKey(
            Protocol: isHysteria2 ? "hysteria2" : isShadowsocks ? "shadowsocks" :
                isVmess || isTrustTunnel || isTuic || protocol == "mieru" ? protocol : string.Empty,
            Server: entry.Server,
            Port: entry.Port,
            Uuid: entry.Uuid,
            Flow: entry.Flow,
            Username: entry.Username,
            Password: entry.Password,
            OutboundId: entry.OutboundId,
            DetourVia: entry.DetourVia,
            VmessSecurity: isVmess ? entry.VmessSecurity : null,
            AlterId: isVmess ? entry.AlterId : null,
            TlsEnabled: tlsMatters ? entry.Tls?.Enabled : null,
            TlsServerName: tlsMatters || isTrustTunnel ? entry.Tls?.ServerName : null,
            TlsInsecure: tlsMatters ? entry.Tls?.Insecure : null,
            TlsFingerprint: tlsMatters ? entry.Tls?.Fingerprint : null,
            TlsAlpn: tlsMatters ? entry.Tls?.Alpn : null,
            VlessSecurity: vlessSecurity,
            VlessReality: reality is null ? null :
                (reality.ServerName, reality.Fingerprint, reality.PublicKey, reality.ShortId),
            VlessPacketEncoding: isVless ? entry.PacketEncoding : null,
            TransportType: hasVlessTransport ? transportType!.ToLowerInvariant() : isVmess ? transportType : null,
            TransportPath: isVmess || hasVlessTransport ? entry.Transport?.Path : null,
            TransportHost: isVmess || hasVlessTransport ?
                entry.Transport?.Host is { Length: > 0 } transportHost ? transportHost : VmessUriParser.HostHeader(entry) : null,
            XhttpOptions: isVless && entry.Transport is { } transport &&
                string.Equals(transportType, "xhttp", StringComparison.OrdinalIgnoreCase)
                ? (transport.Mode, transport.XPaddingBytes, transport.NoGrpcHeader) : null,
            MaxEarlyData: isV2RayWs ? entry.Transport?.MaxEarlyData : null,
            EarlyDataHeaderName: isV2RayWs ? entry.Transport?.EarlyDataHeaderName : null,
            TuicOptions: isTuic ? (entry.CongestionControl, entry.UdpRelayMode) : null,
            ShadowsocksOptions: isShadowsocks ? (entry.Method, entry.Plugin, entry.PluginOpts, entry.ShadowsocksUotVersion) : null,
            Hysteria2Options: isHysteria2
                ? (entry.ObfsType, entry.ObfsPassword, entry.HysteriaUpMbps, entry.HysteriaDownMbps,
                    entry.HysteriaPortRanges, entry.PairGroup.ToUpperInvariant(), entry.HysteriaSpkiSha256)
                : null,
            DnsttDomain: entry.Dnstt?.Domain,
            DnsttNoiseKey: entry.Dnstt?.NoiseKey,
            DnsttSshHostKey: entry.Dnstt?.SshHostKey,
            DnsttSshPrivateKey: entry.Dnstt?.SshPrivateKey,
            TurnRelayProvider: entry.TurnRelay?.Provider,
            TurnRelayServerType: entry.TurnRelay?.ServerType,
            TurnRelayServer: entry.TurnRelay?.TurnServer,
            TurnRelayUsername: entry.TurnRelay?.TurnUsername,
            TurnRelayPassword: entry.TurnRelay?.TurnPassword,
            TurnRelayTargetPassword: entry.TurnRelay?.Password,
            TurnRelayFingerprint: entry.TurnRelay?.ServerFingerprint,
            TurnRelayConnections: entry.TurnRelay?.Connections,
            TurnRelayMode: entry.TurnRelay?.Mode,
            TurnRelayUdp: entry.TurnRelay?.Udp,
            TrustTunnel: entry.TrustTunnel,
            Mieru: entry.Mieru,
            AwgRow: entry.Awg == null ? null : SubscriptionEntry.RowKey(entry));
    }

    public static async Task<int> RefreshEntryAsync(
        SubscriptionEntry entry, ILogger? logger = null, CancellationToken ct = default)
    {
        var (count, rejectedOption) = await RefreshEntryWithRejectionAsync(entry, logger, ct);
        if (count == 0 && rejectedOption != null) throw CreateRejection(rejectedOption);
        return count;
    }

    internal static async Task<(int Count, string? RejectedOption)> RefreshEntryWithRejectionAsync(
        SubscriptionEntry entry, ILogger? logger, CancellationToken ct,
        Action<ProviderAutoHints.Snapshot>? deferHints = null)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.Url)) return (0, null);

        var url = entry.Url;
        var feedId = entry.Id;
        // A failed or delayed refresh can retire only its own old generation.
        ProviderAutoHints.Shared.Retire(url, entry.LastRefreshedAt);
        var network = ProviderAutoHints.Shared.Network;
        var (servers, droppedPlaceholders, userInfo, skippedChains, rejectedOption, hints, officialOrigin) =
            await FetchWithDiagnosticsAsync(url, logger, ct);
        if (skippedChains) rejectedOption ??= UnsupportedChainOption;
        if (ct.IsCancellationRequested) return (0, rejectedOption);

        // Never overwrite a cached quota with null on a transient failure.
        if (userInfo != null) entry.UserInfo = userInfo;

        if (droppedPlaceholders > 0 && logger != null)
        {
            logger.Warning(
                "[Subscription] Refresh dropped {DroppedCount} placeholder entries", droppedPlaceholders);
        }

        if (servers.Count > 0 || rejectedOption != null)
        {
            // A parsed feed can supersede cached rows that older versions imported without their detours.
            // Preserve retired identities so a refresh cannot reinterpret an old pin by name.
            List<VlessServerEntry> rows = [.. (entry.Servers ?? []).Where(row => row?.IsRetiredDnsTunnel() == true), .. servers];
            var refreshed = ProviderAutoHints.Shared.Refreshed(url, network,
                rejectedOption == null && url == entry.Url ? hints : null, deferHints);
            // Bind the proof to this response before publishing any mutable
            // state. A concurrent refresh must never attest another response.
            if (officialOrigin && rejectedOption == null && url == entry.Url && feedId == entry.Id)
                ReportSubscriptionOrigin.Shared.Remember(new SubscriptionEntry
                {
                    Id = feedId, Url = url, LastRefreshedAt = refreshed, Servers = rows
                });
            entry.Servers = rows;
            entry.LastServerCount = servers.Count;
            entry.LastRefreshedAt = refreshed;
            entry.CacheRejected = rejectedOption != null;
        }
        else
        {
            logger?.Warning("[Subscription] Refresh returned 0 servers, keeping {Cached} cached server(s)",
                entry.Servers?.Count ?? 0);
        }

        return (servers.Count, rejectedOption);
    }
}

// Native names refer to rows in one document. Resolve them before assigning app IDs,
// since imported rows from multiple subscriptions can later share the same server list.
internal sealed class NativeSubscriptionRows
{
    private sealed class Row(string? name, string? via, bool canChain, string? uri)
    {
        public string? Name { get; } = name;
        public string? Via { get; } = via;
        public string? ShareUri { get; } = uri;
        public string? DisplayName => ShareUri is null ? null :
            ShareUri.StartsWith(VmessUriParser.Prefix, StringComparison.OrdinalIgnoreCase)
                ? VmessUriParser.TryParse(ShareUri)?.Name
                : Uri.UnescapeDataString(ShareUri[(ShareUri.LastIndexOf('#') + 1)..]);
        public string? OutboundId { get; set; }
        public string? DetourId { get; set; }

        private VlessServerEntry? _parsed;
        private bool? _usableUpstream;
        private bool? _usableTarget;
        internal VlessServerEntry? Parsed => _parsed ??= ShareUri is null ? null : ServerUriParser.TryParse(ShareUri);
        public bool IsUsableUpstream => _usableUpstream ??=
            canChain && Parsed is { } upstream && SubscriptionChainSelection.IsUsableChainUpstream(upstream);
        public bool IsUsableTarget => _usableTarget ??=
            canChain && Parsed is { } target && SubscriptionChainSelection.IsUsableChainTarget(target);
    }

    private readonly List<Row> _rows = new();

    internal void Add(string? nativeName, string? via, bool canChain, string? uri) =>
        _rows.Add(new Row(nativeName, via, canChain, uri));

    internal static bool IsValidHost(string? host) =>
        Uri.CheckHostName(host) != UriHostNameType.Unknown;

    internal List<string> ToShareUris(out bool skippedChains, bool allowChains = true)
    {
        skippedChains = false;
        if (_rows.All(row => row.Via is null))
            return _rows.Where(row => row.ShareUri is not null).Select(row => row.ShareUri!).ToList();

        var byName = _rows.ToLookup(row => row.Name, StringComparer.Ordinal);
        // The app selects a target by display name, case-insensitively.
        var byDisplayName = _rows.Where(row => row.ShareUri is not null)
            .ToLookup(row => row.DisplayName, StringComparer.OrdinalIgnoreCase);
        foreach (var target in _rows.Where(row => row.Via is not null))
        {
            var matches = byName[target.Via];
            if (!allowChains || string.IsNullOrEmpty(target.Via) || !target.IsUsableTarget ||
                string.IsNullOrEmpty(target.DisplayName) || byDisplayName[target.DisplayName].Count() != 1 ||
                matches.Count() != 1 || matches.First() is not { Via: null, IsUsableUpstream: true } upstream)
            {
                skippedChains = true;
                continue;
            }

            if (upstream.Parsed is { IsTurnRelay: true } relay)
            {
                // The TurnRelay payload already carries its own `id`; the target must
                // reference that exact opaque id and the payload must never gain a
                // query string, which would corrupt its base64url document.
                upstream.OutboundId = relay.OutboundId;
                target.DetourId = relay.OutboundId;
            }
            else
            {
                upstream.OutboundId ??= Guid.NewGuid().ToString("N");
                target.DetourId = upstream.OutboundId;
            }
            target.OutboundId = Guid.NewGuid().ToString("N");
        }

        var uris = new List<string>();
        foreach (var row in _rows)
        {
            if (row.ShareUri is null || (row.Via is not null && row.DetourId is null)) continue;
            var uri = row.ShareUri;
            if (row.OutboundId is not null &&
                !uri.StartsWith(TurnRelayUriParser.Prefix, StringComparison.OrdinalIgnoreCase))
            {
                if (uri.StartsWith(VmessUriParser.Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    uri = VmessUriParser.AddChainMetadata(uri, row.OutboundId, row.DetourId);
                }
                else
                {
                    // Both native VLESS mappers emit a query followed by an escaped name fragment.
                    var metadata = "&outbound=" + row.OutboundId;
                    if (row.DetourId is not null) metadata += "&detour=" + row.DetourId;
                    uri = uri.Insert(uri.IndexOf('#'), metadata);
                }
            }
            uris.Add(uri);
        }
        return uris;
    }
}
