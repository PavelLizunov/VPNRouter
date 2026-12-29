using System.Text.Json;
using Serilog;
using VPNRouter.Core.Interfaces;
using VPNRouter.Core.Models;

namespace VPNRouter.Core.Services;

public partial class VpnEngine
{
    internal static string ResolveCustomConfigPath(AppSettings settings) =>
        ResolveCustomConfigFiles(settings).SourcePath;

    internal static (string SourcePath, string? AcceptedPath) ResolveCustomConfigFiles(
        AppSettings settings, bool preferAccepted = false)
    {
        if (settings.App.CustomConfigs is { Count: > 0 } entries)
        {
            var entry = string.IsNullOrEmpty(settings.App.ActiveCustomConfig) ? entries[0] :
                entries.FirstOrDefault(c => c.Name == settings.App.ActiveCustomConfig) ?? entries[0];
            var historicalCopy = entry.LegacyImport ? null : CustomConfigInjector.GetProgramDataPath(entry.Name);
            var source = CustomConfigInjector.GetRegisteredImportPath(entry);
            var named = ResolveImport(source, entry.ImportName, historicalCopy, preferAccepted);
            if (File.Exists(named.SourcePath)) return named;
        }

        var legacy = settings.App.CustomConfig ?? "";
        if (!string.IsNullOrWhiteSpace(legacy))
            return ResolveImport(legacy, name: null, historicalCopy: null, preferAccepted);

        // Older installations could use the conventional private file without a saved path.
        if (preferAccepted && settings.App.CustomConfigs is not { Count: > 0 })
        {
            var historical = string.IsNullOrEmpty(settings.App.ActiveCustomConfig)
                ? Path.Combine(AppPaths.ConfigDir, "custom.json")
                : CustomConfigInjector.GetProgramDataPath(settings.App.ActiveCustomConfig);
            var name = string.IsNullOrEmpty(settings.App.ActiveCustomConfig) ? null : settings.App.ActiveCustomConfig;
            var prior = ResolveImport(historical, name, historical, preferAccepted);
            if (File.Exists(prior.SourcePath)) return prior;
        }
        return (legacy, null);
    }

    private static (string SourcePath, string AcceptedPath) ResolveImport(
        string registeredPath, string? name, string? historicalCopy, bool preferAccepted)
    {
        var accepted = CustomConfigInjector.GetAcceptedImportPath(registeredPath, name);
        var source = Environment.ExpandEnvironmentVariables(registeredPath);
        if (preferAccepted && File.Exists(accepted)) return (accepted, accepted);
        if (preferAccepted && File.Exists(historicalCopy)) return (historicalCopy!, accepted);
        if (File.Exists(source)) return (source, accepted);
        if (File.Exists(accepted)) return (accepted, accepted);
        if (File.Exists(historicalCopy)) return (historicalCopy!, accepted);
        return (source, accepted);
    }

    internal static string ComputeTunFingerprint(Models.TunSettings tun) =>
        ComputeTunFingerprint(tun, superStrictMode: false);

    internal static string ComputeTunFingerprint(Models.TunSettings tun, bool superStrictMode)
    {
        var excludes = superStrictMode
            ? new List<string>(SuperStrictPolicy.LoopbackOnlyRouteExcludeAddress)
            : tun.GetEffectiveRouteExcludeAddress();
        var excludeKey = string.Join(",",
            excludes
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToLowerInvariant())
                .OrderBy(s => s, StringComparer.Ordinal));

        var baseFingerprint = string.Join("|",
            (tun.InterfaceName ?? "").Trim().ToLowerInvariant(),
            (tun.Ipv4Address ?? "").Trim().ToLowerInvariant(),
            tun.Ipv6Enabled ? "1" : "0",
            tun.Mtu.ToString(System.Globalization.CultureInfo.InvariantCulture),
            tun.AutoRoute ? "1" : "0",
            tun.StrictRoute ? "1" : "0",
            excludeKey);

        return superStrictMode ? baseFingerprint + "|ss1" : baseFingerprint;
    }

    private static void RetainManualGuard(ProfileCollection collection, AppSettings settings)
    {
        if (collection.GuardedManualNames != null || !string.IsNullOrWhiteSpace(settings.ActiveProfile) ||
            !settings.App.RoutingAppsIncludeInitialized || settings.App.RoutingAppsInclude is not { Count: > 0 } ||
            settings.CustomApps is not { Count: > 0 }) return;

        var copies = settings.CurrentCategoryScannerCopies();
        var manual = settings.CustomApps.Where(n => !string.IsNullOrWhiteSpace(n) && copies?.Contains(n) != true)
            .Select(StripExeSuffix).ToHashSet(StringComparer.OrdinalIgnoreCase);
        manual.IntersectWith(ConfigGenerator.NormalizeAppProcesses(settings.App.RoutingAppsInclude).Select(StripExeSuffix));
        collection.GuardedManualNames = manual;
    }

    private static void CompleteSelectedProfiles(
        ProfileCollection collection, AppSettings settings, ProfileManager? manager)
    {
        IEnumerable<Profile> defaults;
        if (settings.CatalogFallback is { } fallback)
        {
            if (fallback.Count == 0) return;
            // A named group with no built-ins can still receive its saved
            // additions in MergeUserCustomization below.
            defaults = fallback.Where(g => !string.IsNullOrWhiteSpace(g?.Name) && g.Processes != null)
                .Select(g => new Profile
                {
                    Name = g.Name,
                    BlockOnVpnFail = g.BlockOnVpnFail,
                    Processes = g.Processes.Where(n => !string.IsNullOrWhiteSpace(n))
                        .Select(n => new ProcessRule { Name = n, IncludeChildren = false }).ToList()
                });
        }
        else if (settings.App.RoutingAppsIncludeInitialized && manager != null)
        {
            if (manager.LoadedDesktopCatalog)
            {
                if (collection.Profiles.Any(p => p.BlockOnVpnFail)) RetainManualGuard(collection, settings);
                return;
            }
            var bundled = manager.ReadDesktopFallback();
            if (bundled.Count == 0) return;
            defaults = bundled;
        }
        else return;

        // A protected group can own an individually selected app even
        // when the group itself is off. Loading it does not activate it.
        var active = (settings.ActiveProfile ?? "").Split(',',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var selected = settings.App.RoutingAppsIncludeInitialized
            ? (settings.App.RoutingAppsInclude ?? []).Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(StripExeSuffix).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        var recoverDiscovery = settings.CatalogFallback != null &&
            string.Equals(settings.App.RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<Profile>? packaged = null;
        var sourceCount = collection.Profiles.Count;
        foreach (var group in defaults)
        {
            var index = collection.Profiles.FindIndex(p =>
                string.Equals(p.Name, group.Name, StringComparison.OrdinalIgnoreCase));
            var profile = index < 0 ? null : collection.Profiles[index];
            // Clearing the last group used to reselect every desktop group
            // on restart. Keep the preferred source's policy for shared
            // names, excluding groups appended during this recovery.
            if (index < sourceCount && profile?.BlockOnVpnFail == true)
                RetainManualGuard(collection, settings);
            if (!group.BlockOnVpnFail && profile?.BlockOnVpnFail != true &&
                !active.Contains(group.Name, StringComparer.OrdinalIgnoreCase))
                continue;
            if (profile == null)
            {
                // Only a missing group inherits the fallback policy. An
                // existing source may deliberately disable blocking.
                profile = new Profile { Name = group.Name, BlockOnVpnFail = group.BlockOnVpnFail };
                collection.Profiles.Add(profile);
            }
            var present = profile.Processes.Select(r => StripExeSuffix(r.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in group.Processes)
            {
                var key = StripExeSuffix(rule.Name);
                if (selected != null && !selected.Contains(key)) continue;
                if (!present.Add(key)) continue;
                // Recovery settings carry names only. If a preferred source
                // lacks this rule, reuse discovery from the exact packaged
                // entry when available. Never load a second copy otherwise.
                ProcessRule? original = null;
                if (recoverDiscovery && manager != null)
                {
                    packaged ??= manager.ReadDesktopFallback();
                    original = packaged.FirstOrDefault(p => p.Name == group.Name)
                        ?.Processes.Find(r => r.Name == rule.Name);
                }
                profile.Processes.Add(original ?? rule);
            }
        }
    }

    internal static void MergeUserCustomization(
        ProfileCollection collection,
        AppSettings settings,
        ProfileManager? manager = null)
    {
        CompleteSelectedProfiles(collection, settings, manager);

        if (settings.CustomGroupApps?.Count > 0)
        {
            foreach (var (groupName, extras) in settings.CustomGroupApps)
            {
                var profile = collection.Profiles.FirstOrDefault(p =>
                    p.Name.Equals(groupName, StringComparison.OrdinalIgnoreCase));
                if (profile == null) continue;
                foreach (var app in extras ?? new())
                {
                    if (string.IsNullOrWhiteSpace(app)) continue;
                    var name = app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app : app + ".exe";
                    if (profile.Processes.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    profile.Processes.Add(new ProcessRule
                    {
                        Name = name, IncludeChildren = true, ScanPatterns = new[] { name }
                    });
                }
            }
        }

        if (settings.CustomCategories?.Count > 0)
        {
            foreach (var cat in settings.CustomCategories)
            {
                if (string.IsNullOrWhiteSpace(cat.Name)) continue;
                if (collection.Profiles.Any(p => p.Name.Equals(cat.Name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var profile = new Profile
                {
                    Name = cat.Name,
                    Description = "User category",
                    DnsMode = "vpn_only",
                    BlockOnVpnFail = false,
                    Processes = new List<ProcessRule>()
                };
                foreach (var app in cat.Apps ?? new())
                {
                    if (string.IsNullOrWhiteSpace(app)) continue;
                    var name = app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app : app + ".exe";
                    profile.Processes.Add(new ProcessRule
                    {
                        Name = name, IncludeChildren = true, ScanPatterns = new[] { name }
                    });
                }
                collection.Profiles.Add(profile);
            }
        }
    }

    internal static void ApplyProcessSelection(
        Profile profile, ProfileCollection collection, AppSettings settings, bool isCustomConfig)
    {
        var app = settings.App;
        var mode = SuperStrictPolicy.EffectiveRoutingMode(settings);
        if (!mode.Equals("split", StringComparison.OrdinalIgnoreCase))
        {
            // Full routing ignores both app lists. If the last group was
            // cleared, keep the disconnect policy for individual choices
            // without reactivating every group at the next launch.
            if (mode.Equals("full", StringComparison.OrdinalIgnoreCase) &&
                !SuperStrictPolicy.IsEnabled(settings) && string.IsNullOrWhiteSpace(settings.ActiveProfile) &&
                app.RoutingAppsIncludeInitialized && app.RoutingAppsInclude is { Count: > 0 } &&
                RestoreIndividualGuard(profile, collection, app))
                return;
            RemoveExcludedApps(profile, settings.ExcludedApps);
            return;
        }

        // In bypass mode the direct list alone controls routing. The guard
        // still needs protected individuals, except for direct applications.
        var bypass = string.Equals(app.RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase);
        var selected = ConfigGenerator.NormalizeAppProcesses(app.RoutingAppsInclude);
        if (bypass)
        {
            // A direct parent can still have children and pattern matches on
            // the VPN. Keep its discovery rule and filter the final scan.
            var direct = ConfigGenerator.ResolveEffectiveAppProcesses([], settings);
            if (!isCustomConfig && OperatingSystem.IsMacOS())
                direct = ConfigGenerator.ExpandMacHelperNames(direct);
            profile.DirectProcessNames = direct.ToHashSet(StringComparer.Ordinal);
        }
        var explicitList = app.RoutingAppsIncludeInitialized || selected.Count > 0;
        if (!explicitList && settings.CatalogFallback == null)
        {
            RemoveExcludedApps(profile, settings.ExcludedApps);
            return;
        }

        // Match the editor's spelling after merging all sources. A single
        // process may be listed by several groups and by a custom entry.
        var preferred = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Prefer(IEnumerable<string>? names)
        {
            foreach (var name in names ?? [])
                if (!string.IsNullOrWhiteSpace(name)) preferred.TryAdd(StripExeSuffix(name), name);
        }
        if (explicitList)
        {
            // A stale legacy exclusion cannot cancel a later explicit choice.
            Prefer(selected);
            IEnumerable<string> omitted = settings.ExcludedApps ?? [];
            if (!bypass) omitted = omitted.Concat(profile.Processes.Select(r => r.Name));
            RemoveExcludedApps(profile, omitted.Where(n => !string.IsNullOrWhiteSpace(n) &&
                !preferred.ContainsKey(StripExeSuffix(n))).ToList());
        }
        else
        {
            RemoveExcludedApps(profile, settings.ExcludedApps);
            var active = (settings.ActiveProfile ?? "").Split(',',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            foreach (var group in settings.CatalogFallback!)
            {
                if (string.IsNullOrWhiteSpace(group?.Name) || !active.Contains(group.Name, StringComparer.OrdinalIgnoreCase))
                    continue;
                Prefer(group.Processes);
                Prefer(settings.CustomGroupApps?.GetValueOrDefault(group.Name));
            }
            Prefer(settings.CustomApps);
            foreach (var category in settings.CustomCategories ?? [])
                if (category.Enabled) Prefer(category.Apps);
        }

        if (bypass && preferred.Count != 0)
            RestoreBypassDiscovery(profile, collection, preferred);
        // Policy ownership ignores case. A direct route does not. Keep
        // both spellings available even before the app starts running.
        var exact = bypass && explicitList ? new HashSet<string>(StringComparer.Ordinal) : null;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in profile.Processes)
        {
            var key = StripExeSuffix(rule.Name);
            names.Add(key);
            exact?.Add(ProcessScanner.PlatformName(rule.Name));
            if (!bypass && preferred.TryGetValue(key, out var spelling)) rule.Name = spelling;
        }
        // A single selection must not import its inactive group's siblings.
        if (explicitList)
            foreach (var (key, name) in preferred)
            {
                if (profile.ExcludedProcessNames?.Contains(key) == true) continue;
                if (exact != null)
                {
                    var process = ProcessScanner.PlatformName(name);
                    if (profile.DirectProcessNames!.Contains(process) || !exact.Add(process)) continue;
                }
                else if (names.Contains(key)) continue;
                names.Add(key);
                profile.Processes.Add(new ProcessRule { Name = name, IncludeChildren = false });
            }

        if (profile.BlockOnVpnFail || names.Count == 0) return;
        profile.BlockOnVpnFail = collection.GuardedManualNames?.Overlaps(names) == true ||
            collection.Profiles.Any(group => group.BlockOnVpnFail &&
                group.Processes.Any(rule => names.Contains(StripExeSuffix(rule.Name))));
    }

    private static bool RestoreIndividualGuard(Profile profile, ProfileCollection collection, AppConfig app)
    {
        var guarded = collection.Profiles.Where(group => group.BlockOnVpnFail)
            .SelectMany(group => group.Processes).Select(rule => StripExeSuffix(rule.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (collection.GuardedManualNames != null) guarded.UnionWith(collection.GuardedManualNames);
        // FullTunnel initially has only manual entries. Preserve their
        // child discovery. For a built-in, take only the selected name.
        var manual = profile.Processes.ToLookup(rule => StripExeSuffix(rule.Name), StringComparer.OrdinalIgnoreCase);
        var selected = new List<ProcessRule>();
        foreach (var name in ConfigGenerator.NormalizeAppProcesses(app.RoutingAppsInclude))
        {
            var key = StripExeSuffix(name);
            if (!guarded.Remove(key)) continue;
            selected.Add(manual[key].FirstOrDefault() ?? new ProcessRule { Name = name, IncludeChildren = false });
        }
        if (selected.Count == 0) return false;
        profile.Processes = selected;
        profile.BlockOnVpnFail = true;
        return true;
    }

    private static void RestoreBypassDiscovery(
        Profile profile, ProfileCollection collection, Dictionary<string, string> selected)
    {
        // Only the chosen rule from an inactive group contributes. Its
        // children and pattern matches can use the VPN even if the parent
        // goes direct. A bare custom entry cannot replace that discovery.
        var active = profile.Processes.ToHashSet();
        var missing = new List<ProcessRule>();
        foreach (var group in collection.Profiles)
        foreach (var rule in group.Processes)
        {
            if (active.Contains(rule)) continue;
            var key = StripExeSuffix(rule.Name);
            if (!selected.ContainsKey(key) || profile.ExcludedProcessNames?.Contains(key) == true)
                continue;
            if (!rule.IncludeChildren && rule.ScanPatterns.Length == 0 &&
                profile.DirectProcessNames!.Contains(ProcessScanner.PlatformName(rule.Name))) continue;
            missing.Add(rule);
        }
        // A single active profile can itself be part of the collection.
        profile.Processes.AddRange(missing);
    }

    internal static void RemoveExcludedApps(Profile? profile, IReadOnlyList<string>? excludedApps)
    {
        if (profile == null) return;
        if (excludedApps == null || excludedApps.Count == 0) return;

        var excludeSet = profile.ExcludedProcessNames ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in excludedApps)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            excludeSet.Add(StripExeSuffix(raw));
        }
        if (excludeSet.Count == 0) return;

        profile.ExcludedProcessNames = excludeSet;
        profile.Processes.RemoveAll(p =>
            p != null && !string.IsNullOrEmpty(p.Name)
            && excludeSet.Contains(StripExeSuffix(p.Name)));
    }

    internal static string StripExeSuffix(string name)
    {
        name = name.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name;
    }

    internal static List<IProfileSource> BuildProfileSources(AppSettings settings, string? dataDir = null)
    {
        var sources = new List<IProfileSource>();
        int priority = 10;

        foreach (var src in settings.ProfileSources)
        {
            switch (src.Type?.ToLowerInvariant())
            {
                case "github" when !string.IsNullOrEmpty(src.Url):
                    sources.Add(new GitHubProfileSource(src.Url, priority));
                    break;
                case "local" when !string.IsNullOrEmpty(src.Path):
                    sources.Add(new LocalProfileSource(src.Path, priority + 10));
                    break;
            }
            priority += 10;
        }

        var appDir = AppContext.BaseDirectory;
        var platformDefaultName = ProfileManager.DesktopFileName;

        var platformBundled = Path.Combine(appDir, "profiles", platformDefaultName);
        if (File.Exists(platformBundled))
            sources.Add(new LocalProfileSource(platformBundled, 80));

        // Linux must agree with the headless catalog; other platforms retain their existing order.
        var defaultJson = Path.Combine(appDir, "profiles", "default.json");
        if (File.Exists(defaultJson))
            sources.Add(new LocalProfileSource(defaultJson, OperatingSystem.IsLinux() ? 82 : 78));

        var profilesDir = dataDir == null ? AppPaths.ProfilesDir : Path.Combine(dataDir, "profiles");
        var platformProfiles = Path.Combine(profilesDir, platformDefaultName);
        if (File.Exists(platformProfiles))
            sources.Add(new LocalProfileSource(platformProfiles, 85));
        var userDefault = Path.Combine(profilesDir, "default.json");
        if (File.Exists(userDefault) && !userDefault.Equals(platformProfiles, StringComparison.Ordinal))
            sources.Add(new LocalProfileSource(userDefault, OperatingSystem.IsLinux() ? 87 : 83));

        sources.Add(new BuiltInProfileSource());
        return sources;
    }

    internal static List<IProfileSource> BuildBundledOnlyProfileSources()
    {
        var sources = new List<IProfileSource>();
        var appDir = AppContext.BaseDirectory;
        var platformDefaultName = ProfileManager.DesktopFileName;

        var platformBundled = Path.Combine(appDir, "profiles", platformDefaultName);
        if (File.Exists(platformBundled))
            sources.Add(new LocalProfileSource(platformBundled, 80));
        // Linux must agree with the headless catalog; other platforms retain their existing order.
        var defaultJson = Path.Combine(appDir, "profiles", "default.json");
        if (File.Exists(defaultJson))
            sources.Add(new LocalProfileSource(defaultJson, OperatingSystem.IsLinux() ? 82 : 78));
        sources.Add(new BuiltInProfileSource());
        return sources;
    }

    private static readonly string[] ExpectedV222Groups =
    {
        "Discord_Privacy", "Messengers", "AI_Tools", "Browsers",
        "Work_Suite", "Streaming", "Gaming", "Privacy_Shell"
    };

    internal static void QuarantineStaleUserCatalogue(ILogger? logger)
    {
        try
        {
            var userPath = Path.Combine(AppPaths.ProfilesDir, "default.json");
            if (!File.Exists(userPath)) return;

            bool shouldQuarantine = false;
            string reason = "";

            try
            {
                var json = File.ReadAllText(userPath);
                var collection = JsonSerializer.Deserialize(
                    json, Json.AppJsonContext.Default.ProfileCollection);
                if (collection == null || collection.Profiles == null || collection.Profiles.Count == 0)
                {
                    shouldQuarantine = true;
                    reason = "empty or unparseable";
                }
                else
                {
                    var present = new HashSet<string>(
                        collection.Profiles.Select(p => p.Name),
                        StringComparer.OrdinalIgnoreCase);
                    var missing = ExpectedV222Groups.Count(g => !present.Contains(g));
                    if (missing >= 3)
                    {
                        shouldQuarantine = true;
                        reason = $"{missing} of {ExpectedV222Groups.Length} standard groups missing";
                    }
                }
            }
            catch (Exception ex)
            {
                shouldQuarantine = true;
                reason = $"parse error: {ex.Message}";
            }

            if (!shouldQuarantine) return;

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var backup = $"{userPath}.migrated-{stamp}";
            File.Move(userPath, backup);
            logger?.Warning(
                "[VpnEngine] Quarantined stale user catalogue {Path} ({Reason}) → {Backup}. Using bundled defaults.",
                userPath, reason, backup);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[VpnEngine] Could not quarantine stale user catalogue");
        }
    }
}
