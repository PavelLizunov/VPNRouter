using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace VPNRouter.Core.Models;

public class CustomConfigEntry
{
    [YamlMember(Alias = "name")]
    public string Name { get; set; } = string.Empty;

    [YamlMember(Alias = "path")]
    public string Path { get; set; } = string.Empty;

    // A display name added to a legacy path must not re-key its accepted copy.
    [YamlMember(Alias = "legacy_import", DefaultValuesHandling = DefaultValuesHandling.OmitDefaults)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LegacyImport { get; set; }

    [YamlIgnore, JsonIgnore]
    internal string? ImportName => LegacyImport ? null : Name;
}
