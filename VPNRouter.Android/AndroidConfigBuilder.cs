using System.Text.Json.Nodes;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Android;

public static class AndroidConfigBuilder
{
    public static string BuildConfigJson(string vlessUri, string? logOutputPath = null)
    {
        if (AndroidSubscriptionRefresh.IsRetiredUri(vlessUri))
            throw new AndroidSubscriptionRefresh.RetiredTransportException();
        var entry = ServerUriParser.Parse(vlessUri);
        return BuildConfigJson(entry, logOutputPath);
    }

    public static string BuildConfigJson(VlessServerEntry entry, string? logOutputPath = null) =>
        BuildConfigJson(entry, logOutputPath, onMissingRuleSet: null, out _);

    internal static string BuildConfigJson(VlessServerEntry entry, string? logOutputPath, Action<string>? onMissingRuleSet,
        out string? restoreSource, Action<string>? captureSources = null)
    {
        if (AndroidSubscriptionRefresh.IsRetiredRow(entry))
            throw new AndroidSubscriptionRefresh.RetiredTransportException();
        var settings = CreateAndroidSettings("generated");
        var pool = AndroidStorage.PrepareServerPool(settings.Vless, entry);
        restoreSource = pool.RestoreSource;

        var profile = new Profile
        {
            Name = "AndroidDefault",
            DnsMode = "vpn_only",
            BlockOnVpnFail = AndroidStorage.GetBlockOnVpnFail(),
        };

        var isSuperStrict = SuperStrictPolicy.IsEnabled(settings);
        var effectiveMissingRuleSet = isSuperStrict ? ConfigGenerator.RejectMissingRuleSet : onMissingRuleSet;
        var processNames = System.Array.Empty<string>();
        var sbConfig = ConfigGenerator.Generate(profile, processNames, settings, strictDnsOverride: null,
            isServerAlive: null, resolveRuleSet: null, onMissingRuleSet: effectiveMissingRuleSet);
        captureSources?.Invoke(pool.DescribeSources(sbConfig));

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

        return InjectDpiBypass(PatchLogPathForAndroid(json, logOutputPath), AndroidStorage.GetDpiBypassMode());
    }

    public static string BuildConfigJsonFromCustom(string rawJson, string? logOutputPath = null) =>
        BuildConfigJsonFromCustom(rawJson, logOutputPath, onMissingRuleSet: null);

    internal static string BuildConfigJsonFromCustom(string rawJson, string? logOutputPath, Action<string>? onMissingRuleSet)
    {
        var settings = CreateAndroidSettings("custom");
        var isSuperStrict = SuperStrictPolicy.IsEnabled(settings);
        var effectiveMissingRuleSet = isSuperStrict ? ConfigGenerator.RejectMissingRuleSet : onMissingRuleSet;
        var processNames = System.Array.Empty<string>();
        var injectedJson = CustomConfigInjector.Inject(rawJson, processNames, settings, effectiveMissingRuleSet);
        if (isSuperStrict)
            injectedJson = VPNRouter.Core.Platform.FirewallEndpointExtractor.PinUnderlayHostnames(injectedJson);
        return InjectDpiBypass(PatchLogPathForAndroid(injectedJson, logOutputPath), AndroidStorage.GetDpiBypassMode());
    }

    private static AppSettings CreateAndroidSettings(string configMode)
    {
        var settings = new AppSettings();
        settings.App.RoutingMode = "full";
        settings.App.LogLevel = "info";
        settings.App.ConfigMode = configMode;
        settings.App.BypassRussianTraffic = AndroidStorage.GetBypassRussianTraffic();
        settings.App.BlockAds = AndroidStorage.GetBlockAds();
        settings.App.SuperStrictMode = AndroidStorage.GetSuperStrictMode();
        AndroidDnsPreference.Apply(settings, AndroidStorage.GetDnsStrategy());
        return settings;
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

            return root.ToJsonString(new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true
            });
        }
        catch
        {
            return json;
        }
    }
}
