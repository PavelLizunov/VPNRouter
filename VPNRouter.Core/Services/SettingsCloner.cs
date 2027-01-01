#nullable enable

using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

/// <summary>
/// Deep-clones <see cref="AppSettings"/> matching YAML serialization round-trip semantics
/// (copying every YAML-persisted property while leaving <c>[YamlIgnore]</c> and transient
/// runtime state unset), without paying YAML serialize + deserialize CPU/GC overhead.
/// Verified against <see cref="SettingsLoader"/> YAML serialization by reflection tests.
/// </summary>
internal static class SettingsCloner
{
    internal static AppSettings Clone(AppSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);

        return new AppSettings
        {
            SchemaVersion = source.SchemaVersion,
            App = source.App is null ? null! : CloneAppConfig(source.App),
            ProfileSources = CloneList(source.ProfileSources, CloneProfileSource)!,
            ActiveProfile = source.ActiveProfile,
            Vless = source.Vless is null ? null! : CloneVlessConfig(source.Vless),
            Tun = source.Tun is null ? null! : CloneTunSettings(source.Tun),
            Dns = source.Dns is null ? null! : CloneDnsSettings(source.Dns),
            SingBox = source.SingBox is null ? null! : CloneSingBoxSettings(source.SingBox),
            Monitoring = source.Monitoring is null ? null! : CloneMonitoringSettings(source.Monitoring),
            CustomApps = CloneStringList(source.CustomApps)!,
            CategoryScannerCopies = CloneStringList(source.CategoryScannerCopies),
            CatalogFallback = CloneList(source.CatalogFallback, CloneCatalogGroupFallback),
            CustomGroupApps = CloneStringListDictionary(source.CustomGroupApps)!,
            CustomCategories = CloneList(source.CustomCategories, CloneCustomCategory)!,
            ExcludedApps = CloneStringList(source.ExcludedApps)!,
            Update = source.Update is null ? null! : CloneUpdateSettings(source.Update),
        };
    }

    private static AppConfig CloneAppConfig(AppConfig s) => new()
    {
        LogLevel = s.LogLevel,
        LogFile = s.LogFile,
        RoutingMode = s.RoutingMode,
        ConnectionIntent = s.ConnectionIntent,
        RoutingAppsMode = s.RoutingAppsMode,
        RoutingAppsInclude = CloneStringList(s.RoutingAppsInclude)!,
        RoutingAppsIncludeInitialized = s.RoutingAppsIncludeInitialized,
        RoutingAppsExclude = CloneStringList(s.RoutingAppsExclude)!,
        Theme = s.Theme,
        Language = s.Language,
        UiMode = s.UiMode,
        ConfigMode = s.ConfigMode,
        SimpleServerLink = s.SimpleServerLink,
        SimpleServerLinkRow = s.SimpleServerLinkRow,
        CustomConfig = s.CustomConfig,
        CustomConfigs = CloneList(s.CustomConfigs, CloneCustomConfigEntry)!,
        ActiveCustomConfig = s.ActiveCustomConfig,
        SubscriptionUrl = s.SubscriptionUrl,
        SubscriptionServers = CloneList(s.SubscriptionServers, CloneVlessServerEntry)!,
        ActiveSubscriptionServer = s.ActiveSubscriptionServer,
        ActiveSubscriptionId = s.ActiveSubscriptionId,
        ActiveSubscriptionRow = s.ActiveSubscriptionRow,
        ActiveSubscriptionSuggested = s.ActiveSubscriptionSuggested,
        SubscriptionPreference = s.SubscriptionPreference is null ? null : CloneSubscriptionServerPreference(s.SubscriptionPreference),
        Subscriptions = CloneList(s.Subscriptions, CloneSubscriptionEntry)!,
        BypassRussianTraffic = s.BypassRussianTraffic,
        CustomDirectRules = CloneList(s.CustomDirectRules, CloneCustomDirectRule)!,
        CustomRules = CloneList(s.CustomRules, CloneCustomRule)!,
        CustomRulesPriority = s.CustomRulesPriority,
        ForceIpv4Only = s.ForceIpv4Only,
        BlockQuicOnTcpProxy = s.BlockQuicOnTcpProxy,
        StrictMode = s.StrictMode,
        SuperStrictMode = s.SuperStrictMode,
        FreeConfigSecurityWarningAcked = s.FreeConfigSecurityWarningAcked,
        UserFreeSources = CloneList(s.UserFreeSources, CloneUserFreeSource)!,
        StrictDns = s.StrictDns,
        ResolveLanViaSystemDns = s.ResolveLanViaSystemDns,
        LanDnsSuffixes = CloneStringList(s.LanDnsSuffixes)!,
        BlockAds = s.BlockAds,
        ZapretEnabled = s.ZapretEnabled,
        ZapretStrategy = s.ZapretStrategy,
        ZapretCustomArgs = s.ZapretCustomArgs,
        Zapret2Enabled = s.Zapret2Enabled,
        Zapret2Strategy = s.Zapret2Strategy,
        Zapret2CustomArgs = s.Zapret2CustomArgs,
        TgProxyEnabled = s.TgProxyEnabled,
        TgProxyPort = s.TgProxyPort,
        TgProxySecret = s.TgProxySecret,
        AutostartVpn = s.AutostartVpn,
        AutostartZapret = s.AutostartZapret,
        AutostartTgProxy = s.AutostartTgProxy,
        AutostartUi = s.AutostartUi,
        FlushDnsOnStart = s.FlushDnsOnStart,
        DnsLeakLockdown = s.DnsLeakLockdown,
        PlaceholderPruneCount = s.PlaceholderPruneCount,
        PlaceholderPruneAtUtc_Str = s.PlaceholderPruneAtUtc_Str,
    };

    private static VlessConfig CloneVlessConfig(VlessConfig s) => new()
    {
        Server = s.Server,
        Port = s.Port,
        Uuid = s.Uuid,
        Flow = s.Flow,
        Security = s.Security,
        Reality = s.Reality is null ? null! : CloneReality(s.Reality),
        Tls = s.Tls is null ? null! : CloneTls(s.Tls),
        Transport = s.Transport is null ? null! : CloneTransport(s.Transport),
        Servers = CloneList(s.Servers, CloneVlessServerEntry)!,
        ActiveServer = s.ActiveServer,
        ActiveServerRow = s.ActiveServerRow,
        AutoSelectBestServer = s.AutoSelectBestServer,
    };

    internal static VlessServerEntry CloneVlessServerEntry(VlessServerEntry s) => new()
    {
        Name = s.Name,
        UseAsSingleOutbound = s.UseAsSingleOutbound,
        Protocol = s.Protocol,
        Dnstt = s.Dnstt is null ? null : CloneDnstt(s.Dnstt),
        TurnRelay = s.TurnRelay is null ? null : CloneTurnRelay(s.TurnRelay),
        TrustTunnel = s.TrustTunnel is null ? null : CloneTrustTunnel(s.TrustTunnel),
        Mieru = s.Mieru is null ? null : CloneMieru(s.Mieru),
        DnsttRefreshBinding = s.DnsttRefreshBinding,
        DnsttOriginalBinding = s.DnsttOriginalBinding,
        Server = s.Server,
        DirectIpv6 = s.DirectIpv6,
        Port = s.Port,
        Uuid = s.Uuid,
        Flow = s.Flow,
        PacketEncoding = s.PacketEncoding,
        VmessSecurity = s.VmessSecurity,
        AlterId = s.AlterId,
        Security = s.Security,
        Reality = s.Reality is null ? null! : CloneReality(s.Reality),
        Tls = s.Tls is null ? null! : CloneTls(s.Tls),
        Transport = s.Transport is null ? null! : CloneTransport(s.Transport),
        Username = s.Username,
        Password = s.Password,
        Method = s.Method,
        CongestionControl = s.CongestionControl,
        UdpRelayMode = s.UdpRelayMode,
        ObfsType = s.ObfsType,
        ObfsPassword = s.ObfsPassword,
        HysteriaUpMbps = s.HysteriaUpMbps,
        HysteriaDownMbps = s.HysteriaDownMbps,
        HysteriaPortRanges = s.HysteriaPortRanges,
        HysteriaSpkiSha256 = s.HysteriaSpkiSha256,
        Awg = s.Awg is null ? null : CloneAwg(s.Awg),
        Plugin = s.Plugin,
        PluginOpts = s.PluginOpts,
        ShadowsocksUotVersion = s.ShadowsocksUotVersion,
        PairGroup = s.PairGroup,
        OutboundId = s.OutboundId,
        DetourVia = s.DetourVia,
        NaiveQuic = s.NaiveQuic,
        DnsDomain = s.DnsDomain,
        DnsResolvers = CloneStringList(s.DnsResolvers)!,
        DnsUseSystemResolver = s.DnsUseSystemResolver,
        DnsAuthoritative = CloneStringList(s.DnsAuthoritative)!,
        DnsLeafCertPem = s.DnsLeafCertPem,
        DnsLeafFingerprint = s.DnsLeafFingerprint,
    };

    private static VlessRealityConfig CloneReality(VlessRealityConfig s) => new()
    {
        Enabled = s.Enabled,
        ServerName = s.ServerName,
        Fingerprint = s.Fingerprint,
        PublicKey = s.PublicKey,
        ShortId = s.ShortId,
    };

    private static VlessTlsConfig CloneTls(VlessTlsConfig s) => new()
    {
        Enabled = s.Enabled,
        ServerName = s.ServerName,
        Insecure = s.Insecure,
        Fingerprint = s.Fingerprint,
        Alpn = s.Alpn,
    };

    private static VlessTransportConfig CloneTransport(VlessTransportConfig s) => new()
    {
        Type = s.Type,
        Path = s.Path,
        Headers = s.Headers is null ? null! : new Dictionary<string, string>(s.Headers),
        MaxEarlyData = s.MaxEarlyData,
        EarlyDataHeaderName = s.EarlyDataHeaderName,
        Mode = s.Mode,
        Host = s.Host,
        XPaddingBytes = s.XPaddingBytes,
        NoGrpcHeader = s.NoGrpcHeader,
    };

    private static AwgConfig CloneAwg(AwgConfig s) => new()
    {
        PrivateKey = s.PrivateKey,
        Address = CloneStringList(s.Address)!,
        PeerPublicKey = s.PeerPublicKey,
        PresharedKey = s.PresharedKey,
        Keepalive = s.Keepalive,
        Jc = s.Jc,
        Jmin = s.Jmin,
        Jmax = s.Jmax,
        S1 = s.S1,
        S2 = s.S2,
        S3 = s.S3,
        S4 = s.S4,
        H1 = s.H1,
        H2 = s.H2,
        H3 = s.H3,
        H4 = s.H4,
        I1 = s.I1,
        I2 = s.I2,
        I3 = s.I3,
        I4 = s.I4,
        I5 = s.I5,
        HeaderProtectionKey = s.HeaderProtectionKey,
        ContentPaddingAddition = s.ContentPaddingAddition,
        RandomTrailers = s.RandomTrailers,
        DisableCookies = s.DisableCookies,
        RandomTrailersExplicitFalse = s.RandomTrailersExplicitFalse,
        DisableCookiesExplicitFalse = s.DisableCookiesExplicitFalse,
    };

    private static DnsttProfile CloneDnstt(DnsttProfile s) => new()
    {
        Domain = s.Domain,
        NoiseKey = s.NoiseKey,
        SshHostKey = s.SshHostKey,
        SshPrivateKey = s.SshPrivateKey,
    };

    private static TurnRelayConfig CloneTurnRelay(TurnRelayConfig s) => new()
    {
        Provider = s.Provider,
        ServerType = s.ServerType,
        TurnServer = s.TurnServer,
        TurnUsername = s.TurnUsername,
        TurnPassword = s.TurnPassword,
        Password = s.Password,
        ServerFingerprint = s.ServerFingerprint,
        Connections = s.Connections,
        Mode = s.Mode,
        Udp = s.Udp,
    };

    private static TrustTunnelProfile CloneTrustTunnel(TrustTunnelProfile s) => new()
    {
        Quic = s.Quic,
        Udp = s.Udp,
        CertificatePublicKeySha256 = s.CertificatePublicKeySha256,
    };

    private static MieruProfile CloneMieru(MieruProfile s) => new()
    {
        Transport = s.Transport,
        Multiplexing = s.Multiplexing,
        HandshakeMode = s.HandshakeMode,
    };

    private static SubscriptionEntry CloneSubscriptionEntry(SubscriptionEntry s) => new()
    {
        Id = s.Id,
        Name = s.Name,
        Url = s.Url,
        Enabled = s.Enabled,
        LastRefreshedAt = s.LastRefreshedAt,
        LastServerCount = s.LastServerCount,
        CacheRejected = s.CacheRejected,
        Servers = CloneList(s.Servers, CloneVlessServerEntry)!,
        UserInfo = s.UserInfo,
    };

    private static SubscriptionServerPreference CloneSubscriptionServerPreference(SubscriptionServerPreference s) => new()
    {
        CategoryName = s.CategoryName,
        Automatic = s.Automatic,
        FeedId = s.FeedId,
        RowKey = s.RowKey,
    };

    private static TunSettings CloneTunSettings(TunSettings s) => new()
    {
        InterfaceName = s.InterfaceName,
        Ipv4Address = s.Ipv4Address,
        Ipv6Enabled = s.Ipv6Enabled,
        Mtu = s.Mtu,
        AutoRoute = s.AutoRoute,
        StrictRoute = s.StrictRoute,
        RouteExcludeAddress = CloneStringList(s.RouteExcludeAddress)!,
    };

    private static DnsSettings CloneDnsSettings(DnsSettings s) => new()
    {
        Strategy = s.Strategy,
        VpnDns = s.VpnDns,
        LocalDns = s.LocalDns,
    };

    private static SingBoxSettings CloneSingBoxSettings(SingBoxSettings s) => new()
    {
        ExecutablePath = s.ExecutablePath,
        AutoDownload = s.AutoDownload,
        DownloadUrl = s.DownloadUrl,
        ClashApi = s.ClashApi,
        ClashApiSecret = s.ClashApiSecret,
    };

    private static MonitoringSettings CloneMonitoringSettings(MonitoringSettings s) => new()
    {
        HealthCheckInterval = s.HealthCheckInterval,
        RestartOnFailure = s.RestartOnFailure,
        MaxRestartAttempts = s.MaxRestartAttempts,
        ProcessScanInterval = s.ProcessScanInterval,
    };

    private static UpdateSettings CloneUpdateSettings(UpdateSettings s) => new()
    {
        GitHubRepo = s.GitHubRepo,
        AutoCheck = s.AutoCheck,
        Channel = s.Channel,
    };

    private static ProfileSource CloneProfileSource(ProfileSource s) => new()
    {
        Type = s.Type,
        Url = s.Url,
        Path = s.Path,
        UpdateInterval = s.UpdateInterval,
    };

    private static CatalogGroupFallback CloneCatalogGroupFallback(CatalogGroupFallback s) => new()
    {
        Name = s.Name,
        Processes = CloneStringList(s.Processes)!,
        BlockOnVpnFail = s.BlockOnVpnFail,
    };

    private static CustomCategory CloneCustomCategory(CustomCategory s) => new()
    {
        Name = s.Name,
        Apps = CloneStringList(s.Apps)!,
        Enabled = s.Enabled,
    };

    private static CustomConfigEntry CloneCustomConfigEntry(CustomConfigEntry s) => new()
    {
        Name = s.Name,
        Path = s.Path,
        LegacyImport = s.LegacyImport,
    };

    private static CustomDirectRule CloneCustomDirectRule(CustomDirectRule s) => new()
    {
        Type = s.Type,
        Value = s.Value,
        Comment = s.Comment,
        Enabled = s.Enabled,
    };

    private static CustomRule CloneCustomRule(CustomRule s) => new()
    {
        Action = s.Action,
        Type = s.Type,
        Value = s.Value,
        Comment = s.Comment,
        Enabled = s.Enabled,
    };

    private static UserFreeSource CloneUserFreeSource(UserFreeSource s) => new()
    {
        Name = s.Name,
        Url = s.Url,
        Enabled = s.Enabled,
        AddedAt = s.AddedAt,
    };

    private static List<string>? CloneStringList(List<string>? source) =>
        source is null ? null : new List<string>(source);

    private static List<T>? CloneList<T>(List<T>? source, Func<T, T> cloneItem) where T : class
    {
        if (source is null) return null;
        var result = new List<T>(source.Count);
        foreach (var item in source)
            result.Add(item is null ? null! : cloneItem(item));
        return result;
    }

    private static Dictionary<string, List<string>>? CloneStringListDictionary(
        Dictionary<string, List<string>>? source)
    {
        if (source is null) return null;
        var result = new Dictionary<string, List<string>>(source.Count, source.Comparer);
        foreach (var kv in source)
            result[kv.Key] = CloneStringList(kv.Value)!;
        return result;
    }
}
