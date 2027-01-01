using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public sealed class MainWindowViewModelConcurrencyAndDataLossTests
{
    [AvaloniaFact]
    public async Task SubmittedSettings_SurviveUiEditsBeforeWorkerConsumesThem()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var editable = store.Load(AppPaths.ConfigYamlPath);
        editable.App.ConfigMode = "generated";
        editable.Vless.Servers = [new() { Name = "submitted" }];
        var submitted = vm.CaptureConnectionSettings();

        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = Task.Run(async () =>
        {
            await resume.Task;
            return (submitted.App.ConfigMode, submitted.Vless.Servers[0].Name);
        });
        editable.App.ConfigMode = "custom";
        editable.Vless.Servers[0].Name = "edited";
        resume.SetResult();

        Assert.Equal(("generated", "submitted"), await worker);
    }

    [AvaloniaFact]
    public void OnEngineStatus_WhenConnecting_StoppedDoesNotResetIsConnecting()
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);

        vm.IsConnecting = true;

        var onEngineStatus = typeof(MainWindowViewModel).GetMethod(
            "OnEngineStatus",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(onEngineStatus);

        onEngineStatus!.Invoke(vm, new object[] { "Stopped" });

        Assert.True(vm.IsConnecting);
    }

    [AvaloniaFact]
    public void SaveSettings_WhenDefaultProfilesMissing_PreservesCustomGroupApps()
    {
        var store = new InMemorySettingsStore();
        var initialSettings = new AppSettings();
        initialSettings.CustomGroupApps["Browsers"] = new List<string> { "special_browser.exe" };
        store.Save(initialSettings, AppPaths.ConfigYamlPath);

        using var vm = new MainWindowViewModel(store);

        vm.AppGroups.Clear();
        vm.AppGroups.Add(new AppGroupViewModel("Custom Apps", "", true) { IsCustomGroup = true });

        var saveSettings = typeof(MainWindowViewModel).GetMethod(
            "SaveSettings",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(saveSettings);

        saveSettings!.Invoke(vm, null);

        var saved = store.Load(AppPaths.ConfigYamlPath);
        Assert.True(saved.CustomGroupApps.ContainsKey("Browsers"),
            "SaveSettings must not wipe CustomGroupApps when default groups are not loaded");
        Assert.Contains("special_browser.exe", saved.CustomGroupApps["Browsers"]);
    }

    [AvaloniaTheory]
    [InlineData("null")]
    [InlineData("""{"name":"Other"}""")]
    [InlineData("""{"name":"Other","processes":[]}""")]
    public void IncompleteCatalog_DoesNotCommitAnEmptyOrPartialMigration(string broken)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        settings.ActiveProfile = "Browsers";
        settings.ExcludedApps = ["Skip"];
        settings.CustomGroupApps["Browsers"] = ["Extra"];
        settings.App.RoutingAppsInclude = [];
        settings.App.RoutingAppsIncludeInitialized = false;
        var path = Path.GetTempFileName();
        var language = VPNRouter.App.Localization.Strings.Lang;
        try
        {
            const string group = """{"name":"Browsers","processes":[{"name":"Keep"},{"name":"Skip"}]}""";
            File.WriteAllText(path, "{\"profiles\":[" + group + "," + broken + "]}");
            vm.LoadAppGroups(path, path);
            var saves = store.SaveCount;
            vm.ToggleLanguageCommand.Execute(null);
            Assert.True(store.SaveCount > saves);
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Equal("Browsers", saved.ActiveProfile);
            Assert.Equal("Skip", Assert.Single(saved.ExcludedApps));
            Assert.Equal("Extra", Assert.Single(saved.CustomGroupApps["Browsers"]));
            Assert.False(saved.App.RoutingAppsIncludeInitialized);
            Assert.Empty(saved.App.RoutingAppsInclude);

            File.WriteAllText(path, "{\"profiles\":[" + group + "]}");
            vm.LoadAppGroups(path, null);
            Assert.True(saved.App.RoutingAppsIncludeInitialized);
            Assert.Equal(new[] { "Keep", "Extra" }, saved.App.RoutingAppsInclude);
            saved.App.RoutingAppsInclude.Clear();
            vm.LoadAppGroups(path, null);
            Assert.Empty(saved.App.RoutingAppsInclude);
        }
        finally
        {
            VPNRouter.App.Localization.Strings.Lang = language;
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void IncompleteCatalog_IncludeEditsKeepTheActiveProfileUntilRecovery()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        settings.ActiveProfile = "Browsers";
        settings.ExcludedApps = ["Skip"];
        settings.CustomGroupApps["Browsers"] = ["Extra"];
        settings.App.RoutingAppsInclude = [];
        settings.App.RoutingAppsIncludeInitialized = false;
        var added = OperatingSystem.IsWindows() ? "New.exe" : "New";
        var path = Path.GetTempFileName();
        try
        {
            const string group = """{"name":"Browsers","processes":[{"name":"Keep"},{"name":"Skip"}]}""";
            File.WriteAllText(path, "{\"profiles\":[" + group + ",{\"name\":\"Broken\"}]}");
            vm.LoadAppGroups(path, null);
            vm.SelectedAppGroup = vm.AppGroups.Single(g => g.IsCustomGroup);
            vm.AddCustomAppCommand.Execute("New.exe");
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Equal(new[] { "Keep", "Extra", added },
                Core.Services.ConfigGenerator.ResolveEffectiveAppProcesses(["Keep", "Extra", added], saved));
            Assert.Equal(added, Assert.Single(saved.CustomApps));
            Assert.False(saved.App.RoutingAppsIncludeInitialized);

            vm.LoadAppGroups(path, null);
            var item = Assert.Single(vm.AppGroups.Single(g => g.IsCustomGroup).Apps);
            Assert.True(item.IsChecked);
            item.IsChecked = false;
            vm.LoadAppGroups(path, null);
            Assert.False(Assert.Single(vm.AppGroups.Single(g => g.IsCustomGroup).Apps).IsChecked);
            vm.AddCustomAppCommand.Execute("New.exe");
            File.WriteAllText(path, "{\"profiles\":[" + group + "]}");
            vm.LoadAppGroups(path, null);
            Assert.Equal(new[] { "Keep", "Extra", added }, saved.App.RoutingAppsInclude);
            Assert.Equal("Skip", Assert.Single(saved.ExcludedApps));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void IncompleteCatalog_UndoingBypassKeepsTheOriginalVpnSelection(
        bool category, bool reload, bool removeFromVpn)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var discord = OperatingSystem.IsWindows() ? "Discord.exe" : "Discord";
        var telegram = OperatingSystem.IsWindows() ? "Telegram.exe" : "Telegram";
        settings.ActiveProfile = "Discord_Privacy,Messengers";
        settings.App.RoutingAppsInclude = [discord, telegram];
        settings.App.RoutingAppsIncludeInitialized = true;
        settings.App.RoutingAppsExclude = ["Other"];
        var path = Path.GetTempFileName();
        try
        {
            const string groups = """
                {"name":"Discord_Privacy","processes":[{"name":"Discord.exe"}]},
                {"name":"Messengers","processes":[{"name":"Telegram.exe"}]}
                """;
            File.WriteAllText(path, "{\"profiles\":[" + groups + ",{\"name\":\"Broken\",\"processes\":[]}]}");
            vm.LoadAppGroups(path, null);
            vm.RoutingAppsMode = "exclude";
            vm.SelectedBypassAppGroup = vm.BypassAppGroups.Single(g => g.IsCustomGroup);
            if (category)
            {
                vm.NewCategoryName = "Temporary";
                vm.AddCategoryCommand.Execute(null);
            }
            vm.AddCustomAppCommand.Execute("Discord.exe");
            Assert.Contains(discord, settings.App.RoutingAppsExclude);
            if (reload) vm.LoadAppGroups(path, null);
            if (removeFromVpn) vm.RoutingAppsMode = "include";
            if (category)
                vm.RemoveCategoryCommand.Execute(vm.ActiveAppGroups.Single(g => g.Name == "Temporary"));
            else
                vm.RemoveCustomAppCommand.Execute(vm.BypassAppGroups.SelectMany(g => g.Apps).Single(a => a.ProcessName == discord));
            vm.RoutingAppsMode = "include";
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Equal(new[] { discord, telegram }, Core.Services.ConfigGenerator.ResolveEffectiveAppProcesses([], saved));
            Assert.Equal("Other", Assert.Single(saved.App.RoutingAppsExclude));
            Assert.Empty(saved.CustomApps);
            Assert.Empty(saved.CustomCategories);
            Assert.DoesNotContain(discord, saved.ExcludedApps);
            Assert.Contains(vm.AppGroups.SelectMany(g => g.Apps), a => a.ProcessName == discord && a.IsChecked);
            File.WriteAllText(path, "{\"profiles\":[" + groups + "]}");
            vm.LoadAppGroups(path, null);
            Assert.Equal(new[] { discord, telegram }, saved.App.RoutingAppsInclude);
            var original = vm.AppGroups.Single(g => g.Name == "Discord_Privacy").Apps.Single();
            Assert.True(original.IsChecked);
            original.IsChecked = false;
            Assert.Equal(telegram, Assert.Single(saved.App.RoutingAppsInclude));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void IncompleteCatalog_NewSelectionReachesScannerWithoutLosingUnknownGroups(
        bool initialized, bool wholeGroup)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        settings.ActiveProfile = "Browsers,Missing";
        settings.App.RoutingAppsIncludeInitialized = initialized;
        settings.App.RoutingAppsInclude = initialized ? ["Keep", "Hidden"] : [];
        settings.CustomGroupApps["Missing"] = ["Extension"];
        var path = Path.GetTempFileName();
        try
        {
            const string groups = """
                {"name":"Browsers","processes":[{"name":"Keep"}]},
                {"name":"Tools","processes":[{"name":"Wanted"},{"name":"Sibling"}]}
                """;
            File.WriteAllText(path, "{\"profiles\":[" + groups + ",{\"name\":\"Missing\"}]}");
            vm.LoadAppGroups(path, null);
            var group = vm.AppGroups.Single(g => g.Name == "Tools");
            if (wholeGroup) group.SelectAllCommand.Execute(null);
            else group.Apps.Single(a => a.ProcessName == "Wanted").IsChecked = true;
            var saved = store.Load(AppPaths.ConfigYamlPath);
            var active = saved.ActiveProfile.Split(',');
            Assert.Contains("Browsers", active);
            Assert.Contains("Missing", active);
            Assert.Equal("Extension", Assert.Single(saved.CustomGroupApps["Missing"]));
            Assert.True(active.Contains("Tools") || saved.CustomApps.Contains("Wanted"));
            if (wholeGroup) Assert.Contains("Tools", active);
            else Assert.DoesNotContain("Sibling", saved.CustomApps);
            Assert.Equal(initialized, saved.App.RoutingAppsIncludeInitialized);

            File.WriteAllText(path, "{\"profiles\":[" + groups + ",{\"name\":\"Missing\",\"processes\":[{\"name\":\"Hidden\"}]}]}");
            vm.LoadAppGroups(path, null);
            var routes = Core.Services.ConfigGenerator.ResolveEffectiveAppProcesses([], saved);
            Assert.Contains("Wanted", routes);
            Assert.Contains("Keep", routes);
            Assert.Contains("Hidden", routes);
            Assert.Equal(wholeGroup, routes.Contains("Sibling"));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncompleteCatalog_DeletingACustomVpnRowKeepsAnIndependentBypass(bool reload)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var remote = OperatingSystem.IsWindows() ? "mstsc.exe" : "mstsc";
        var steam = OperatingSystem.IsWindows() ? "steam.exe" : "steam";
        settings.App.RoutingAppsInclude = [];
        settings.App.RoutingAppsIncludeInitialized = true;
        settings.App.RoutingAppsExclude = [remote, steam];
        var path = Path.GetTempFileName();
        try
        {
            const string groups = """
                {"name":"Games","processes":[{"name":"steam.exe"}]},
                {"name":"Remote_LAN","processes":[{"name":"mstsc.exe"}]}
                """;
            File.WriteAllText(path, "{\"profiles\":[{\"name\":\"Broken\",\"processes\":[]}," + groups + "]}");
            vm.LoadAppGroups(null, path);
            vm.AddCustomAppCommand.Execute("mstsc.exe");
            if (reload) vm.LoadAppGroups(null, path);
            var row = vm.AppGroups.Single(g => g.IsCustomGroup).Apps.Single(a => a.ProcessName == remote);
            Assert.True(row.IsChecked);
            vm.RemoveCustomAppCommand.Execute(row);
            vm.RoutingAppsMode = "exclude";
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Equal(new[] { remote, steam }, Core.Services.ConfigGenerator.ResolveEffectiveAppProcesses([], saved));
            Assert.Empty(saved.App.RoutingAppsInclude);
            File.WriteAllText(path, "{\"profiles\":[" + groups + "]}");
            vm.LoadAppGroups(null, path);
            Assert.True(vm.BypassAppGroups.Single(g => g.Name == "Remote_LAN").Apps.Single().IsChecked);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void IncompleteCatalog_DeletingTheLastSharedCustomRowLeavesNoHiddenRoute()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var extra = OperatingSystem.IsWindows() ? "Extra.exe" : "Extra";
        settings.ActiveProfile = "Browsers";
        settings.App.RoutingAppsIncludeInitialized = true;
        settings.App.RoutingAppsInclude = [];
        var path = Path.GetTempFileName();
        try
        {
            const string group = """{"name":"Browsers","processes":[{"name":"Browser.exe"}]}""";
            File.WriteAllText(path, "{\"profiles\":[" + group + ",{\"name\":\"Broken\"}]}");
            vm.LoadAppGroups(path, null);
            vm.AddCustomAppCommand.Execute("Extra.exe");
            Assert.Contains(extra, settings.App.RoutingAppsInclude);
            vm.RoutingAppsMode = "exclude";
            var row = vm.BypassAppGroups.Single(g => g.IsCustomGroup).Apps.Single(a => a.ProcessName == extra);
            row.IsChecked = true;
            vm.RemoveCustomAppCommand.Execute(row);
            vm.RoutingAppsMode = "include";
            File.WriteAllText(path, "{\"profiles\":[" + group + "]}");
            vm.LoadAppGroups(path, null);
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Empty(Core.Services.ConfigGenerator.ResolveEffectiveAppProcesses([], saved));
            Assert.Empty(saved.App.RoutingAppsExclude);
            Assert.Empty(saved.CustomApps);
            Assert.DoesNotContain(vm.AppGroups.SelectMany(g => g.Apps), a => a.ProcessName == extra);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void IncompleteCatalog_RemovingBypassCategoryClearsItsDirectRules(bool reload, bool fromVpn)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        settings.ActiveProfile = "Discord_Privacy,Messengers";
        settings.App.RoutingAppsInclude = [];
        settings.App.RoutingAppsIncludeInitialized = false;
        settings.App.RoutingAppsExclude = ["Other"];
        var path = Path.GetTempFileName();
        try
        {
            const string groups = """
                {"name":"Discord_Privacy","processes":[{"name":"Discord.exe"}]},
                {"name":"Messengers","processes":[{"name":"Telegram.exe"}]}
                """;
            File.WriteAllText(path, "{\"profiles\":[" + groups + ",{\"name\":\"Broken\"}]}");
            vm.LoadAppGroups(path, null);
            vm.RoutingAppsMode = "exclude";
            vm.NewCategoryName = "Temporary";
            vm.AddCategoryCommand.Execute(null);
            vm.AddCustomAppCommand.Execute("Discord.exe");
            vm.AddCustomAppCommand.Execute("OnlyBypass.exe");
            Assert.Equal(3, settings.App.RoutingAppsExclude.Count);
            if (reload) vm.LoadAppGroups(path, null);
            if (fromVpn) vm.RoutingAppsMode = "include";
            vm.RemoveCategoryCommand.Execute(vm.ActiveAppGroups.Single(g => g.Name == "Temporary"));
            vm.RoutingAppsMode = "exclude";
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Equal("Other", Assert.Single(Core.Services.ConfigGenerator.ResolveEffectiveAppProcesses([], saved)));
            Assert.Empty(saved.CustomCategories);
            vm.RoutingAppsMode = "include";
            File.WriteAllText(path, "{\"profiles\":[" + groups + "]}");
            vm.LoadAppGroups(path, null);
            var expected = OperatingSystem.IsWindows()
                ? new[] { "Discord.exe", "Telegram.exe" } : new[] { "Discord", "Telegram" };
            Assert.Equal(expected, Core.Services.ConfigGenerator.ResolveEffectiveAppProcesses([], saved));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void IncompleteCatalog_RemovingVpnCategoryAfterReloadKeepsOnlyIndependentRows(
        bool standalone, bool individual)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        settings.ActiveProfile = "Discord_Privacy";
        settings.App.RoutingAppsInclude = [];
        settings.App.RoutingAppsIncludeInitialized = true;
        var path = Path.GetTempFileName();
        try
        {
            const string group = """{"name":"Discord_Privacy","processes":[{"name":"Discord.exe"}]}""";
            File.WriteAllText(path, "{\"profiles\":[" + group + ",{\"name\":\"Broken\"}]}");
            vm.LoadAppGroups(path, null);
            if (standalone) vm.AddCustomAppCommand.Execute("Extra.exe");
            if (individual) vm.RoutingAppsMode = "exclude";
            vm.NewCategoryName = "Temporary";
            vm.AddCategoryCommand.Execute(null);
            vm.AddCustomAppCommand.Execute("Extra.exe");
            var extra = OperatingSystem.IsWindows() ? "Extra.exe" : "Extra";
            if (individual)
            {
                vm.AddCustomAppCommand.Execute("Sibling.exe");
                vm.RoutingAppsMode = "include";
                vm.AppGroups.Single(g => g.Name == "Temporary").Apps.Single(a => a.ProcessName == extra).IsChecked = true;
            }
            Assert.Equal(extra, Assert.Single(settings.App.RoutingAppsInclude));
            vm.LoadAppGroups(path, null);
            vm.RemoveCategoryCommand.Execute(vm.AppGroups.Single(g => g.Name == "Temporary"));
            File.WriteAllText(path, "{\"profiles\":[" + group + "]}");
            vm.LoadAppGroups(path, null);
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Empty(saved.CustomCategories);
            Assert.Equal(standalone, Core.Services.ConfigGenerator.ResolveEffectiveAppProcesses([], saved).Contains(extra));
            Assert.Equal(standalone, saved.CustomApps.Contains(extra));
            Assert.DoesNotContain("Temporary", saved.ActiveProfile.Split(','));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncompleteCatalog_BypassOnlyCategoryEntryDoesNotJoinVpnScan(bool initialized)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        settings.ActiveProfile = "Discord_Privacy";
        settings.App.RoutingAppsInclude = [];
        settings.App.RoutingAppsIncludeInitialized = initialized;
        var path = Path.GetTempFileName();
        try
        {
            const string group = """{"name":"Discord_Privacy","processes":[{"name":"Discord.exe"}]}""";
            File.WriteAllText(path, "{\"profiles\":[" + group + ",{\"name\":\"Broken\"}]}");
            vm.LoadAppGroups(path, null);
            vm.NewCategoryName = "Work";
            vm.AddCategoryCommand.Execute(null);
            vm.AddCustomAppCommand.Execute("Required.exe");
            vm.RoutingAppsMode = "exclude";
            vm.SelectedBypassAppGroup = vm.BypassAppGroups.Single(g => g.Name == "Work");
            vm.AddCustomAppCommand.Execute("Direct.exe");
            vm.LoadAppGroups(path, null);
            vm.RoutingAppsMode = "include";
            var saved = Core.Services.SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
            var manager = new Core.Services.ProfileManager([new Core.Services.LocalProfileSource(path)]);
            var profiles = await manager.LoadAsync(TestContext.Current.CancellationToken);
            Core.Services.VpnEngine.MergeUserCustomization(profiles, saved);
            var merged = manager.MergeProfilesTolerant(saved.ActiveProfile.Split(','), out _);
            Assert.NotNull(merged);
            Core.Services.VpnEngine.RemoveExcludedApps(merged, saved.ExcludedApps);
            Assert.Contains(merged.Processes, p => p.Name == "Required.exe");
            Assert.DoesNotContain(merged.Processes, p => p.Name == "Direct.exe");
            Assert.Equal(OperatingSystem.IsWindows() ? "Direct.exe" : "Direct", Assert.Single(saved.App.RoutingAppsExclude));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncompleteCatalog_ClearingLastGroupIsNotFirstUse(bool keepCustom)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        settings.ActiveProfile = "Discord_Privacy";
        settings.App.RoutingAppsInclude = [];
        settings.App.RoutingAppsIncludeInitialized = false;
        settings.App.RoutingAppsExclude = ["Direct"];
        settings.CustomApps = keepCustom ? ["Keep"] : [];
        var path = Path.GetTempFileName();
        try
        {
            const string groups = """
                {"name":"Discord_Privacy","processes":[{"name":"Discord.exe"}]},
                {"name":"Messengers","processes":[{"name":"Telegram.exe"}]}
                """;
            File.WriteAllText(path, "{\"profiles\":[" + groups + ",{\"name\":\"AI_Tools\",\"processes\":[]}]}");
            vm.LoadAppGroups(path, null);
            vm.AppGroups.Single(g => g.Name == "Discord_Privacy").ClearAllCommand.Execute(null);
            vm.LoadAppGroups(path, null);
            Assert.False(vm.AppGroups.Single(g => g.Name == "Messengers").Apps[0].IsChecked);
            File.WriteAllText(path, "{\"profiles\":[" + groups + "]}");
            vm.LoadAppGroups(path, null);
            var saved = Core.Services.SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
            Assert.True(saved.App.RoutingAppsIncludeInitialized);
            Assert.Equal(keepCustom ? new[] { "Keep" } : Array.Empty<string>(), saved.App.RoutingAppsInclude);
            Assert.Equal("Direct", Assert.Single(saved.App.RoutingAppsExclude));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingCatalog_PreservesEditsWhenProfilesReturn(bool removeLast)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        settings.App.RoutingAppsIncludeInitialized = false;
        settings.App.RoutingAppsInclude = removeLast ? ["Last"] : [];
        settings.CustomApps = removeLast ? ["Last"] : [];
        settings.ActiveProfile = "Browsers";
        vm.LoadAppGroups(null, null);

        if (removeLast)
            vm.RemoveCustomAppCommand.Execute(Assert.Single(vm.AppGroups.Single(g => g.IsCustomGroup).Apps));
        else
        {
            vm.AppsListEditorMode = "exclude";
            vm.SelectedBypassAppGroup = vm.BypassAppGroups.Single(g => g.IsCustomGroup);
            vm.AddCustomAppCommand.Execute("OnlyBypass.exe");
            Assert.DoesNotContain(settings.CustomApps, name => name.StartsWith("OnlyBypass", StringComparison.Ordinal));
        }

        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"profiles":[{"name":"Browsers","processes":[{"name":"Keep"}]}]}""");
            vm.LoadAppGroups(path, null);
            Assert.True(settings.App.RoutingAppsIncludeInitialized);
            if (removeLast)
                Assert.Empty(settings.App.RoutingAppsInclude);
            else
            {
                Assert.Equal("Keep", Assert.Single(settings.App.RoutingAppsInclude));
                Assert.Equal(OperatingSystem.IsWindows() ? "OnlyBypass.exe" : "OnlyBypass",
                    Assert.Single(settings.App.RoutingAppsExclude));
            }
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void InvalidCustomEditsAndNativeImportPreserveSavedProtection()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        settings.App.CustomRules = [new() { Action = "block", Type = "geosite", Value = "keep" }];
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        void AssertProtected()
        {
            var saved = Assert.Single(store.Load(AppPaths.ConfigYamlPath).App.CustomRules);
            Assert.Equal(("block", "geosite", "keep"), (saved.Action, saved.Type, saved.Value));
        }

        vm.EditedCustomRulesText = "direct domain new.example\nblock geosite bad.name";
        Assert.True(vm.RulesEditorHasErrors);
        vm.ApplyEditedRulesCommand.Execute(null);
        AssertProtected();
        vm.CustomRulesText = vm.EditedCustomRulesText;
        AssertProtected();

        const string native = """[{"outbound":"direct","port":80},{"action":"sniff","network":"tcp"}]""";
        Assert.False(vm.AppendImportedCustomRules(native));
        Assert.Single(vm.CustomRulesList);
        AssertProtected();

        vm.CustomRulesList[0].Value = "bad.name";
        Assert.False(string.IsNullOrEmpty(vm.CustomRulesErrorText));
        AssertProtected();
        vm.CustomRulesList[0].Value = "NEWS";
        var updated = Assert.Single(store.Load(AppPaths.ConfigYamlPath).App.CustomRules);
        Assert.Equal(("block", "geosite", "news"), (updated.Action, updated.Type, updated.Value));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectedSwitchDoesNotExposeStorageTextOrInvertTheNextAction(bool owned)
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var engine = (Core.Services.VpnEngine)typeof(MainWindowViewModel).GetField("_engine", fields)!.GetValue(vm)!;
        var managerField = engine.GetType().GetField("_singBox", fields)!;
        var runner = new FakeProcessRunner();
        using var manager = new Core.Services.SingBoxManager(new SingBoxSettings(), null,
            new FakeHttpClient().Setup("/configs", "", statusCode: 503), runner);
        using var handle = new FakeProcessHandle(142);
        var handleField = manager.GetType().GetField("_handle", fields)!;
        if (owned)
        {
            handleField.SetValue(manager, handle);
            managerField.SetValue(engine, manager);
        }
        try
        {
            Assert.Equal(owned, engine.HasActiveTunnel);
            typeof(MainWindowViewModel).GetField("_isConnected", fields)!.SetValue(vm, owned);
            var reconnect = typeof(MainWindowViewModel).GetMethod("ReconnectAsync", fields)!;
            var reason = Enum.Parse(reconnect.GetParameters()[1].ParameterType, "Follow");
            store.FailSaves = true;
            await (Task)reconnect.Invoke(vm, new object?[] { "sample", reason, false, null })!;
            Assert.False(vm.IsConnecting);
            Assert.Equal(owned, vm.IsConnected);
            Assert.Equal(owned ? App.Localization.Strings.StopVPN : App.Localization.Strings.StartVPN,
                vm.FooterConnectionText);
            Assert.Equal(owned ? App.Localization.Strings.SwitchKeptPrevious : App.Localization.Strings.SwitchFailedOff,
                vm.FooterStatus);
            Assert.DoesNotContain("Simulated", vm.StatusText);
            Assert.False(vm.SimpleStatusIsOn);
            if (owned) Assert.True(vm.SimpleStatusIsWarn);
            Assert.False(handle.HasExited);
            Assert.Empty(runner.StartCalls);
        }
        finally
        {
            managerField.SetValue(engine, null);
            handleField.SetValue(manager, null);
        }
    }

    [AvaloniaTheory]
    [InlineData("Subscription")]
    [InlineData("ManualVless")]
    [InlineData("Connect")]
    public async Task ConnectAndReconnect_PreserveOwnedProcessWhenClashIsUnavailable(string intent)
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var engine = (VPNRouter.Core.Services.VpnEngine)typeof(MainWindowViewModel).GetField("_engine", fields)!.GetValue(vm)!;
        var managerField = engine.GetType().GetField("_singBox", fields)!;
        var runner = new FakeProcessRunner();
        using var manager = new VPNRouter.Core.Services.SingBoxManager(new SingBoxSettings(), null,
            new FakeHttpClient().Setup("/configs", "", statusCode: 503), runner);
        using var handle = new FakeProcessHandle(142);
        var handleField = manager.GetType().GetField("_handle", fields)!;
        handleField.SetValue(manager, handle);
        managerField.SetValue(engine, manager);
        try
        {
            // Seed desktop status without starting the live connection statistics timer.
            typeof(MainWindowViewModel).GetField("_isConnected", fields)!.SetValue(vm, intent != "Connect");
            Assert.False(engine.IsRunning);
            Assert.True(engine.HasActiveTunnel);
            Assert.False(engine.TryPrepareColdReconnect());
            var managed = typeof(MainWindowViewModel).GetProperty("IsServiceManagedVpn", fields)!;
            Assert.Equal(false, managed.GetValue(vm));
            if (intent == "Connect")
            {
                await vm.ToggleConnectionCommand.ExecuteAsync(null);
            }
            else
            {
                var reconnect = typeof(MainWindowViewModel).GetMethod("ReconnectAsync", fields)!;
                var reason = Enum.Parse(reconnect.GetParameters()[1].ParameterType, intent);
                await (Task)reconnect.Invoke(vm, new object?[] { "sample", reason, false, null })!;
            }
            Assert.Same(handle, manager.OwnedProcessHandle);
            Assert.False(handle.HasExited);
            Assert.Equal(0, handle.DisposeCallCount);
            Assert.True(vm.IsConnected);
            Assert.Empty(runner.StartCalls);
        }
        finally
        {
            managerField.SetValue(engine, null);
            handleField.SetValue(manager, null);
        }
    }

    [AvaloniaTheory]
    [InlineData("quit")]
    [InlineData("safe")]
    [InlineData("reset")]
    public void DesktopExitWaitsForOwnedLinuxTunnelWithUnreadableStatus(string command)
    {
        if (!OperatingSystem.IsLinux()) return;
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        var settings = store.Load();
        settings.App.ZapretStrategy = "keep-until-reset";
        store.Save(settings);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var engine = (VPNRouter.Core.Services.VpnEngine)typeof(MainWindowViewModel).GetField("_engine", fields)!.GetValue(vm)!;
        var managerField = engine.GetType().GetField("_singBox", fields)!;
        using var lease = new VPNRouter.Core.Services.TunOwnershipLock();
        using var manager = new VPNRouter.Core.Services.SingBoxManager(new SingBoxSettings(), null,
            new FakeHttpClient().Setup("/configs", "", statusCode: 503), new FakeProcessRunner());
        using var child = new FakeProcessHandle(142) { ExitQueryUnavailable = true };
        manager.GetType().GetField("_handle", fields)!.SetValue(manager, child);
        manager.GetType().GetField("_tunLock", fields)!.SetValue(manager, lease);
        manager.GetType().GetField("_ownsTunLock", fields)!.SetValue(manager, true);
        lease.GetType().GetField("_owned", fields)!.SetValue(lease, true);
        managerField.SetValue(engine, manager);
        var exits = 0;
        var launches = 0;
        vm.RequestDesktopShutdown = () => exits++;
        vm.ExitAfterMenuRestart = _ => exits++;
        vm.LaunchRestart = _ => launches++;
        void Execute()
        {
            switch (command)
            {
                case "quit": vm.QuitCommand.Execute(null); break;
                case "safe": vm.RestartInSafeModeCommand.Execute(null); break;
                case "reset":
                    vm.ResetConfigCommand.Execute(null);
                    vm.ResetConfigCommand.Execute(null);
                    break;
            }
        }

        try
        {
            Execute();
            Assert.Equal((0, 0), (exits, launches));
            Assert.Equal("keep-until-reset", store.Load().App.ZapretStrategy);
            Assert.Same(child, manager.OwnedProcessHandle);
            Assert.True(lease.HasOwnership);
            Assert.False(vm.IsShutdownPrepared);
            child.ExitQueryUnavailable = false;
            child.SignalExit(0);
            Execute();
            Assert.Equal((1, command == "quit" ? 0 : 1), (exits, launches));
            Assert.False(lease.HasOwnership);
        }
        finally
        {
            child.ExitQueryUnavailable = false;
            child.SignalExit(0);
            if (managerField.GetValue(engine) != null) engine.Stop();
        }
    }

    private static string ReadAppFile(params string[] pathSegments)
    {
        var root = FindRepoRoot();
        var fullPath = Path.Combine(new[] { root, "VPNRouter.App" }.Concat(pathSegments).ToArray());
        return File.ReadAllText(fullPath);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VPNRouter.sln")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not find repository root containing VPNRouter.sln");
    }
}
