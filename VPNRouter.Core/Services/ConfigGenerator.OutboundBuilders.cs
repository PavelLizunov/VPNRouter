using System.Globalization;
using System.Net;
using System.Net.Sockets;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public static partial class ConfigGenerator
{
    private static VlessServerEntry? FindNaiveUdpSibling(
        List<VlessServerEntry> activeServers, List<VlessServerEntry> pool,
        Func<VlessServerEntry, bool>? isServerAlive = null)
    {
        var naive = activeServers.FirstOrDefault(NaivePairing.IsNaive);
        return naive == null ? null : NaivePairing.FindUdpSibling(naive,
            pool.Where(row => !row.IsRetiredDnsTunnel()), isServerAlive);
    }

    private static void AddOutboundGroup(List<SingBoxOutbound> outbounds,
        List<VlessServerEntry> servers, string groupTag, string childPrefix, VlessServerEntry? preferred = null)
    {
        if (servers.Count == 1)
        {
            outbounds.Add(BuildVlessOutbound(servers[0], groupTag));
        }
        else if (servers.Count > 1)
        {
            var childTags = new List<string>();
            var usedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < servers.Count; i++)
            {
                var baseTag = !string.IsNullOrEmpty(servers[i].Name)
                    ? $"{childPrefix}-{servers[i].Name}"
                    : $"{childPrefix}-{i}";

                var tag = baseTag;
                var suffix = 2;
                while (!usedTags.Add(tag))
                    tag = $"{baseTag}-{suffix++}";

                if (ReferenceEquals(servers[i], preferred))
                    childTags.Insert(0, tag);
                else
                    childTags.Add(tag);
                outbounds.Add(BuildVlessOutbound(servers[i], tag));
            }

            outbounds.Add(new SingBoxOutbound
            {
                Type      = "urltest",
                Tag       = groupTag,
                Outbounds = childTags,
                Url       = UrlTestPolicy.ProbeUrl,
                Interval  = "3m",
                Tolerance = UrlTestPolicy.ToleranceMs,
                InterruptExistConnections = false
            });
        }
    }

    internal static SingBoxOutbound BuildVlessOutbound(VlessServerEntry entry, string tag)
    {
        if (entry.IsRetiredDnsTunnel())
            throw new InvalidOperationException(Localization.Strings.RetiredDnsTunnelSelection);

        var protocol = (entry.Protocol ?? "vless").ToLowerInvariant();
        var outbound = protocol switch
        {
            "hysteria2"   => BuildHysteria2Outbound(entry, tag),
            "hy2"         => BuildHysteria2Outbound(entry, tag),
            "tuic"        => BuildTuicOutbound(entry, tag),
            "shadowsocks" => BuildShadowsocksOutbound(entry, tag),
            "ss"          => BuildShadowsocksOutbound(entry, tag),
            "naive"       => BuildNaiveOutbound(entry, tag),
            "vmess"       => BuildVmessOutbound(entry, tag),
            "trusttunnel" => BuildTrustTunnelOutbound(entry, tag),
            "mieru"       => BuildMieruOutbound(entry, tag),
            "turnrelay"   => throw new InvalidOperationException(
                "ConfigGenerator: a TurnRelay row is a chain entry only; it cannot be built as a standalone proxy outbound."),
            _             => BuildVlessOutboundCore(entry, tag),
        };
        outbound.SourceServer = entry;
        return outbound;
    }

    internal static SingBoxOutbound BuildTurnRelayOutbound(VlessServerEntry entry, string tag)
    {
        if (!SingBoxFeatures.TurnRelayAvailable || entry.TurnRelay is not { } profile ||
            !profile.IsComplete() || !TurnRelayConfig.IsLiteralIp(entry.Server) ||
            entry.Port is < 1 or > 65535 || !TurnRelayUriParser.IsValidId(entry.OutboundId))
            throw new InvalidOperationException(
                "ConfigGenerator: TurnRelay requires a compatible core and a complete chain entry.");

        return new SingBoxOutbound
        {
            Type = "turnrelay",
            Tag = tag,
            Server = entry.Server,
            ServerPort = entry.Port,
            Password = profile.Password,
            TurnRelayProvider = string.IsNullOrEmpty(profile.Provider)
                ? TurnRelayConfig.DefaultProvider : profile.Provider,
            TurnRelayServerType = string.IsNullOrEmpty(profile.ServerType)
                ? TurnRelayConfig.DefaultServerType : profile.ServerType,
            TurnServer = profile.TurnServer,
            TurnUsername = profile.TurnUsername,
            TurnPassword = profile.TurnPassword,
            TurnRelayServerFingerprint = profile.ServerFingerprint,
            TurnRelayConnections = profile.Connections,
            TurnRelayMode = profile.Mode,
            Udp = profile.Udp,
            DomainResolver = new DomainResolverValue("local-dns", "prefer_ipv4"),
            SourceServer = entry,
        };
    }

    private static SingBoxOutbound BuildTrustTunnelOutbound(VlessServerEntry entry, string tag)
    {
        if (!SingBoxFeatures.TrustTunnelAvailable || entry.TrustTunnel is not { } profile)
            throw new InvalidOperationException("TrustTunnel requires a compatible core and a complete profile.");
        return new SingBoxOutbound
        {
            Type = "trusttunnel",
            Tag = tag,
            Server = entry.Server,
            ServerPort = entry.Port,
            Username = entry.Username,
            Password = entry.Password,
            Quic = profile.Quic,
            Udp = profile.Udp,
            Tls = new TlsConfig
            {
                Enabled = true,
                ServerName = entry.Tls?.ServerName ?? entry.Server,
                CertificatePublicKeySha256 = profile.CertificatePublicKeySha256 is { } pin ? [pin] : null,
            },
        };
    }

    private static SingBoxOutbound BuildMieruOutbound(VlessServerEntry entry, string tag)
    {
        if (!SingBoxFeatures.MieruAvailable || entry.Mieru is not { } profile || !profile.IsValid())
            throw new InvalidOperationException("Mieru requires a compatible core and a complete profile.");
        return new SingBoxOutbound
        {
            Type = "mieru",
            Tag = tag,
            Server = entry.Server,
            Username = entry.Username,
            Password = entry.Password,
            MieruPortBindings = [new MieruPortBinding { Port = entry.Port, Transport = profile.Transport }],
            MieruMultiplexing = profile.Multiplexing,
            MieruHandshakeMode = profile.HandshakeMode,
        };
    }

    internal static SingBoxOutbound BuildVlessOutboundCore(VlessServerEntry entry, string tag)
    {
        if (entry.IsRetiredDnsTunnel())
            throw new InvalidOperationException(Localization.Strings.RetiredDnsTunnelSelection);

        var transport = entry.Transport ?? new VlessTransportConfig();
        var transportType = (transport.Type ?? "tcp").ToLowerInvariant();
        var tls = BuildTlsConfig(entry);

        return new SingBoxOutbound
        {
            Type       = "vless",
            Tag        = tag,
            Server     = entry.Server,
            ServerPort = entry.Port,
            Uuid       = entry.Uuid,
            Flow       = (string.IsNullOrEmpty(entry.Flow)
                          || transportType.Equals("xhttp", StringComparison.OrdinalIgnoreCase))
                ? null : entry.Flow,
            PacketEncoding = entry.PacketEncoding,
            // libbox constructs a TLS dialer whenever VLESS has a TLS object.
            Tls        = tls.Enabled ? tls : null,
            Transport  = transportType.Equals("tcp", StringComparison.OrdinalIgnoreCase)
                ? null
                : BuildTransportConfig(transportType, transport),
            DomainResolver = "local-dns",
            TcpKeepAlive         = "30s",
            TcpKeepAliveInterval = "30s",
        };
    }

    internal static SingBoxOutbound BuildVmessOutbound(VlessServerEntry entry, string tag)
    {
        if (entry.AlterId != 0)
            throw new InvalidOperationException(
                "ConfigGenerator: VMess requires AEAD alter_id 0; legacy alter_id is unsupported.");

        if (!VmessUriParser.TryNormalizeAeadSecurity(entry.VmessSecurity, out var security))
            throw new InvalidOperationException(
                "ConfigGenerator: VMess requires an AEAD cipher (aes-128-gcm or chacha20-poly1305).");

        var transportType = (entry.Transport?.Type ?? "tcp").Trim().ToLowerInvariant();
        if (transportType.Length == 0) transportType = "tcp";
        if (transportType != "tcp" && transportType != "ws")
            throw new InvalidOperationException(
                "ConfigGenerator: VMess supports tcp and ws transports only.");

        var tlsEnabled = entry.Tls?.Enabled == true
            || string.Equals(entry.Security, "tls", StringComparison.OrdinalIgnoreCase);
        TlsConfig? tls = tlsEnabled ? BuildTlsConfig(entry) : null;
        if (tls != null)
        {
            tls.Enabled = true;
            if (string.IsNullOrWhiteSpace(tls.ServerName))
                tls.ServerName = entry.Server;
        }

        TransportConfig? transport = null;
        if (transportType == "ws")
        {
            var host = VmessUriParser.HostHeader(entry);
            if (string.IsNullOrWhiteSpace(host) && tlsEnabled)
                host = tls?.ServerName;
            var path = entry.Transport?.Path;
            transport = new TransportConfig
            {
                Type = "ws",
                Path = string.IsNullOrEmpty(path) ? "/" : path,
                MaxEarlyData = entry.Transport?.MaxEarlyData ?? 0,
                EarlyDataHeaderName = entry.Transport is { MaxEarlyData: > 0 } ws ? ws.EarlyDataHeaderName : null,
                Headers = string.IsNullOrWhiteSpace(host)
                    ? null
                    : new Dictionary<string, string> { ["Host"] = host },
            };
        }

        return new SingBoxOutbound
        {
            Type       = "vmess",
            Tag        = tag,
            Server     = entry.Server,
            ServerPort = entry.Port,
            Uuid       = entry.Uuid,
            VmessSecurity = security,
            AlterId    = 0,
            Tls        = tls,
            Transport  = transport,
            DomainResolver = "local-dns",
            TcpKeepAlive         = "30s",
            TcpKeepAliveInterval = "30s",
        };
    }

    internal static SingBoxOutbound BuildHysteria2Outbound(VlessServerEntry entry, string tag)
    {
        var tls = new TlsConfig
        {
            Enabled    = true,
            ServerName = string.IsNullOrEmpty(entry.Tls?.ServerName) ? entry.Server : entry.Tls.ServerName,
            Insecure   = entry.Tls?.Insecure ?? false,
            Alpn       = new List<string> { "h3" },
        };

        if (entry.HysteriaSpkiSha256 is { } pin)
        {
            // Persisted settings can reach this builder without going through URI import.
            if (tls.Insecure || !ServerUriParser.IsHysteriaSpki(pin))
                throw new UnsupportedServerOptionException("Hysteria2 spkiSHA256");
            tls.CertificatePublicKeySha256 = [Convert.ToBase64String(Convert.FromHexString(pin))];
        }

        var ob = new SingBoxOutbound
        {
            Type           = "hysteria2",
            Tag            = tag,
            Server         = entry.Server,
            UpMbps         = entry.HysteriaUpMbps > 0 ? entry.HysteriaUpMbps : null,
            DownMbps       = entry.HysteriaDownMbps > 0 ? entry.HysteriaDownMbps : null,
            ServerPort     = entry.Port,
            Password       = entry.Password,
            ServerPorts    = entry.HysteriaPortRanges?.Split(','),
            Tls            = tls,
            DomainResolver = new DomainResolverValue("local-dns", "prefer_ipv4"),
        };

        if (!string.IsNullOrEmpty(entry.ObfsType))
        {
            ob.Obfs = new Hysteria2Obfs
            {
                Type     = entry.ObfsType,
                Password = entry.ObfsPassword,
            };
        }

        return ob;
    }

    internal static string? NormalizeHeaderProtectionKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (trimmed.Length == 64 && trimmed.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
            return trimmed.ToLowerInvariant();

        try
        {
            var bytes = Convert.FromBase64String(trimmed);
            if (bytes.Length == 32)
                return Convert.ToHexString(bytes).ToLowerInvariant();
        }
        catch
        {
        }
        return trimmed;
    }

    internal static SingBoxEndpoint BuildAmneziaWgEndpoint(VlessServerEntry entry, string tag)
    {
        var awg = entry.Awg ?? new AwgConfig();
        static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

        var hpk = NormalizeHeaderProtectionKey(awg.HeaderProtectionKey);
        var s1 = awg.S1;
        var s2 = awg.S2;
        var s3 = awg.S3;
        var s4 = awg.S4;

        if (!string.IsNullOrEmpty(hpk))
        {
            if (s1 < 12) s1 = 12;
            if (s2 < 12) s2 = 12;
            if (s3 < 12) s3 = 12;
            if (s4 < 12) s4 = 12;
        }

        return new SingBoxEndpoint
        {
            SourceServer = entry,
            Type       = "wireguard",
            Tag        = tag,
            System     = false,
            Mtu        = BudgetAwgEndpointMtu(entry.Server, s4, awg.ContentPaddingAddition),
            Address    = awg.Address.Count > 0 ? new List<string>(awg.Address) : new List<string> { "10.13.13.2/32" },
            PrivateKey = awg.PrivateKey,
            Jc = awg.Jc, Jmin = awg.Jmin, Jmax = awg.Jmax,
            S1 = s1, S2 = s2, S3 = s3, S4 = s4,
            H1 = NullIfEmpty(awg.H1), H2 = NullIfEmpty(awg.H2), H3 = NullIfEmpty(awg.H3), H4 = NullIfEmpty(awg.H4),
            I1 = NullIfEmpty(awg.I1), I2 = NullIfEmpty(awg.I2), I3 = NullIfEmpty(awg.I3),
            I4 = NullIfEmpty(awg.I4), I5 = NullIfEmpty(awg.I5),
            HeaderProtectionKey    = hpk,
            ContentPaddingAddition = NullIfEmpty(awg.ContentPaddingAddition),
            RandomTrailers         = awg.RandomTrailers ? true : null,
            DisableCookies         = awg.DisableCookies ? true : null,
            Peers = new List<WireGuardPeer>
            {
                new()
                {
                    Address                     = entry.Server,
                    Port                        = entry.Port,
                    PublicKey                   = awg.PeerPublicKey,
                    PreSharedKey                = NullIfEmpty(awg.PresharedKey),
                    AllowedIps                  = new List<string> { "0.0.0.0/0" },
                    PersistentKeepaliveInterval = awg.Keepalive > 0 ? awg.Keepalive : 25,
                }
            }
        };
    }

    private static int BudgetAwgEndpointMtu(string host, int transportPrefix, string? contentPadding)
    {
        var bounds = contentPadding?.Split('-', StringSplitOptions.TrimEntries);
        if (bounds is null || bounds.Length > 2
            || !ushort.TryParse(bounds[0], NumberStyles.None, CultureInfo.InvariantCulture, out var minimumPadding)
            || !ushort.TryParse(bounds[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var maximumPadding)
            || maximumPadding < minimumPadding)
            return AwgEndpointMtu;

        var ipHeader = IPAddress.TryParse(host, out var address) && address.AddressFamily == AddressFamily.InterNetwork ? 20 : 40;
        const int standardUnderlayMtu = 1500, udpHeader = 8, wireGuardHeaderAndTag = 32;
        var budget = (long)standardUnderlayMtu - ipHeader - udpHeader - wireGuardHeaderAndTag - Math.Max(0, transportPrefix) - maximumPadding;
        return (int)Math.Clamp(budget, TunSettings.MinimumIpv6Mtu, AwgEndpointMtu);
    }

    internal static SingBoxOutbound BuildTuicOutbound(VlessServerEntry entry, string tag)
    {
        var tls = new TlsConfig
        {
            Enabled    = true,
            ServerName = string.IsNullOrEmpty(entry.Tls?.ServerName) ? entry.Server : entry.Tls.ServerName,
            Insecure   = entry.Tls?.Insecure ?? false,
            Alpn       = ParseAlpnList(entry.Tls?.Alpn) ?? new List<string> { "h3" },
        };

        return new SingBoxOutbound
        {
            Type              = "tuic",
            Tag               = tag,
            Server            = entry.Server,
            ServerPort        = entry.Port,
            Uuid              = entry.Uuid,
            Password          = entry.Password,
            CongestionControl = string.IsNullOrEmpty(entry.CongestionControl) ? "bbr" : entry.CongestionControl,
            UdpRelayMode      = string.IsNullOrEmpty(entry.UdpRelayMode) ? "native" : entry.UdpRelayMode,
            Tls               = tls,
            DomainResolver    = new DomainResolverValue("local-dns", "prefer_ipv4"),
        };
    }

    internal static SingBoxOutbound BuildShadowsocksOutbound(VlessServerEntry entry, string tag)
    {
        return new SingBoxOutbound
        {
            Type           = "shadowsocks",
            Tag            = tag,
            Server         = entry.Server,
            ServerPort     = entry.Port,
            Method         = entry.Method,
            Password       = entry.Password,
            Plugin         = string.IsNullOrEmpty(entry.Plugin) ? null : entry.Plugin,
            PluginOpts     = string.IsNullOrEmpty(entry.PluginOpts) ? null : entry.PluginOpts,
            UdpOverTcp     = entry.ShadowsocksUotVersion is byte version ? new(true, version) : null,
            DomainResolver = "local-dns",
        };
    }

    private static SingBoxOutbound BuildNaiveOutbound(VlessServerEntry entry, string tag)
    {
        return new SingBoxOutbound
        {
            Type           = "naive",
            Tag            = tag,
            Server         = entry.Server,
            ServerPort     = entry.Port,
            Username       = entry.Username,
            Password       = entry.Password,
            Quic           = entry.NaiveQuic ? true : (bool?)null,
            Tls            = new TlsConfig
            {
                Enabled    = true,
                ServerName = string.IsNullOrEmpty(entry.Tls?.ServerName) ? entry.Server : entry.Tls.ServerName,
            },
            DomainResolver = new DomainResolverValue("local-dns", "prefer_ipv4"),
        };
    }

    private static List<string>? ParseAlpnList(string? alpn)
    {
        if (string.IsNullOrWhiteSpace(alpn)) return null;
        return alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    private static TransportConfig BuildTransportConfig(string type, VlessTransportConfig source)
    {
        var isGrpc = type.Equals("grpc", StringComparison.OrdinalIgnoreCase);
        var isWebSocket = type.Equals("ws", StringComparison.OrdinalIgnoreCase);

        if (type.Equals("xhttp", StringComparison.OrdinalIgnoreCase))
        {
            return new TransportConfig
            {
                Type          = "xhttp",
                Mode          = string.IsNullOrEmpty(source.Mode) ? "auto" : source.Mode,
                Path          = string.IsNullOrEmpty(source.Path) ? "/" : source.Path,
                Host          = string.IsNullOrEmpty(source.Host) ? null : source.Host,
                XPaddingBytes = string.IsNullOrEmpty(source.XPaddingBytes) ? null : source.XPaddingBytes,
                NoGrpcHeader  = source.NoGrpcHeader,
                Headers       = source.Headers?.Count > 0 ? source.Headers : null,
            };
        }

        if (type == "httpupgrade")
        {
            var host = source.Host;
            var headers = new Dictionary<string, string>();
            if (source.Headers is { } sourceHeaders)
            {
                foreach (var header in sourceHeaders)
                {
                    if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(host)) host = header.Value;
                    }
                    else
                    {
                        headers.Add(header.Key, header.Value);
                    }
                }
            }
            return new TransportConfig
            {
                Type = "httpupgrade",
                Path = source.Path,
                Host = string.IsNullOrEmpty(host) ? null : host,
                Headers = headers.Count > 0 ? headers : null,
            };
        }

        return new TransportConfig
        {
            Type        = type,
            Path        = isGrpc ? null : source.Path,
            ServiceName = isGrpc ? source.Path : null,
            Headers     = isGrpc ? null : (source.Headers?.Count > 0 ? source.Headers : null),
            MaxEarlyData = isWebSocket ? source.MaxEarlyData : 0,
            EarlyDataHeaderName = isWebSocket && source.MaxEarlyData > 0 ? source.EarlyDataHeaderName : null,
        };
    }

    private static TlsConfig BuildTlsConfig(VlessServerEntry entry)
    {
        var security = entry.Security ?? "reality";
        var isReality = security.Equals("reality", StringComparison.OrdinalIgnoreCase);

        if (isReality)
        {
            var reality = entry.Reality ?? new VlessRealityConfig();
            return new TlsConfig
            {
                Enabled    = true,
                ServerName = reality.ServerName,
                Insecure   = false,
                Utls = new UtlsConfig
                {
                    Enabled     = true,
                    Fingerprint = reality.Fingerprint
                },
                Reality = new RealityConfig
                {
                    Enabled   = true,
                    PublicKey = reality.PublicKey,
                    ShortId   = VlessUriParser.IsValidRealityShortId(reality.ShortId)
                                    ? reality.ShortId : string.Empty
                },
                RecordFragment = true,
                FragmentFallbackDelay = "500ms"
            };
        }

        var tls = entry.Tls ?? new VlessTlsConfig();
        var tlsConfig = new TlsConfig
        {
            Enabled    = tls.Enabled,
            ServerName = tls.ServerName,
            Insecure   = tls.Insecure
        };

        if (!string.IsNullOrEmpty(tls.Fingerprint))
        {
            tlsConfig.Utls = new UtlsConfig
            {
                Enabled = true,
                Fingerprint = tls.Fingerprint
            };
        }

        if (!string.IsNullOrEmpty(tls.Alpn))
        {
            tlsConfig.Alpn = tls.Alpn
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
        }

        return tlsConfig;
    }

}
