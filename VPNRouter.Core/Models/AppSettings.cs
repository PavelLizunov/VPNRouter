using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace VPNRouter.Core.Models;

public class AppSettings
{
    public const int CurrentSchemaVersion = 8;

    [YamlIgnore, JsonIgnore]
    internal IReadOnlyList<(string Url, DateTimeOffset? RefreshedAt)>? ProjectedSubscriptionCaches { get; set; }

    [YamlMember(Alias = "schema_version")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [YamlMember(Alias = "app")]
    public AppConfig App { get; set; } = new();

    [YamlMember(Alias = "profile_sources")]
    public List<ProfileSource> ProfileSources { get; set; } = new();

    [YamlMember(Alias = "active_profile")]
    public string ActiveProfile { get; set; } = string.Empty;

    [YamlMember(Alias = "vless")]
    public VlessConfig Vless { get; set; } = new();

    [YamlMember(Alias = "tun")]
    public TunSettings Tun { get; set; } = new();

    [YamlMember(Alias = "dns")]
    public DnsSettings Dns { get; set; } = new();

    [YamlMember(Alias = "singbox")]
    public SingBoxSettings SingBox { get; set; } = new();

    [YamlMember(Alias = "monitoring")]
    public MonitoringSettings Monitoring { get; set; } = new();

    [YamlMember(Alias = "custom_apps")]
    public List<string> CustomApps { get; set; } = new();

    // Entries copied from inactive categories into CustomApps for the
    // legacy scanner. They do not represent a second, independent choice.
    [YamlMember(Alias = "category_scanner_copies", DefaultValuesHandling = DefaultValuesHandling.OmitNull)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? CategoryScannerCopies { get; set; }

    // An older editor may have removed a category without clearing its marker.
    internal HashSet<string>? CurrentCategoryScannerCopies()
    {
        if (CategoryScannerCopies is not { Count: > 0 } copies) return null;
        var members = (CustomCategories ?? []).Where(c => !string.IsNullOrWhiteSpace(c?.Name))
            .SelectMany(c => c.Apps ?? []).Where(n => !string.IsNullOrWhiteSpace(n));
        return copies.Intersect(members, StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // Only while the desktop catalog is incomplete. A service may read a
    // different source, so the surviving rules must cross the YAML boundary.
    [YamlMember(Alias = "catalog_fallback", DefaultValuesHandling = DefaultValuesHandling.OmitNull)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CatalogGroupFallback>? CatalogFallback { get; set; }

    [YamlMember(Alias = "custom_group_apps")]
    public Dictionary<string, List<string>> CustomGroupApps { get; set; } = new();

    [YamlMember(Alias = "custom_categories")]
    public List<CustomCategory> CustomCategories { get; set; } = new();

    [YamlMember(Alias = "excluded_apps")]
    public List<string> ExcludedApps { get; set; } = new();

    [YamlMember(Alias = "update")]
    public UpdateSettings Update { get; set; } = new();

}

public sealed class CatalogGroupFallback
{
    public string Name { get; set; } = string.Empty;
    public List<string> Processes { get; set; } = [];
    public bool BlockOnVpnFail { get; set; }
}
