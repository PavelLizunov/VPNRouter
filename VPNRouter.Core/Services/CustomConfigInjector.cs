using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using VPNRouter.Core.Models;
using Text = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Core.Services;

public static partial class CustomConfigInjector
{
    internal static readonly JsonSerializerOptions InjectorOutputOptions = new()
    {
        WriteIndented = true,
        TypeInfoResolver = JsonTypeInfoResolver.Combine(
            Json.AppJsonContext.Default,
            new DefaultJsonTypeInfoResolver()),
    };
    public static string Inject(string rawJson, IEnumerable<string> processNames, AppSettings settings) =>
        Inject(rawJson, processNames, settings, onMissingRuleSet: null);

    internal static string Inject(string rawJson, IEnumerable<string> processNames, AppSettings settings,
        Action<string>? onMissingRuleSet, Func<string, CancellationToken, Task<bool>>? checkGeoContents = null,
        Func<string, string, string?>? resolveRuleSet = null)
    {
        var config = JsonNode.Parse(rawJson) as JsonObject
            ?? throw new JsonException("Custom sing-box config root is not an object");

        var forkErrors = CheckForkFeatureSupport(config);
        if (forkErrors.Count > 0)
            throw new NotSupportedException(forkErrors[0]);

        ThrowIfPlaceholderProxy(config);

        var isSuperStrict = SuperStrictPolicy.IsEnabled(settings);
        var effectiveOnMissingRuleSet = isSuperStrict ? ConfigGenerator.RejectMissingRuleSet : onMissingRuleSet;
        var routingAppsMode = (settings.App.RoutingAppsMode ?? "include")
            .ToLowerInvariant();
        var isExcludeMode = !isSuperStrict && routingAppsMode == "exclude";
        var isFullTunnel = isSuperStrict || (settings.App.RoutingMode ?? "split")
            .Equals("full", StringComparison.OrdinalIgnoreCase);

        var processes = isSuperStrict
            ? new List<string>()
            : ConfigGenerator.ResolveEffectiveAppProcesses(processNames, settings);

        bool isActionBased = DetectActionFormat(config);

        var proxyTag = FindProxyOutboundTag(config);

        RemoveLegacyGeoDns(config);

        checkGeoContents ??= RuleSetFile.ForRuntime(settings.SingBox);
        resolveRuleSet ??= (url, name) => RuleSetCacheManager.EnsureLocal(url, name, checkGeoContents);
        var hasGeoBypass = !isSuperStrict && GeoDataDownloader.UseGeoBypass(settings.App.BypassRussianTraffic, onMissingRuleSet, checkGeoContents);
        if (hasGeoBypass)
            _ = EnsureGeoProxyDns(config, proxyTag);

        string? adBlockPath = null;
        if (settings.App.BlockAds)
            adBlockPath = ConfigGenerator.ResolveAdBlock(resolveRuleSet, effectiveOnMissingRuleSet);

        if (isSuperStrict)
        {
            StripUnsupportedFeatures(
                config,
                SuperStrictPolicy.GetEffectiveRouteExcludeAddress(settings),
                settings.App.ForceIpv4Only,
                strictDns: true,
                settings.Tun.Ipv6Enabled,
                settings.Dns.LocalDns, preserveDenies: true);
            EnsureClashApi(config, settings.SingBox.ClashApi, settings.SingBox.ClashApiSecret);
            EnsureUrltest(config);
            ApplySuperStrictCustomPolicy(config, settings, proxyTag, adBlockPath, resolveRuleSet);
            return config.ToJsonString(InjectorOutputOptions);
        }

        if (!settings.App.BlockAds) EnsureDnsHijackRule(config);

        if (!isFullTunnel && processes.Count > 0)
        {
            if (isExcludeMode)
            {
                InjectRouteRules(config, processes, "direct", null, isActionBased);
                InjectDnsRules(config, processes, isActionBased, useRemoteDns: settings.App.StrictDns, proxyTag);
            }
            else
            {
                var (tcpTag, udpTag) = DetectTcpUdpSplit(config, proxyTag);
                InjectRouteRules(config, processes, tcpTag, udpTag, isActionBased);
                InjectDnsRules(config, processes, isActionBased, useRemoteDns: true, proxyTag);
            }
        }

        if (hasGeoBypass)
        {
            InjectGeoBypassRules(config, isActionBased, proxyTag);
        }

        StripUnsupportedFeatures(config, settings.Tun.GetEffectiveRouteExcludeAddress(), settings.App.ForceIpv4Only, settings.App.StrictDns, settings.Tun.Ipv6Enabled, settings.Dns.LocalDns);

        SetRouteFinal(config, isFullTunnel, isExcludeMode, proxyTag);

        SetDnsFinal(config, settings, isFullTunnel, isExcludeMode, proxyTag);

        EnsureDefaultDomainResolver(config, settings.Dns.LocalDns);
        EnsureClashApi(config, settings.SingBox.ClashApi, settings.SingBox.ClashApiSecret);
        EnsureUrltest(config);
        if (settings.App.BlockAds) InjectAdBlock(config, adBlockPath);
        EnsureTunSelfRouteGuard(config);

        return config.ToJsonString(InjectorOutputOptions);
    }

    private static string RegisterAdBlockSet(JsonObject route, string path)
    {
        var sets = (route["rule_set"] ??= new JsonArray()).AsArray();
        var declared = sets.OfType<JsonObject>().ToLookup(set => StjNodeHelpers.AsString(set["tag"]));
        const string baseTag = ConfigGenerator.AdBlockRuleSetTag;
        var tag = baseTag;
        var local = new JsonObject { ["type"] = "local", ["format"] = "binary", ["path"] = path, ["tag"] = tag };
        // A native import can already use the preferred tag for an unrelated source.
        for (int suffix = 2; declared.Contains(tag) && !declared[tag].Any(set => JsonNode.DeepEquals(set, local)); suffix++)
        {
            tag = $"{baseTag}-{suffix}";
            local["tag"] = tag;
        }
        if (!declared.Contains(tag)) sets.Add(local);
        return tag;
    }

    private static void InjectAdBlock(JsonObject config, string? path)
    {
        var route = (config["route"] ??= new JsonObject()).AsObject();
        JsonObject? adMatch = null;
        if (path != null)
        {
            var tag = RegisterAdBlockSet(route, path);
            adMatch = new JsonObject { ["rule_set"] = new JsonArray(JsonValue.Create(tag)) };
            var reject = adMatch.DeepClone().AsObject();
            reject["action"] = "reject";
            var dns = (config["dns"] ??= new JsonObject()).AsObject();
            var dnsRules = (dns["rules"] ??= new JsonArray()).AsArray();
            if (dnsRules.Count == 0 || !JsonNode.DeepEquals(dnsRules[0], reject))
                dnsRules.Insert(0, reject);
        }

        var routeRules = (route["rules"] ??= new JsonArray()).AsArray();
        var dnsMatch = new JsonObject
        {
            ["type"] = "logical", ["mode"] = "or",
            ["rules"] = new JsonArray(new JsonObject { ["port"] = 53 }, new JsonObject { ["protocol"] = "dns" })
        };

        // Keep the first-match semantics of the import. Only intercept a flow at the
        // point where the original rule (or route.final) would actually forward it.
        for (int i = 0; i <= routeRules.Count; i++)
        {
            var forward = i < routeRules.Count ? routeRules[i] as JsonObject : null;
            if (forward != null && !IsTerminalForward(forward)) continue;

            var match = ForwardMatch(forward);
            var hijack = GuardForward(match, dnsMatch, "hijack-dns");
            var block = adMatch == null ? null : GuardForward(match, adMatch, "reject");
            int previous = i - (block == null ? 1 : 2);
            if (previous >= 0 && JsonNode.DeepEquals(routeRules[previous], hijack) &&
                (block == null || JsonNode.DeepEquals(routeRules[previous + 1], block)))
                continue;
            routeRules.Insert(i++, hijack);
            if (block != null) routeRules.Insert(i++, block);
        }
    }

    private static bool IsTerminalForward(JsonObject rule) => (string?)rule["action"] switch
    {
        null or "" or "route" or "direct" => true,
        // Native route matching continues past bypass when it names no outbound.
        "bypass" => !string.IsNullOrEmpty((string?)rule["outbound"]),
        _ => false
    };

    private static void ThrowIfPlaceholderProxy(JsonObject config)
    {
        var outboundsForGate = config["outbounds"] as JsonArray;
        if (outboundsForGate != null && outboundsForGate.Count > 0)
        {
            var proxyForGate = ConfigSanityCheck.FindFirstProxyOutbound(outboundsForGate);
            if (proxyForGate != null)
            {
                var offendingField = ConfigSanityCheck.InspectOutbound(proxyForGate);
                if (offendingField != null)
                {
                    var reality = proxyForGate["tls"]?["reality"] as JsonObject;
                    var offendingValue = offendingField switch
                    {
                        "reality.public_key" => StjNodeHelpers.AsString(reality?["public_key"]) ?? "",
                        "reality.short_id" => StjNodeHelpers.AsString(reality?["short_id"]) ?? "",
                        "server" => StjNodeHelpers.AsString(proxyForGate["server"]) ?? "",
                        _ => "",
                    };
                    throw new PlaceholderConfigException(offendingField, offendingValue);
                }
            }
        }
    }

    private static void SetRouteFinal(JsonObject config, bool isFullTunnel, bool isExcludeMode, string proxyTag)
    {
        var route = config["route"] as JsonObject;
        if (route == null)
        {
            route = new JsonObject { ["rules"] = new JsonArray() };
            config["route"] = route;
        }
        route["final"] = (isFullTunnel || isExcludeMode) ? proxyTag : "direct";
        if (isFullTunnel)
            SanitizeFullTunnelDirectRules(config);
    }

    private static void SetDnsFinal(
        JsonObject config, AppSettings settings, bool isFullTunnel, bool isExcludeMode, string proxyTag)
    {
        var wantRemoteDns = isFullTunnel || isExcludeMode || settings.App.StrictDns;
        var dnsForFinal = config["dns"] as JsonObject;
        var dnsServersForFinal = dnsForFinal?["servers"] as JsonArray;
        if (wantRemoteDns)
        {
            if (dnsForFinal == null)
            {
                dnsForFinal = new JsonObject();
                config["dns"] = dnsForFinal;
            }
            if (dnsServersForFinal == null)
            {
                dnsServersForFinal = new JsonArray();
                dnsForFinal["servers"] = dnsServersForFinal;
            }
            if (isFullTunnel || isExcludeMode)
                dnsForFinal["strategy"] = "ipv4_only";
            var remoteTag = FindRemoteDnsTag(dnsServersForFinal, config["outbounds"] as JsonArray, config["endpoints"] as JsonArray)
                            ?? EnsureSynthesizedRemoteDns(dnsServersForFinal, proxyTag);
            if (!string.IsNullOrEmpty(remoteTag))
                dnsForFinal["final"] = remoteTag;
        }
        else if (dnsForFinal != null && dnsServersForFinal != null && dnsServersForFinal.Count > 0)
        {
            var localTag = FindLocalDnsTag(dnsServersForFinal);
            if (!string.IsNullOrEmpty(localTag))
                dnsForFinal["final"] = localTag;
        }
    }

    public static (bool IsValid, List<string> Errors) Validate(string rawJson) => Validate(rawJson, display: false);

    internal static string? ValidationIssue(string rawJson)
    {
        var (valid, errors) = Validate(rawJson, display: true);
        return valid ? null : errors.FirstOrDefault() ?? Text.JsonCheckSyntax;
    }

    private static (bool IsValid, List<string> Errors) Validate(string rawJson, bool display)
    {
        var errors = new List<string>();

        JsonObject config;
        try
        {
            var options = new JsonDocumentOptions { AllowDuplicateProperties = false };
            if (JsonNode.Parse(rawJson, documentOptions: options) is not JsonObject root)
                return (false, [display ? Text.JsonObjectExpected : "Invalid JSON: root must be a JSON object"]);
            config = root;
        }
        catch (JsonException ex)
        {
            if (display) return (false, [JsonLocation(rawJson, ex)]);
            return (false, ["Invalid JSON: check the syntax and duplicate properties"]);
        }

        // Check the shape before inspecting nested options. A scalar or a null
        // item is not a proxy, and must never make an invalid profile eligible.
        var tags = new HashSet<string>(StringComparer.Ordinal);
        bool hasWireGuardEndpoint = false;
        bool hasProxy = false;
        foreach (var section in new[] { "endpoints", "outbounds" })
        {
            if (!config.TryGetPropertyValue(section, out var node)) continue;
            if (node is not JsonArray entries)
            {
                errors.Add(display ? Text.JsonArrayExpected(section) : $"'{section}' must be an array");
                continue;
            }
            int number = 0;
            foreach (var item in entries)
            {
                number++;
                if (item is not JsonObject entry || entry["type"] is not JsonValue kind ||
                    !kind.TryGetValue<string>(out var type) || string.IsNullOrWhiteSpace(type))
                {
                    errors.Add(display ? Text.JsonTypeExpected(section, number) :
                        $"Each '{section}' entry must be an object with a nonempty string type");
                    continue;
                }
                if (entry.TryGetPropertyValue("tag", out var tagNode))
                {
                    if (tagNode is not JsonValue value || !value.TryGetValue<string>(out var tag))
                        errors.Add(display ? Text.JsonTagExpected(section, number) : $"Each '{section}' tag must be a string");
                    else if (!string.IsNullOrEmpty(tag) && !tags.Add(tag))
                        errors.Add(display ? Text.JsonDuplicateTag : "Duplicate outbound tag in outbounds or endpoints");
                }
                if (section == "endpoints")
                    hasWireGuardEndpoint |= type == "wireguard";
                else
                {
                    if (entry["transport"] is not (null or JsonObject))
                        errors.Add(display ? Text.JsonTransportExpected(number) : "Outbound transport must be an object");
                    hasProxy |= type is not ("direct" or "block" or "dns");
                }
            }
        }
        if (errors.Count != 0) return (false, errors);
        errors.AddRange(CheckForkFeatureSupport(config, display));
        if (!hasProxy && !hasWireGuardEndpoint)
            errors.Add(display ? Text.JsonProxyRequired : config["outbounds"] is JsonArray { Count: > 0 }
                ? "No proxy outbound found (all outbounds are direct/block/dns)"
                : "No 'outbounds' array in config");
        return (errors.Count == 0, errors);
    }

    // The parser counts UTF-8 bytes from zero. The editor displays Unicode
    // characters from one, including indentation and leading empty lines.
    private static string JsonLocation(string json, JsonException error)
    {
        if (error.LineNumber is not { } line || error.BytePositionInLine is not { } offset)
            return Text.JsonCheckSyntax;
        var tail = json.AsSpan();
        for (long i = 0; i < line; ++i)
        {
            int end = tail.IndexOf('\n');
            if (end < 0) return Text.JsonCheckSyntax;
            tail = tail[(end + 1)..];
        }
        long column = 1;
        foreach (var rune in tail.EnumerateRunes())
        {
            if (rune.Value is '\r' or '\n' || offset < rune.Utf8SequenceLength) break;
            offset -= rune.Utf8SequenceLength;
            ++column;
        }
        return Text.JsonPosition(line + 1, column);
    }

    internal static (bool NeedsAwg, bool NeedsXhttp, bool NeedsTurnRelay) DetectForkOnlyFeatures(JsonObject config)
    {
        var needsAwg = false;
        var needsXhttp = false;
        var needsTurnRelay = false;

        if (config["endpoints"] is JsonArray endpoints)
            foreach (var ep in endpoints.OfType<JsonObject>())
                if (AwgOnlyEndpointFields.Any(ep.ContainsKey))
                    needsAwg = true;

        if (config["outbounds"] is JsonArray outbounds)
            foreach (var ob in outbounds.OfType<JsonObject>())
            {
                if (StjNodeHelpers.AsString(ob["transport"]?["type"]) == "xhttp")
                    needsXhttp = true;
                if (string.Equals(StjNodeHelpers.AsString(ob["type"]), "turnrelay", StringComparison.OrdinalIgnoreCase))
                    needsTurnRelay = true;
            }

        return (needsAwg, needsXhttp, needsTurnRelay);
    }

    public static (string protocols, string server) ParseConfigInfo(string rawJson)
    {
        try
        {
            var config = JsonNode.Parse(rawJson) as JsonObject;
            if (config == null) return ("?", "?");
            var outbounds = config["outbounds"] as JsonArray;
            if (outbounds == null) return ("?", "?");

            var protocols = new HashSet<string>();
            string? server = null;

            foreach (var ob in outbounds)
            {
                if (ob is not JsonObject obObj) continue;
                var type = StjNodeHelpers.AsString(obObj["type"]);
                if (type == "direct" || type == "block" || type == "dns" || type == "selector" || type == "urltest")
                    continue;

                if (type != null)
                    protocols.Add(type.ToUpperInvariant());

                if (server == null)
                    server = StjNodeHelpers.AsString(obObj["server"]);
            }

            return (
                protocols.Count > 0 ? string.Join("+", protocols) : "?",
                server ?? "?"
            );
        }
        catch
        {
            return ("?", "?");
        }
    }

    private static (string tcpTag, string udpTag) DetectTcpUdpSplit(JsonObject config, string proxyTag)
    {
        var outbounds = config["outbounds"] as JsonArray;
        if (outbounds == null) return (proxyTag, proxyTag);

        var proxyOutbound = outbounds.FirstOrDefault(o => StjNodeHelpers.AsString(o?["tag"]) == proxyTag);
        if (proxyOutbound == null) return (proxyTag, proxyTag);

        var proxyType = StjNodeHelpers.AsString(proxyOutbound["type"]);
        if (proxyType != "selector" && proxyType != "urltest") return (proxyTag, proxyTag);

        var childTags = proxyOutbound["outbounds"] as JsonArray;
        if (childTags == null || childTags.Count < 2) return (proxyTag, proxyTag);

        string? vlessTag = null;
        string? quicTag = null;

        foreach (var childTagToken in childTags)
        {
            var childTag = StjNodeHelpers.AsString(childTagToken);
            if (childTag == null) continue;
            var child = outbounds.FirstOrDefault(o => StjNodeHelpers.AsString(o?["tag"]) == childTag);
            if (child == null) continue;

            var childType = StjNodeHelpers.AsString(child["type"]);
            if (childType == "vless" && vlessTag == null)
                vlessTag = childTag;
            else if ((childType == "tuic" || childType == "hysteria2" || childType == "hysteria")
                     && quicTag == null)
                quicTag = childTag;
        }

        if (vlessTag != null && quicTag != null)
            return (vlessTag, quicTag);

        return (proxyTag, proxyTag);
    }
}
