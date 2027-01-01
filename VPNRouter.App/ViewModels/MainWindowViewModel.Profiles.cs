#nullable enable
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.App.ViewModels;

public partial class MainWindowViewModel
{
    private bool _profileCatalogComplete;

    private void LoadApps()
    {
        LoadAppGroups(ResolveBundledProfilePath(ProfileManager.DesktopFileName, fallbackToDefault: true),
            OperatingSystem.IsWindows() ? ResolveBundledProfilePath("bypass-windows.json", fallbackToDefault: false) : null);
    }

    internal void LoadAppGroups(string? profilePath, string? bypassProfilePath)
    {
        UnwireAllAppGroups();
        AppGroups.Clear();
        BypassAppGroups.Clear();

        var activeProfileStr = _settings.ActiveProfile ?? "";
        var isFirstLaunch = string.IsNullOrWhiteSpace(activeProfileStr) &&
            !_settings.App.RoutingAppsIncludeInitialized && _settings.App.RoutingAppsInclude is not { Count: > 0 };

        var activeProfiles = activeProfileStr
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        var excludedSet = new HashSet<string>(
            (_settings.ExcludedApps ?? new()).Select(s => StripExe(s ?? string.Empty)),
            StringComparer.OrdinalIgnoreCase);

        _settings.App.RoutingAppsInclude ??= new List<string>();
        _settings.App.RoutingAppsExclude ??= new List<string>();
        AppsListEditorMode = string.Equals(
            _settings.App.RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase)
            ? "exclude"
            : "include";

        var profiles = LoadProfileCollection(profilePath, out _profileCatalogComplete, includeGroupAdditions: true);
        // The engine may prefer another local or remote source. While
        // migration is pending, keep the known built-in names by group so
        // later group edits and exclusions still govern the scanner.
        _settings.CatalogFallback = _profileCatalogComplete ? null : profiles.Select(p => new CatalogGroupFallback
        {
            Name = p.Name,
            Processes = p.Processes.Select(rule => rule.Name).ToList(),
            BlockOnVpnFail = p.BlockOnVpnFail
        }).ToList();

        // A missing or unreadable catalog is not an explicit empty selection.
        if (!_settings.App.RoutingAppsIncludeInitialized &&
            (_profileCatalogComplete || _settings.App.RoutingAppsInclude.Count > 0))
        {
            if (_settings.App.RoutingAppsInclude.Count == 0)
            {
                var legacy = ComputeLegacyEffectiveIncludeNames(profiles, activeProfiles, excludedSet, isFirstLaunch);
                _settings.App.RoutingAppsInclude.AddRange(legacy);
                if (legacy.Count > 0)
                    _logger.Information(
                        "[VM] AM-3: seeded RoutingAppsInclude with {Count} entries " +
                        "from legacy profile/custom state on first load", legacy.Count);
            }
            _settings.App.RoutingAppsIncludeInitialized = true;
        }
        // The editor can show known custom choices while the runtime still
        // resolves the missing profile. A partial explicit list would override it.
        _pendingInclude = _settings.App.RoutingAppsIncludeInitialized ? null
            : ComputeLegacyEffectiveIncludeNames(profiles, activeProfiles, excludedSet, isFirstLaunch);
        _addedDuringRecovery = null;

        try
        {
            foreach (var profile in profiles)
            {
                var isActive = isFirstLaunch || activeProfiles.Any(p =>
                    p.Equals(profile.Name, StringComparison.OrdinalIgnoreCase));

                var includeGroup = new AppGroupViewModel(profile.Name, profile.Description, isActive);

                foreach (var proc in profile.Processes)
                {
                    var name = StripExe(proc.Name);
                    var appChecked = isActive && !excludedSet.Contains(name);
                    includeGroup.Apps.Add(CreateIncludeAppItem(name, appChecked));
                }

                if (_settings.CustomGroupApps != null
                    && _settings.CustomGroupApps.TryGetValue(profile.Name, out var extras))
                {
                    foreach (var extra in extras)
                    {
                        if (string.IsNullOrWhiteSpace(extra)) continue;
                        var extraName = StripExe(extra);
                        if (includeGroup.Apps.Any(a => a.ProcessName.Equals(extraName, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        var appChecked = isActive && !excludedSet.Contains(extraName);
                        includeGroup.Apps.Add(CreateIncludeAppItem(extraName, appChecked, isCustom: true));
                    }
                }

                AppGroups.Add(includeGroup);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to load profiles");
        }

        foreach (var profile in LoadProfileCollection(bypassProfilePath, out _))
        {
            var excludeGroup = new AppGroupViewModel(profile.Name, profile.Description, false);
            foreach (var proc in profile.Processes)
                excludeGroup.Apps.Add(CreateExcludeAppItem(StripExe(proc.Name), false));
            BypassAppGroups.Add(excludeGroup);
        }

        var configuredProcesses = _settings.App.RoutingAppsInclude.Concat(_settings.App.RoutingAppsExclude)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string CustomRowName(string stored)
        {
            var normalized = StripExe(stored);
            return configuredProcesses.TryGetValue(stored, out var exact) && !configuredProcesses.Contains(normalized)
                ? exact : normalized;
        }

        var customApps = _settings.CustomApps ?? new();
        var scannerCopies = _settings.CurrentCategoryScannerCopies();
        var customGroup = new AppGroupViewModel("Custom Apps", "Your custom applications", true) { IsCustomGroup = true, IsExpanded = true };
        var bypassCustomGroup = new AppGroupViewModel("Custom Apps", "Your custom applications", false) { IsCustomGroup = true, IsExpanded = true };
        foreach (var app in customApps)
        {
            if (!string.IsNullOrEmpty(app))
            {
                var name = CustomRowName(app);
                if (scannerCopies?.Contains(app) == true)
                {
                    (_addedDuringRecovery ??= new(StringComparer.OrdinalIgnoreCase)).Add(name);
                    continue;
                }
                customGroup.Apps.Add(CreateIncludeAppItem(name, true, isCustom: true));
                bypassCustomGroup.Apps.Add(CreateExcludeAppItem(name, false, isCustom: true));
            }
        }
        AppGroups.Add(customGroup);
        BypassAppGroups.Add(bypassCustomGroup);

        foreach (var cat in _settings.CustomCategories ?? new())
        {
            if (string.IsNullOrWhiteSpace(cat.Name)) continue;
            var group = new AppGroupViewModel(cat.Name, "", cat.Enabled) { IsCustomCategory = true };
            var bypassGroup = new AppGroupViewModel(cat.Name, "", false) { IsCustomCategory = true };
            foreach (var app in cat.Apps ?? new())
            {
                if (string.IsNullOrWhiteSpace(app)) continue;
                var name = CustomRowName(app);
                group.Apps.Add(CreateIncludeAppItem(name, cat.Enabled, isCustom: true));
                bypassGroup.Apps.Add(CreateExcludeAppItem(name, false, isCustom: true));
            }
            AppGroups.Add(group);
            BypassAppGroups.Add(bypassGroup);
        }

        // First use checks all available groups. The simple preset only
        // covers a subset, so it cannot stand in for these visible choices.
        if (isFirstLaunch && !_profileCatalogComplete && HasDefaultAppGroups)
            _settings.ActiveProfile = CheckedProfileNames();

        ShowUnlistedIncludes();
        var listedExclusions = BypassAppGroups.SelectMany(group => group.Apps)
            .Select(app => app.ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in _settings.App.RoutingAppsExclude)
            if (!string.IsNullOrWhiteSpace(name) && listedExclusions.Add(name))
                bypassCustomGroup.Apps.Add(CreateExcludeAppItem(name, false, savedExclusionOnly: true));

        SelectedAppGroup = AppGroups.FirstOrDefault(g => g.Name == SelectedAppGroup?.Name) ?? AppGroups.FirstOrDefault();
        SelectedBypassAppGroup = BypassAppGroups.FirstOrDefault(g => g.Name == SelectedBypassAppGroup?.Name) ?? BypassAppGroups.FirstOrDefault();
        _appsLoaded = true;
        WireAppChangeTracking();
    }

    private void ShowUnlistedIncludes()
    {
        // A missing catalog can hide the only built-in row for a saved route.
        // Keep those choices editable without turning them into custom apps.
        if (_profileCatalogComplete || !_settings.App.RoutingAppsIncludeInitialized ||
            _settings.App.RoutingAppsInclude is not { Count: > 0 } saved ||
            AppGroups.FirstOrDefault(g => g.IsCustomGroup) is not { } target) return;

        var listed = AppGroups.SelectMany(g => g.Apps).Select(a => a.ProcessName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in saved)
            if (!string.IsNullOrWhiteSpace(name) && listed.Add(name))
                target.Apps.Add(CreateIncludeAppItem(name, true));
    }

    internal static string? ResolveBundledProfilePath(string profileFile, bool fallbackToDefault)
    {
        var appPath = Path.Combine(AppContext.BaseDirectory, "profiles", profileFile);
        if (File.Exists(appPath)) return appPath;

        var userPath = Path.Combine(AppPaths.ProfilesDir, profileFile);
        if (File.Exists(userPath)) return userPath;

        if (!fallbackToDefault) return null;
        var fallback = Path.Combine(AppPaths.ProfilesDir, "default.json");
        return File.Exists(fallback) ? fallback : null;
    }

    private IReadOnlyList<Profile> LoadProfileCollection(
        string? profilePath, out bool complete, bool includeGroupAdditions = false)
    {
        complete = false;
        if (profilePath == null) return [];
        try
        {
            var json = File.ReadAllText(profilePath);
            var profiles = JsonSerializer.Deserialize<ProfileCollection>(json, ProfileManager.SafeJsonOptions)?.Profiles;
            if (profiles is not { Count: > 0 }) return [];

            // Only a complete catalog can seed the explicit list. Keep valid
            // rows for editing and for ownership checks when deleting a copy.
            complete = ProfileManager.NormalizeProcessRules(profiles);
            if (!complete)
            {
                // A named group can still own editable user entries. Do not
                // copy them into the catalog or the independent bypass list.
                profiles.RemoveAll(p => p.Processes.Count == 0 &&
                    !(includeGroupAdditions && _settings.CustomGroupApps?.GetValueOrDefault(p.Name)
                        ?.Exists(name => !string.IsNullOrWhiteSpace(name)) == true));
                _logger.Warning("Incomplete application profile catalog at {Path}", profilePath);
            }
            return profiles;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to load profiles from {Path}", profilePath);
            return [];
        }
    }

    private AppItemViewModel CreateBridgedAppItem(
        string processName, bool legacyChecked, bool isCustom = false)
    {
        var item = new AppItemViewModel(processName, legacyChecked, isCustom);
        item.ReadMode = IsAppCheckedInCurrentMode;
        item.WriteMode = SetAppCheckedInCurrentMode;
        return item;
    }

    private AppItemViewModel CreateIncludeAppItem(
        string processName, bool legacyChecked, bool isCustom = false)
    {
        var item = new AppItemViewModel(processName, legacyChecked, isCustom);
        item.ReadMode = IsAppCheckedInIncludeList;
        item.WriteMode = SetAppCheckedInIncludeList;
        return item;
    }

    private AppItemViewModel CreateExcludeAppItem(
        string processName, bool legacyChecked, bool isCustom = false, bool savedExclusionOnly = false)
    {
        var item = new AppItemViewModel(processName, legacyChecked, isCustom || savedExclusionOnly)
        {
            IsSavedExclusionOnly = savedExclusionOnly,
        };
        item.ReadMode = IsAppCheckedInExcludeList;
        item.WriteMode = SetAppCheckedInExcludeList;
        return item;
    }

    private List<string> ComputeLegacyEffectiveIncludeNames(
        IReadOnlyList<Profile> profiles, string[] activeProfiles, HashSet<string> excludedSet, bool isFirstLaunch)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (excludedSet.Contains(name)) return;
            if (seen.Add(name))
                result.Add(name);
        }

        try
        {
            foreach (var profile in profiles)
            {
                var isActive = isFirstLaunch || activeProfiles.Any(p =>
                    p.Equals(profile.Name, StringComparison.OrdinalIgnoreCase));
                if (!isActive) continue;
                foreach (var proc in profile.Processes)
                    TryAdd(StripExe(proc.Name));

                if (_settings.CustomGroupApps != null
                    && _settings.CustomGroupApps.TryGetValue(profile.Name, out var extras))
                {
                    foreach (var extra in extras)
                        TryAdd(StripExe(extra ?? string.Empty));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[VM] AM-3 legacy seed: failed to read profiles");
        }

        foreach (var a in _settings.CustomApps ?? new())
            TryAdd(StripExe(a ?? string.Empty));

        foreach (var cat in _settings.CustomCategories ?? new())
        {
            if (!cat.Enabled) continue;
            foreach (var a in cat.Apps ?? new())
                TryAdd(StripExe(a ?? string.Empty));
        }

        return result;
    }

    private bool _appChangeTrackingWired;

    private void WireAppChangeTracking()
    {
        if (!_appChangeTrackingWired)
        {
            AppGroups.CollectionChanged += OnAppGroupsCollectionChanged;
            BypassAppGroups.CollectionChanged += OnAppGroupsCollectionChanged;
            _appChangeTrackingWired = true;
        }

        foreach (var group in AllAppGroups())
        {
            group.BeginBatchUpdate = BeginBatchUpdate;
            group.PropertyChanged -= OnAppGroupPropertyChanged;
            group.PropertyChanged += OnAppGroupPropertyChanged;
            group.Apps.CollectionChanged -= OnAppsCollectionChanged;
            group.Apps.CollectionChanged += OnAppsCollectionChanged;
            foreach (var app in group.Apps)
            {
                app.PropertyChanged -= OnAppItemPropertyChanged;
                app.PropertyChanged += OnAppItemPropertyChanged;
            }
        }
    }

    private IEnumerable<AppGroupViewModel> AllAppGroups() => AppGroups.Concat(BypassAppGroups);

    private void OnAppGroupsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_isLoadingUI) return;
        if (e.NewItems != null)
            foreach (AppGroupViewModel g in e.NewItems)
            {
                g.BeginBatchUpdate = BeginBatchUpdate;
                g.PropertyChanged -= OnAppGroupPropertyChanged;
                g.PropertyChanged += OnAppGroupPropertyChanged;
                g.Apps.CollectionChanged -= OnAppsCollectionChanged;
                g.Apps.CollectionChanged += OnAppsCollectionChanged;
                foreach (var a in g.Apps)
                {
                    a.PropertyChanged -= OnAppItemPropertyChanged;
                    a.PropertyChanged += OnAppItemPropertyChanged;
                }
            }
        MarkRoutingSettingsChanged();
    }

    private void OnAppGroupPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_isLoadingUI || IsBatchUpdating) return;
        if (e.PropertyName == nameof(AppGroupViewModel.IsChecked))
        {
            if (sender is AppGroupViewModel { IsCustomGroup: false } group && AppGroups.Contains(group))
                UpdateRecoveryProfile(group.Name, group.IsChecked);
            MarkRoutingSettingsChanged();
            try { SaveSettings(); }
            catch (Exception ex) { _logger.Warning(ex, "[VM] Auto-save on AppGroup change failed"); }
        }
    }

    private void UpdateRecoveryProfile(string name, bool enabled)
    {
        // A partial catalog cannot replace the whole saved profile. Only
        // change the group the user edited, keeping unreadable ones.
        if (_profileCatalogComplete) return;
        var active = (_settings.ActiveProfile ?? "").Split(',',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!enabled)
        {
            var removed = active.RemoveAll(entry => entry.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (removed > 0 && active.Count == 0 && PendingInclude is { } remaining)
            {
                // There is no unresolved active group left. Keep any
                // individual choices, including an intentional empty list.
                _settings.App.RoutingAppsInclude = remaining;
                _settings.App.RoutingAppsIncludeInitialized = true;
                _pendingInclude = null;
            }
        }
        else if (!active.Contains(name, StringComparer.OrdinalIgnoreCase))
            active.Add(name);
        _settings.ActiveProfile = string.Join(",", active);
    }

    private void UnwireAllAppGroups()
    {
        foreach (var group in AllAppGroups())
        {
            group.PropertyChanged -= OnAppGroupPropertyChanged;
            group.Apps.CollectionChanged -= OnAppsCollectionChanged;
            foreach (var app in group.Apps)
                app.PropertyChanged -= OnAppItemPropertyChanged;
        }
    }

    private void OnAppsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_isLoadingUI) return;
        if (e.NewItems != null)
            foreach (AppItemViewModel a in e.NewItems)
            {
                a.PropertyChanged -= OnAppItemPropertyChanged;
                a.PropertyChanged += OnAppItemPropertyChanged;
            }
        MarkRoutingSettingsChanged();
    }

    private void OnAppItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_isLoadingUI || IsBatchUpdating) return;
        if (e.PropertyName == nameof(AppItemViewModel.IsChecked))
        {
            MarkRoutingSettingsChanged();
            if (sender is AppItemViewModel item && item.WriteMode != null) return;

            try { SaveSettings(); }
            catch (Exception ex) { _logger.Warning(ex, "[VM] Auto-save on AppItem change failed"); }
        }
    }

    private static string StripExe(string name)
    {
        name = name.Trim();
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
        {
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name[..^4];
        }
        return name;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCategoryCommand))]
    private string _newCategoryName = string.Empty;

    private enum CategoryIssue { None, Invalid, Duplicate, SaveFailed, ReadOnly }
    private CategoryIssue _categoryIssue;
    public string L_CategoryIssue => _categoryIssue switch
    {
        CategoryIssue.Invalid => Strings.CategoryBadCharacters,
        CategoryIssue.Duplicate => Strings.CategoryAlreadyExists,
        CategoryIssue.ReadOnly => Strings.CategoryReadOnly,
        CategoryIssue.SaveFailed => Strings.CategoryWriteFailed,
        _ => string.Empty,
    };

    private void ShowCategoryIssue(CategoryIssue issue)
    {
        _categoryIssue = issue;
        OnPropertyChanged(nameof(L_CategoryIssue));
    }

    partial void OnNewCategoryNameChanged(string value) => ShowCategoryIssue(CategoryIssue.None);

    private bool CanAddCategory() => !string.IsNullOrWhiteSpace(NewCategoryName);

    private bool CategoryExists(string name) =>
        AllAppGroups().Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Core.Localization.Strings.GroupDisplayName(g.Name, true), name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Core.Localization.Strings.GroupDisplayName(g.Name, false), name, StringComparison.OrdinalIgnoreCase)) ||
        _settings.CustomCategories.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    [RelayCommand(CanExecute = nameof(CanAddCategory))]
    private void AddCategory()
    {
        if (!CanAddCategory()) return;
        var draft = NewCategoryName;
        var name = draft.Trim();
        // ActiveProfile is comma-delimited. Never silently rewrite a name
        // or let it become indistinguishable from a translated built-in.
        if (name.Any(c => char.IsControl(c) || c is ',' or '%' or '\\' or '/' or '"'))
        {
            ShowCategoryIssue(CategoryIssue.Invalid);
            return;
        }
        if (CategoryExists(name))
        {
            ShowCategoryIssue(CategoryIssue.Duplicate);
            return;
        }

        var enableVpn = _profileCatalogComplete || !IsAppsListEditorExclude;
        var revision = _routingSettingsRevision;
        var exclude = IsAppsListEditorExclude;
        var previous = SelectedActiveAppGroup;
        if (!TryWriteOption(settings =>
            {
                settings.CustomCategories.Add(new CustomCategory { Name = name, Enabled = enableVpn, Apps = [] });
                if (!enableVpn) return;
                var active = (settings.ActiveProfile ?? "").Split(',',
                    StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
                if (!active.Contains(name, StringComparer.OrdinalIgnoreCase)) active.Add(name);
                settings.ActiveProfile = string.Join(",", active);
            }, () => NewCategoryName == draft && _routingSettingsRevision == revision &&
                exclude == IsAppsListEditorExclude && SelectedActiveAppGroup == previous && !CategoryExists(name)))
        {
            if (NewCategoryName == draft)
                ShowCategoryIssue(SafeMode.Enabled ? CategoryIssue.ReadOnly : CategoryIssue.SaveFailed);
            return;
        }
        var group = new AppGroupViewModel(name, "", isChecked: enableVpn) { IsCustomCategory = true };
        var bypassGroup = new AppGroupViewModel(name, "", isChecked: false) { IsCustomCategory = true };
        AppGroups.Add(group);
        BypassAppGroups.Add(bypassGroup);
        SelectedActiveAppGroup = IsAppsListEditorExclude ? bypassGroup : group;
        NewCategoryName = string.Empty;
    }

    [RelayCommand]
    private void RemoveCategory(AppGroupViewModel? group)
    {
        if (group == null || !group.IsCustomCategory || !AllAppGroups().Contains(group)) return;
        var peerGroups = AllAppGroups()
            .Where(g => g.IsCustomCategory && g.Name.Equals(group.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var peer in peerGroups)
            (AppGroups.Contains(peer) ? AppGroups : BypassAppGroups).Remove(peer);
        foreach (var name in peerGroups.SelectMany(g => g.Apps).Select(a => a.ProcessName)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
            ScrubRoutingForProcess(name);
        UpdateRecoveryProfile(group.Name, false);
        if (SelectedAppGroup != null && peerGroups.Contains(SelectedAppGroup))
            SelectedAppGroup = AppGroups.FirstOrDefault();
        if (SelectedBypassAppGroup != null && peerGroups.Contains(SelectedBypassAppGroup))
            SelectedBypassAppGroup = BypassAppGroups.FirstOrDefault();
        SaveSettings();
    }

    private void ScrubRoutingForProcess(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var bare = StripExe(name);
        bool Match(string p) =>
            string.Equals(p, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(StripExe(p), bare, StringComparison.OrdinalIgnoreCase);

        var includeSurvives = AppGroups.SelectMany(g => g.Apps)
            .Any(a => a.IsChecked && Match(a.ProcessName));
        var excludeSurvives = BypassAppGroups.SelectMany(g => g.Apps)
            .Any(a => a.IsChecked && Match(a.ProcessName));

        if (!includeSurvives)
        {
            if (IncludeEditorList.RemoveAll(Match) > 0)
                UpdateUnavailableProfileExclusion(name, include: false);
            _addedDuringRecovery?.RemoveWhere(Match);
        }
        if (!excludeSurvives)
            _settings.App.RoutingAppsExclude?.RemoveAll(Match);
    }

    [RelayCommand]
    private void AddCustomApp(string? processName) => AddProcessToGroup(processName);

    // Let the caller decide whether to navigate to the destination.
    internal AppGroupViewModel? AddProcessToGroup(string? processName)
    {
        var name = VPNRouter.Core.Services.RoutingAppListEditor.NormalizeManualProcessName(
            processName, OperatingSystem.IsWindows());
        if (string.IsNullOrWhiteSpace(name)) return null;

        var selected = SelectedActiveAppGroup;
        var target = selected != null &&
                     (selected.IsCustomCategory || selected.Name == "Custom Apps")
            ? selected
            : ActiveAppGroups.FirstOrDefault(g => g.Name == "Custom Apps");
        if (target == null)
        {
            target = new AppGroupViewModel("Custom Apps", "Your custom applications", !IsAppsListEditorExclude) { IsCustomGroup = true };
            ActiveAppGroups.Add(target);
        }

        var existing = target.Apps.FirstOrDefault(a => a.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.IsChecked = true;
            SaveSettings();
            return target;
        }

        var newItem = IsAppsListEditorExclude
            ? CreateExcludeAppItem(name, legacyChecked: false, isCustom: true)
            : CreateIncludeAppItem(name, legacyChecked: false, isCustom: true);
        target.Apps.Add(newItem);
        newItem.IsChecked = true;

        // Standalone bypass entries live in the bypass list. Named categories
        // are shared and need their membership saved even before migration.
        if (IsAppsListEditorExclude && PendingInclude != null && !target.IsCustomCategory)
        {
            SaveSettings();
            return target;
        }

        var mirrorGroups = IsAppsListEditorExclude ? AppGroups : BypassAppGroups;
        var mirror = mirrorGroups.FirstOrDefault(g => g.Name.Equals(target.Name, StringComparison.OrdinalIgnoreCase));
        if (mirror == null)
        {
            mirror = new AppGroupViewModel(target.Name, target.Description, isChecked: false)
            {
                IsCustomGroup = target.IsCustomGroup,
                IsCustomCategory = target.IsCustomCategory,
                IsExpanded = target.IsExpanded,
            };
            mirrorGroups.Add(mirror);
        }
        if (!mirror.Apps.Any(a => a.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            if (IsAppsListEditorExclude && !_profileCatalogComplete && mirror.IsCustomCategory && mirror.IsChecked &&
                !IsAppCheckedInIncludeList(name))
                UpdateUnavailableProfileExclusion(name, include: false, newBypassMember: true);
            mirror.Apps.Add(IsAppsListEditorExclude
                ? CreateIncludeAppItem(name, legacyChecked: false, isCustom: true)
                : CreateExcludeAppItem(name, legacyChecked: false, isCustom: true));
        }
        SaveSettings();
        return target;
    }

    [RelayCommand]
    private async Task ImportSteamGames()
    {
        if (!IsAppsListEditorExclude)
            AppsListEditorMode = "exclude";

        using var _ = BeginBatchUpdate();
        var games = await Task.Run(() => Services.SteamLibraryScanner.FindInstalledGames().ToList());
        var added = 0;
        foreach (var game in games)
        {
            if (AddCustomAppCandidate(game.ProcessName))
                added++;
        }

        if (added > 0)
        {
            ShowRulesToast(IsRussian
                ? $"Steam: найдено {added} .exe"
                : $"Steam: found {added} .exe files");
        }
        else if (games.Count == 0)
        {
            ShowRulesToast(Strings.SteamGamesNotFound);
        }
        else
        {
            ShowRulesToast(Strings.NoNewSteamGamesFound);
        }
    }

    private bool AddCustomAppCandidate(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

        var name = StripExe(processName.Trim());
        var includeCustom = AppGroups.FirstOrDefault(g => g.Name == "Custom Apps");
        var bypassCustom = BypassAppGroups.FirstOrDefault(g => g.Name == "Custom Apps");
        if (includeCustom == null || bypassCustom == null) return false;

        var added = false;
        if (_settings.App.RoutingAppsIncludeInitialized &&
            !includeCustom.Apps.Any(a => a.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            includeCustom.Apps.Add(CreateIncludeAppItem(name, false, isCustom: true));
            added = true;
        }

        if (!bypassCustom.Apps.Any(a => a.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            bypassCustom.Apps.Add(CreateExcludeAppItem(name, false, isCustom: true));
            added = true;
        }

        var exclude = _settings.App.RoutingAppsExclude ??= new List<string>();
        if (!exclude.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            exclude.Add(name);
            bypassCustom.Apps
                .FirstOrDefault(a => a.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?.RaiseIsCheckedChanged();
            added = true;
        }

        return added;
    }

#if PLATFORM_WINDOWS
    internal void RouteAppFromShell(string? rawPath, string? category = null)
    {
        var exeName = OperatingSystem.IsWindows()
            ? Services.ShortcutResolver.ResolveToExeName(rawPath, _logger)
            : null;

        if (string.IsNullOrWhiteSpace(exeName))
        {
            _logger.Warning("[ShellAdd] could not resolve a routable .exe from {Path}", rawPath);
            ShowRulesToast(IsRussian
                ? "Это Steam/Store-ярлык — процесс не определить. Запусти приложение и добавь его в разделе «Приложения»."
                : "This is a Steam/Store shortcut — no process to read. Launch the app, then add it in the Apps section.");
            return;
        }

        if (IsAppCheckedInIncludeList(exeName))
        {
            _logger.Information("[ShellAdd] {Exe} already routed — no-op", exeName);
            ShowRulesToast(IsRussian ? $"{exeName} уже в списке VPN" : $"{exeName} already routed");
            return;
        }

        var target = !string.IsNullOrWhiteSpace(category)
            ? AppGroups.FirstOrDefault(g => g.Name.Equals(category, StringComparison.OrdinalIgnoreCase))
            : null;
        target ??= AppGroups.FirstOrDefault(g => g.Name == "Custom Apps");

        var prevSelected = SelectedAppGroup;
        var prevEditorMode = AppsListEditorMode;
        AppsListEditorMode = "include";
        SelectedAppGroup = target;
        try
        {
            AddCustomApp(exeName);
            var landedItem = target?.Apps.FirstOrDefault(
                a => string.Equals(a.ProcessName, exeName, StringComparison.OrdinalIgnoreCase));
            landedItem ??= AppGroups.SelectMany(g => g.Apps).FirstOrDefault(
                a => string.Equals(a.ProcessName, exeName, StringComparison.OrdinalIgnoreCase));
            if (landedItem != null && !landedItem.IsChecked)
                landedItem.IsChecked = true;
        }
        finally
        {
            SelectedAppGroup = prevSelected;
            AppsListEditorMode = prevEditorMode;
        }

        if (!IsAppCheckedInIncludeList(exeName))
        {
            _logger.Warning("[ShellAdd] {Exe} did not end up routed (unexpected) — reporting failure", exeName);
            ShowRulesToast(IsRussian ? $"Не удалось добавить {exeName}" : $"Couldn't add {exeName}");
            return;
        }

        var landed = target?.Name ?? "Custom Apps";
        bool namedCategory = !string.Equals(landed, "Custom Apps", StringComparison.OrdinalIgnoreCase);
        _logger.Information("[ShellAdd] {Exe} added to '{Group}' + routed via VPN", exeName, landed);
        ShowRulesToast(namedCategory
            ? (IsRussian ? $"{exeName} → через VPN ({landed})" : $"{exeName} → routed via VPN ({landed})")
            : (IsRussian ? $"{exeName} → через VPN" : $"{exeName} → routed via VPN"));
    }

    internal void UnrouteAppFromShell(string? rawPath)
    {
        var exeName = OperatingSystem.IsWindows()
            ? Services.ShortcutResolver.ResolveToExeName(rawPath, _logger)
            : null;

        if (string.IsNullOrWhiteSpace(exeName))
        {
            _logger.Warning("[ShellRemove] could not resolve a routable .exe from {Path}", rawPath);
            ShowRulesToast(IsRussian
                ? "Это Steam/Store-ярлык — процесс не определить. Запусти приложение и добавь его в разделе «Приложения»."
                : "This is a Steam/Store shortcut — no process to read. Launch the app, then add it in the Apps section.");
            return;
        }

        bool wasRouted = IsAppCheckedInIncludeList(exeName);

        var matches = new List<(AppGroupViewModel Group, AppItemViewModel Item)>();
        foreach (var group in AppGroups)
            foreach (var item in group.Apps)
                if (string.Equals(item.ProcessName, exeName, StringComparison.OrdinalIgnoreCase))
                    matches.Add((group, item));

        foreach (var (group, item) in matches)
        {
            try { item.IsChecked = false; } catch { }
            group.Apps.Remove(item);
        }
        bool removedItem = matches.Count > 0;

        if (VPNRouter.Core.Services.RoutingAppListEditor.TryRemoveProcessName(_settings, exeName).Removed)
            UpdateUnavailableProfileExclusion(exeName, include: false);

        SaveSettings();

        if (wasRouted || removedItem)
        {
            _logger.Information("[ShellRemove] {Exe} removed from VPN routing ({N} group instance(s))", exeName, matches.Count);
            ShowRulesToast(IsRussian ? $"{exeName} убрано из VPN" : $"{exeName} removed from VPN");
        }
        else
        {
            _logger.Information("[ShellRemove] {Exe} was not routed — no-op", exeName);
            ShowRulesToast(IsRussian ? $"{exeName} не было в списке VPN" : $"{exeName} wasn't routed");
        }
    }
#endif

    [RelayCommand]
    private void RemoveCustomApps()
    {
        var customGroup = ActiveAppGroups.FirstOrDefault(g => g.Name == "Custom Apps");
        if (customGroup == null) return;

        var toRemove = customGroup.Apps.Where(a => a.IsCustom && a.IsChecked).ToList();
        foreach (var app in toRemove)
            RemoveCustomApp(app);
    }

    [RelayCommand]
    private void RemoveCustomApp(AppItemViewModel? app)
    {
        if (app == null || !AllAppGroups().Any(group => group.Apps.Contains(app))) return;
        if (app.IsSavedExclusionOnly)
        {
            BypassAppGroups.FirstOrDefault(group => group.IsCustomGroup)?.Apps.Remove(app);
            SetAppCheckedInExcludeList(app.ProcessName, false);
            return;
        }
        var matches = AllAppGroups()
            .SelectMany(g => g.Apps.Select(a => new { Group = g, App = a }))
            .Where(x => x.App.IsCustom &&
                        x.App.ProcessName.Equals(app.ProcessName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matches.Count == 0) return;

        foreach (var match in matches)
        {
            match.Group.Apps.Remove(match.App);
        }
        ScrubRoutingForProcess(app.ProcessName);
        SaveSettings();
    }

    private void DeployBundledProfiles()
    {
        string[] profileFiles = OperatingSystem.IsMacOS() ? new[] { "default-macos.json", "default.json" }
            : OperatingSystem.IsLinux() ? new[] { "default-linux.json", "default.json" }
            : new[] { "default.json" };

        foreach (var file in profileFiles)
        {
            var destPath = Path.Combine(AppPaths.ProfilesDir, file);
            var bundledPath = Path.Combine(AppContext.BaseDirectory, "profiles", file);
            if (!File.Exists(destPath) && File.Exists(bundledPath))
            {
                File.Copy(bundledPath, destPath);
                _logger.Information("Deployed {File}", file);
            }
        }

        if (OperatingSystem.IsMacOS() || (OperatingSystem.IsLinux() && !AppPaths.IsLinuxDesktopPackage))
        {
            var destSingBox = AppPaths.SingBoxExePath;
            var bundledSingBox = Path.Combine(AppContext.BaseDirectory, "sing-box");
            if (File.Exists(bundledSingBox) && !File.Exists(destSingBox))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destSingBox)!);
                File.Copy(bundledSingBox, destSingBox);
                File.SetUnixFileMode(destSingBox,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                _logger.Information("Deployed sing-box to {Path}", destSingBox);
            }
        }
    }
}
