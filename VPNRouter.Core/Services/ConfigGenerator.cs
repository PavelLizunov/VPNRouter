using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using VPNRouter.Core.Json;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public static partial class ConfigGenerator
{

    internal static int NormalizeTunMtu(int mtu)
        => mtu < TunSettings.MinimumMtu || mtu > TunSettings.MaximumMtu
            ? TunSettings.DefaultMtu
            : mtu;

    // The system stack delivers TUN traffic as inbound packets to a local
    // listener, which host firewalls such as ufw on Linux drop; gvisor does not.
    internal static string SelectTunStack(bool isMacOS, bool isLinux)
        => isMacOS || isLinux ? "gvisor" : "system";

    internal static string PlatformTunStack()
        => SelectTunStack(OperatingSystem.IsMacOS(), OperatingSystem.IsLinux());

    internal const int AwgEndpointMtu = 1420;

    internal static List<string> ResolveEffectiveAppProcesses(
        IEnumerable<string> resolvedProcessNames,
        AppSettings settings)
    {
        static List<string> Normalize(IEnumerable<string>? names) => (names ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Where(p => !p.Contains('*') && !p.Contains('?'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var routingAppsMode = (settings.App.RoutingAppsMode ?? "include")
            .ToLowerInvariant();
        if (routingAppsMode == "exclude")
            return Normalize(settings.App.RoutingAppsExclude);

        var explicitInclude = Normalize(settings.App.RoutingAppsInclude);
        if (explicitInclude.Count > 0 || settings.App.RoutingAppsIncludeInitialized)
            return explicitInclude;
        return Normalize(resolvedProcessNames);
    }

    internal static string ComputeAppRoutingFingerprint(
        IEnumerable<string> resolvedProcessNames,
        AppSettings settings)
    {
        if (SuperStrictPolicy.IsEnabled(settings))
            return "super_strict";

        if ((settings.App.RoutingMode ?? "split")
            .Equals("full", StringComparison.OrdinalIgnoreCase))
            return "full";

        var mode = (settings.App.RoutingAppsMode ?? "include")
            .Equals("exclude", StringComparison.OrdinalIgnoreCase)
            ? "exclude"
            : "include";
        var processes = ResolveEffectiveAppProcesses(resolvedProcessNames, settings)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
        return $"{mode}:{string.Join('\n', processes)}";
    }

    public static SingBoxConfig Generate(
        Profile profile,
        IEnumerable<string> resolvedProcessNames,
        AppSettings settings,
        bool? strictDnsOverride = null,
        Func<VlessServerEntry, bool>? isServerAlive = null) =>
        Generate(profile, resolvedProcessNames, settings, strictDnsOverride, isServerAlive,
            resolveRuleSet: null);

    internal static SingBoxConfig Generate(
        Profile profile,
        IEnumerable<string> resolvedProcessNames,
        AppSettings settings,
        bool? strictDnsOverride,
        Func<VlessServerEntry, bool>? isServerAlive,
        Func<string, string, string?>? resolveRuleSet, Action<string>? onMissingRuleSet = null,
        Func<string, CancellationToken, Task<bool>>? checkGeoContents = null)
    {
        checkGeoContents ??= RuleSetFile.ForRuntime(settings.SingBox);
        resolveRuleSet ??= (url, filename) => RuleSetCacheManager.EnsureLocal(url, filename, checkGeoContents);
        var isSuperStrict = SuperStrictPolicy.IsEnabled(settings);
        var effectiveOnMissingRuleSet = isSuperStrict ? RejectMissingRuleSet : onMissingRuleSet;
        var useGeoBypass = !isSuperStrict && GeoDataDownloader.UseGeoBypass(settings.App.BypassRussianTraffic, onMissingRuleSet, checkGeoContents);
        var routingAppsMode = (settings.App.RoutingAppsMode ?? "include")
            .ToLowerInvariant();
        var isExcludeMode = !isSuperStrict && routingAppsMode == "exclude";
        var appsProcessList = isSuperStrict
            ? new List<string>()
            : ResolveEffectiveAppProcesses(resolvedProcessNames, settings);

        if (!isSuperStrict && OperatingSystem.IsMacOS())
            appsProcessList = ExpandMacHelperNames(appsProcessList);

        // Root must not open a user-controlled log path on macOS. The app drains
        // stderr instead; the privileged config contract also enforces this.
        var logPath = OperatingSystem.IsMacOS() ? string.Empty : AppPaths.SingBoxLogPath;

        var outbounds = BuildOutbounds(settings, out bool hasUdpProxy,
            out bool isDnsTunnel, out var dnsTunnelResolverIps, out var endpoints,
            out bool proxyIsUdpNativeOutbound, isServerAlive);

        var proxyIsUdpNative = endpoints != null && endpoints.Count > 0;
        var proxyCarriesUdpNatively = proxyIsUdpNative || proxyIsUdpNativeOutbound;
        if (isSuperStrict && isDnsTunnel)
            throw new InvalidOperationException("The legacy DNS sidecar requires a direct route and cannot run in Super-strict mode.");
        var allowIpv6 = isSuperStrict && SuperStrictPolicy.SupportsIpv6Traffic(settings, endpoints);
        var tunAddresses = new List<string> { settings.Tun.Ipv4Address };
        if (allowIpv6)
            tunAddresses.Add("fdfe:dcba:9876::1/126");

        var tcpOnlyProxy = isSuperStrict
            ? SuperStrictPolicy.IsTcpOnlyProxy(outbounds, endpoints, hasUdpProxy)
            : outbounds.Any(outbound => outbound.Tag == "dnstt-transport");

        var dns = BuildDns(profile, appsProcessList, settings, isExcludeMode, strictDnsOverride, proxyIsUdpNative,
            allowIpv6, out var defaultDomainResolver);

        var config = new SingBoxConfig
        {
            Log = new SingBoxLog
            {
                Level = settings.App.LogLevel,
                Timestamp = true,
                Output = logPath
            },
            Dns = dns,
            Inbounds = BuildInbounds(settings, tunAddresses, proxyIsUdpNative, allowIpv6),
            Outbounds = outbounds,
            Endpoints = endpoints,
            Route = BuildRoute(profile, appsProcessList, tunAddresses, SuperStrictPolicy.EffectiveRoutingMode(settings),
                hasUdpProxy, isExcludeMode, settings.App.BlockQuicOnTcpProxy, isDnsTunnel, dnsTunnelResolverIps,
                proxyIsUdpNative: proxyCarriesUdpNatively, tcpOnlyProxy: tcpOnlyProxy,
                isSuperStrict: isSuperStrict, allowIpv6: allowIpv6, defaultDomainResolver: defaultDomainResolver),
            Experimental = new SingBoxExperimental
            {
                ClashApi = new ClashApi
                {
                    ExternalController = string.IsNullOrWhiteSpace(settings.SingBox?.ClashApi)
                        ? "127.0.0.1:9090" : settings.SingBox.ClashApi,
                    Secret = string.IsNullOrEmpty(settings.SingBox?.ClashApiSecret)
                        ? null : settings.SingBox.ClashApiSecret,
                }
            }
        };

        if (isSuperStrict)
        {
            if (settings.App.BlockAds)
                ApplyAdBlock(config, resolveRuleSet, effectiveOnMissingRuleSet);
            if (settings.App.CustomRules?.Count > 0)
                ApplyCustomRules(config, settings.App.CustomRules, resolveRuleSet, superStrictBlockOnly: true);
        }
        else
        {
            var customFirst = string.Equals(
                settings.App.CustomRulesPriority,
                "custom_first",
                StringComparison.OrdinalIgnoreCase);

            if (customFirst)
            {
                if (settings.App.BlockAds) ApplyAdBlock(config, resolveRuleSet, onMissingRuleSet);
                if (useGeoBypass)
                    ApplyGeoBypass(config);
                if (settings.App.CustomRules?.Count > 0)
                    ApplyCustomRules(config, settings.App.CustomRules, resolveRuleSet);
            }
            else
            {
                if (settings.App.CustomRules?.Count > 0)
                    ApplyCustomRules(config, settings.App.CustomRules, resolveRuleSet);
                if (settings.App.BlockAds) ApplyAdBlock(config, resolveRuleSet, onMissingRuleSet);
                if (useGeoBypass)
                    ApplyGeoBypass(config);
            }
        }

        if (ProductEdition.IsBusiness && !isSuperStrict)
        {
            var customFirst = string.Equals(settings.App.CustomRulesPriority, "custom_first", StringComparison.OrdinalIgnoreCase);
            BusinessDefaults.ApplyDns(config, settings.App.CustomRules ?? [], customFirst);
            BusinessDefaults.ApplyDomainTransports(config, hasUdpProxy, proxyCarriesUdpNatively,
                settings.App.BlockQuicOnTcpProxy);
            ApplyBusinessPortal(config, settings);
        }

        return config;
    }

    internal static readonly JsonSerializerOptions SingBoxOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = JsonTypeInfoResolver.Combine(
            AppJsonContext.Default,
            new DefaultJsonTypeInfoResolver()),
    };

    public static string Serialize(SingBoxConfig config)
    {
        return JsonSerializer.Serialize(config, Json.AppJsonContext.Default.SingBoxConfig);
    }

    private const int LinuxIproute2TableIndex = 2350;
    private const int LinuxIproute2RuleIndex = 8900;

    internal static string GetTunInterfaceName(TunSettings tun) =>
        OperatingSystem.IsMacOS() ? "utun99" : tun.InterfaceName;

    private static List<SingBoxInbound> BuildInbounds(AppSettings settings, List<string> addresses, bool proxyIsUdpNative, bool allowIpv6)
    {
        var routeExcludes = SuperStrictPolicy.GetEffectiveRouteExcludeAddress(settings);
        if (settings.BusinessPolicy?.Phone?.Rules.Any(rule => rule.Type == "ip_cidr" && rule.Value.Contains(':')) == true)
            throw new InvalidDataException("Business telephony IPv6 routes require IPv6 tunnel support.");
        if (settings.BusinessPolicy?.Phone is { } phone && phone.Rules.Any(rule =>
            rule.Type == "ip_cidr" && rule.Action == "proxy" &&
            routeExcludes.Any(excluded => BusinessPhonePolicy.IntersectsIp(rule.Value, excluded))))
            throw new InvalidDataException("Business telephony proxy conflicts with a required physical route.");
        var mtu = NormalizeTunMtu(settings.Tun.Mtu);
        if (allowIpv6)
            mtu = Math.Max(mtu, TunSettings.MinimumIpv6Mtu);
        return new List<SingBoxInbound>
        {
            new()
            {
                Type                    = "tun",
                Tag                     = "tun-in",
                InterfaceName           = OperatingSystem.IsMacOS() ? "utun99" : settings.Tun.InterfaceName,
                Address                 = addresses,
                Mtu                     = proxyIsUdpNative
                                            ? Math.Min(mtu, AwgEndpointMtu)
                                            : mtu,
                AutoRoute               = SuperStrictPolicy.IsEnabled(settings) || settings.Tun.AutoRoute,
                // Since 1.14, sing-box also runs native resolvectl helpers by default.
                // They can prompt and retain the TUN fd after exit, breaking immediate
                // restarts. Headless owns noninteractive steering and ships its DNS
                // grant. Other Linux frontends retain native DNS until they provide
                // equivalent integration. Explicit hijack-dns routing stays enabled.
                DnsMode                 = OperatingSystem.IsLinux() && SingBoxRuntimePolicy.Current != null
                                            ? "disabled" : null,
                StrictRoute             = false,
                RouteExcludeAddress     = routeExcludes.Count > 0
                                            ? routeExcludes
                                            : null,
                EndpointIndependentNat  = true,
                Stack                   = PlatformTunStack(),
                // sing-tun defaults (table 2022, rules from 9000) are shared with mihomo and
                // other sing-box clients; a collision fails our start and our cleanup deletes
                // the other client's routes.
                Iproute2TableIndex      = OperatingSystem.IsLinux() ? LinuxIproute2TableIndex : null,
                Iproute2RuleIndex       = OperatingSystem.IsLinux() ? LinuxIproute2RuleIndex : null
            }
        };
    }

}
