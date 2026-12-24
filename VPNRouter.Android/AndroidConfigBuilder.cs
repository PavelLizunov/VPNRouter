using System.Text.Json.Nodes;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

public static class AndroidConfigBuilder
{
    public static string BuildConfigJson(string vlessUri, string? logOutputPath = null)
    {
        var entry = ServerUriParser.Parse(vlessUri);
        return BuildConfigJson(entry, logOutputPath);
    }

    public static string BuildConfigJson(VlessServerEntry entry, string? logOutputPath = null) =>
        BuildConfigJson(entry, logOutputPath, onMissingRuleSet: null);

    internal static string BuildConfigJson(VlessServerEntry entry, string? logOutputPath, Action<string>? onMissingRuleSet)
    {
        var settings = new AppSettings();
        settings.App.RoutingMode = "full";
        settings.App.LogLevel = "info";
        settings.App.ConfigMode = "generated";
        settings.App.BypassRussianTraffic = AndroidStorage.GetBypassRussianTraffic();
        settings.App.BlockAds = AndroidStorage.GetBlockAds();
        settings.App.SuperStrictMode = AndroidStorage.GetSuperStrictMode();
        settings.App.ForceIpv4Only = AndroidStorage.GetDnsStrategy() switch
        {
            "prefer_ipv6" => false,
            "prefer_ipv4" => false,
            _ => true,
        };
        if (!string.IsNullOrEmpty(entry.DetourVia) || (!entry.UseAsSingleOutbound && AndroidStorage.GetAutoSelectBestServer()))
            AndroidStorage.PrepareServerPool(settings.Vless, entry);
        else
        {
            settings.Vless.Servers.Add(entry);
        }

        var profile = new Profile
        {
            Name = "AndroidDefault",
            DnsMode = "vpn_only",
            BlockOnVpnFail = AndroidStorage.GetBlockOnVpnFail(),
        };

        var isSuperStrict = SuperStrictPolicy.IsEnabled(settings);
        var processNames = System.Array.Empty<string>();
        var sbConfig = ConfigGenerator.Generate(profile, processNames, settings, strictDnsOverride: null,
            isServerAlive: null, resolveRuleSet: null, onMissingRuleSet: onMissingRuleSet);

        var leakCheck = LeakProtection.ValidateConfig(sbConfig, settings);
        foreach (var w in leakCheck.Warnings)
            Serilog.Log.Logger.Warning("[AndroidConfigBuilder] LeakProtection: {Warn}", w);
        if (!leakCheck.IsValid)
        {
            var errSummary = string.Join("; ", leakCheck.Errors);
            Serilog.Log.Logger.Warning("[AndroidConfigBuilder] LeakProtection errors: {Errors}", errSummary);
            if (isSuperStrict)
                throw new System.InvalidOperationException($"Super-strict configuration validation failed: {errSummary}");
        }

        var json = ConfigGenerator.Serialize(sbConfig);
        if (isSuperStrict)
            json = VPNRouter.Core.Platform.FirewallEndpointExtractor.PinUnderlayHostnames(json);

        var patched = PatchLogPathForAndroid(json, logOutputPath);

        return InjectDpiBypass(patched, AndroidStorage.GetDpiBypassMode());
    }

    public static string BuildConfigJsonFromCustom(string rawJson, string? logOutputPath = null) =>
        BuildConfigJsonFromCustom(rawJson, logOutputPath, onMissingRuleSet: null);

    internal static string BuildConfigJsonFromCustom(string rawJson, string? logOutputPath, Action<string>? onMissingRuleSet)
    {
        var settings = new AppSettings();
        settings.App.RoutingMode = "full";
        settings.App.LogLevel = "info";
        settings.App.ConfigMode = "custom";
        settings.App.BypassRussianTraffic = AndroidStorage.GetBypassRussianTraffic();
        settings.App.BlockAds = AndroidStorage.GetBlockAds();
        settings.App.SuperStrictMode = AndroidStorage.GetSuperStrictMode();
        settings.App.ForceIpv4Only = AndroidStorage.GetDnsStrategy() switch
        {
            "prefer_ipv6" => false,
            "prefer_ipv4" => false,
            _ => true,
        };

        var processNames = System.Array.Empty<string>();

        var injectedJson = CustomConfigInjector.Inject(rawJson, processNames, settings, onMissingRuleSet);

        if (settings.App.SuperStrictMode)
            injectedJson = VPNRouter.Core.Platform.FirewallEndpointExtractor.PinUnderlayHostnames(injectedJson);
        var patched = PatchLogPathForAndroid(injectedJson, logOutputPath);

        return InjectDpiBypass(patched, AndroidStorage.GetDpiBypassMode());
    }

    public static string InjectDpiBypass(string json, string mode)
        => AndroidDpiBypassInjector.Inject(json, mode);

    private static string PatchLogPathForAndroid(string json, string? logOutputPath)
    {
        try
        {
            var root = JsonNode.Parse(json) as JsonObject;
            if (root is null) return json;

            if (root["log"] is JsonObject logObj)
            {
                if (!string.IsNullOrEmpty(logOutputPath))
                {
                    logObj["output"] = logOutputPath;
                }
                else
                {
                    logObj.Remove("output");
                }
                var existingLevel = logObj["level"]?.GetValue<string>();
                if (string.IsNullOrEmpty(existingLevel)
                    || string.Equals(existingLevel, "trace", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(existingLevel, "debug", System.StringComparison.OrdinalIgnoreCase))
                {
                    logObj["level"] = "info";
                }
            }

            if (root["inbounds"] is JsonArray inbounds)
            {
                foreach (var inboundNode in inbounds)
                {
                    if (inboundNode is not JsonObject inb) continue;
                    var type = inb["type"]?.GetValue<string>();
                    if (type != "tun") continue;

                    inb["auto_route"] = false;
                    inb["strict_route"] = false;

                    inb["stack"] = "gvisor";

                    inb["mtu"] = 1500;
                }
            }

            if (root["outbounds"] is JsonArray outbounds)
            {
                foreach (var outboundNode in outbounds)
                {
                    if (outboundNode is not JsonObject ob) continue;
                    ob.Remove("tcp_keep_alive");
                    ob.Remove("tcp_keep_alive_interval");
                }
            }

            return root.ToJsonString(IndentedJsonOptions);
        }
        catch
        {
            return json;
        }
    }

    private static readonly System.Text.Json.JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true
    };
}
