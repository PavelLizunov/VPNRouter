using System.Text.Json.Serialization;

namespace VPNRouter.Core.Models;

public class Profile
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("processes")]
    public List<ProcessRule> Processes { get; set; } = new();

    // Session only. A pattern or child can match a removed rule again on any scan.
    internal HashSet<string>? ExcludedProcessNames { get; set; }
    // Direct routes match exact process names, unlike legacy profile exclusions.
    internal HashSet<string>? DirectProcessNames { get; set; }

    [JsonPropertyName("dns_mode")]
    public string DnsMode { get; set; } = "vpn_only";

    [JsonPropertyName("block_on_vpn_fail")]
    public bool BlockOnVpnFail { get; set; } = false;

    [JsonPropertyName("android_packages")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> AndroidPackages { get; set; } = new();
}

public class ProfileCollection
{
    [JsonPropertyName("profiles")]
    public List<Profile> Profiles { get; set; } = new();

    // Session only. Restoring the original guard must not activate any group.
    internal HashSet<string>? GuardedManualNames { get; set; }
}
