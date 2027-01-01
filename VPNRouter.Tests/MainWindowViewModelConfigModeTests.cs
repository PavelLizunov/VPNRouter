using System.Collections.Generic;
using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class MainWindowViewModelConfigModeTests
{
    private const string Incoming = """{"outbounds":[{"type":"socks","tag":"proxy","server":"192.0.2.41","server_port":1080}]}""";
    private static readonly string Original = Incoming.Replace("192.0.2.41", "192.0.2.40");

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void JsonWriteRefusalLeavesRowsSourceAndRecoveryIntact(bool safe)
    {
        var previous = AppPaths.DataDir;
        var wasSafe = SafeMode.Enabled;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            AppPaths.OverrideDataDir(folder.FullName);
            var source = Path.Combine(folder.FullName, "added.json");
            File.WriteAllText(source, Incoming);
            var active = CustomConfigInjector.GetProgramDataPath("previous");
            var recovery = CustomConfigInjector.GetAcceptedImportPath(active, "previous");
            CustomConfigInjector.WriteImportCopy(active, Original);
            CustomConfigInjector.WriteImportCopy(recovery, Original);
            var settings = new AppSettings();
            settings.App.ConfigMode = "custom";
            settings.App.ActiveCustomConfig = "previous";
            settings.App.CustomConfigs = [new() { Name = "previous", Path = active }];
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = new MainWindowViewModel(store);
            var selected = Assert.Single(vm.CustomConfigs);
            int saves = store.SaveCount;
            SafeMode.Enabled = safe;
            store.FailSaves = !safe;
            vm.ImportValidatedCustomConfig(source);
            var message = safe ? Core.Localization.Strings.JsonProfileWriteSkipped : Core.Localization.Strings.JsonProfileWriteFailed;
            Assert.Equal(message, vm.StatusText);
            Assert.False(File.Exists(CustomConfigInjector.GetProgramDataPath("added")));
            Assert.Same(selected, vm.SelectedCustomConfig);
            vm.RemoveCustomConfigCommand.Execute(null);
            Assert.Equal(message, vm.StatusText);
            Assert.Same(selected, Assert.Single(vm.CustomConfigs));
            Assert.True(selected.IsActive);
            Assert.Equal(saves, store.SaveCount);
            Assert.Equal(active, Assert.Single(store.Load(AppPaths.ConfigYamlPath).App.CustomConfigs).Path);
            Assert.Equal(Original, File.ReadAllText(recovery));
            Assert.Equal(Original, File.ReadAllText(active));
            Assert.Equal(Incoming, File.ReadAllText(source));
            SafeMode.Enabled = false;
            store.FailSaves = false;
            vm.RemoveCustomConfigCommand.Execute(null);
            Assert.Empty(vm.CustomConfigs);
            Assert.Null(vm.SelectedCustomConfig);
            Assert.False(File.Exists(recovery));
            Assert.Equal("generated", store.Load(AppPaths.ConfigYamlPath).App.ConfigMode);
            Assert.Equal(Original, File.ReadAllText(active));
        }
        finally
        {
            SafeMode.Enabled = wasSafe;
            AppPaths.OverrideDataDir(previous);
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void JsonImportUsesTheValidatedDocumentAndRefusesLateChanges()
    {
        var previous = AppPaths.DataDir;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            AppPaths.OverrideDataDir(folder.FullName);
            var source = Path.Combine(folder.FullName, "pick.json");
            File.WriteAllText(source, Incoming);
            var destination = CustomConfigInjector.GetProgramDataPath("pick");
            var store = new InMemorySettingsStore();
            store.Save(new AppSettings(), AppPaths.ConfigYamlPath);
            using var vm = new MainWindowViewModel(store);
            store.BeforeConditionalPublish = () => vm.IsConnecting = true;
            vm.ImportValidatedCustomConfig(source);
            Assert.Empty(vm.CustomConfigs);
            Assert.False(File.Exists(destination));
            Assert.Equal(Core.Localization.Strings.JsonProfileChanged, vm.StatusText);
            vm.IsConnecting = false;
            store.BeforeConditionalPublish = null;
            vm.ImportValidatedCustomConfig(source, Original);
            Assert.Equal(Original, File.ReadAllText(destination));
            Assert.Equal(Incoming, File.ReadAllText(source));
            var first = Assert.Single(vm.CustomConfigs);
            Assert.True(first.IsActive);
            vm.ImportValidatedCustomConfig(Path.Combine(folder.FullName, "next.json"), Incoming);
            var second = vm.CustomConfigs[1];
            store.FailSaves = true;
            vm.SetActiveCustomConfigCommand.Execute(second);
            Assert.True(first.IsActive);
            Assert.False(second.IsActive);
            Assert.Equal("pick", store.Load(AppPaths.ConfigYamlPath).App.ActiveCustomConfig);
            store.FailSaves = false;
            store.BeforeConditionalPublish = () => vm.SelectedCustomConfig = first;
            vm.RemoveCustomConfigCommand.Execute(null);
            Assert.Equal(Core.Localization.Strings.JsonProfileChanged, vm.StatusText);
            Assert.Equal(2, vm.CustomConfigs.Count);
            Assert.Equal(2, store.Load(AppPaths.ConfigYamlPath).App.CustomConfigs.Count);
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData("original.json")]
    [InlineData("IMPORT.json")]
    [InlineData("custom-vault.json")]
    public void ImportPreservesLegacyRouteUntilExplicitSelection(string legacyFile)
    {
        var previous = AppPaths.DataDir;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            AppPaths.OverrideDataDir(folder.FullName);
            var legacy = Path.Combine(AppPaths.ConfigDir, legacyFile);
            var source = Path.Combine(folder.FullName, "import.json");
            CustomConfigInjector.WriteImportCopy(legacy, Original);
            File.WriteAllText(source, Incoming);
            var settings = new AppSettings();
            settings.App.ConfigMode = "custom";
            settings.App.CustomConfig = legacy;
            var original = VpnEngine.ResolveCustomConfigFiles(settings);
            var accepted = Assert.IsType<string>(original.AcceptedPath);
            CustomConfigInjector.WriteImportCopy(accepted, Original);
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            var imported = CustomConfigInjector.GetProgramDataPath("import");
            using (var vm = new MainWindowViewModel(store))
            {
                vm.ImportValidatedCustomConfig(source);
                Assert.Equal(legacy, Assert.Single(vm.CustomConfigs, row => row.IsActive).Path);
                vm.SaveSettingsFromChild();
            }

            var saved = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
            Assert.Equal("custom", saved.App.ConfigMode);
            Assert.Empty(saved.App.CustomConfig);
            Assert.Equal(original, VpnEngine.ResolveCustomConfigFiles(saved));
            Assert.Equal(accepted, VpnEngine.ResolveCustomConfigFiles(saved, preferAccepted: true).SourcePath);
            store.Save(saved, AppPaths.ConfigYamlPath);
            using var reopened = new MainWindowViewModel(store);
            // Re-import under the same name and under an alias of the registered file.
            File.WriteAllText(source, Original);
            reopened.ImportValidatedCustomConfig(source);
            Assert.Equal(Incoming, File.ReadAllText(imported));
            if (legacyFile == "custom-vault.json")
            {
                var alias = Path.Combine(folder.FullName, "vault.json");
                File.WriteAllText(alias, Incoming);
                reopened.ImportValidatedCustomConfig(alias);
                Assert.Equal(Original, File.ReadAllText(legacy));
            }
            Assert.Equal(2, reopened.CustomConfigs.Count);
            var choice = Assert.Single(reopened.CustomConfigs, row => row.Path == imported);
            reopened.SelectedCustomConfig = choice;
            reopened.SaveSettingsFromChild();
            Assert.Equal(original, VpnEngine.ResolveCustomConfigFiles(store.Load(AppPaths.ConfigYamlPath)));
            reopened.SetActiveCustomConfigCommand.Execute(choice);
            Assert.Equal(imported, VpnEngine.ResolveCustomConfigPath(store.Load(AppPaths.ConfigYamlPath)));
            File.Delete(imported);
            Assert.False(File.Exists(VpnEngine.ResolveCustomConfigPath(store.Load(AppPaths.ConfigYamlPath))));
            CustomConfigInjector.WriteImportCopy(imported, Incoming);

            reopened.SelectedCustomConfig = Assert.Single(reopened.CustomConfigs, row => row.Path == legacy);
            reopened.RemoveCustomConfigCommand.Execute(null);
            Assert.Empty(store.Load(AppPaths.ConfigYamlPath).App.CustomConfig);
            Assert.False(File.Exists(accepted));
            Assert.Equal(Original, File.ReadAllText(legacy));
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportKeepsOccupiedCopiesAndCanReimportAfterRemoval(bool missingTarget)
    {
        var previous = AppPaths.DataDir;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            AppPaths.OverrideDataDir(folder.FullName);
            var target = CustomConfigInjector.GetProgramDataPath("vault");
            var original = Path.Combine(folder.FullName, "active.json");
            var source = Path.Combine(folder.FullName, "vault.json");
            var next = CustomConfigInjector.GetProgramDataPath("vault (1)");
            CustomConfigInjector.WriteImportCopy(next, Original);
            if (!missingTarget) File.WriteAllText(target, Original);
            if (!OperatingSystem.IsWindows()) File.CreateSymbolicLink(original, target);
            else if (missingTarget)
                CustomConfigInjector.WriteImportCopy(CustomConfigInjector.GetAcceptedImportPath(target, "vault"), Original);
            else File.WriteAllText(original, Original);
            File.WriteAllText(source, Incoming);
            var settings = new AppSettings();
            settings.App.ConfigMode = "custom";
            settings.App.CustomConfigs = [new() { Name = "active", Path = original }];
            var accepted = CustomConfigInjector.GetAcceptedImportPath(original, "active");
            CustomConfigInjector.WriteImportCopy(accepted, Original);
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using (var vm = new MainWindowViewModel(store))
                vm.ImportValidatedCustomConfig(source);

            Assert.Equal(!missingTarget, File.Exists(target));
            var saved = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
            Assert.Equal("active", saved.App.ActiveCustomConfig);
            Assert.Equal(Original, File.ReadAllText(VpnEngine.ResolveCustomConfigFiles(saved, preferAccepted: missingTarget).SourcePath));
            Assert.Equal(Original, File.ReadAllText(accepted));
            Assert.Equal(Original, File.ReadAllText(next));
            store.Save(saved, AppPaths.ConfigYamlPath);
            using var reopened = new MainWindowViewModel(store);
            var added = Assert.Single(reopened.CustomConfigs, row => !row.IsActive);
            Assert.Equal("vault (2)", added.Name);
            reopened.SetActiveCustomConfigCommand.Execute(added);
            Assert.Equal(Incoming, File.ReadAllText(VpnEngine.ResolveCustomConfigPath(store.Load(AppPaths.ConfigYamlPath))));
            reopened.SelectedCustomConfig = added;
            reopened.RemoveCustomConfigCommand.Execute(null);
            reopened.ImportValidatedCustomConfig(source);
            Assert.Equal("active", store.Load(AppPaths.ConfigYamlPath).App.ActiveCustomConfig);
            Assert.Equal(Original, File.ReadAllText(accepted));
            Assert.Equal("vault (3)", Assert.Single(reopened.CustomConfigs, row => !row.IsActive).Name);

            // A second writer can win the race after the name was chosen.
            Assert.ThrowsAny<IOException>(() => CustomConfigInjector.CopyToProgramData(source, "vault (1)"));
            Assert.Equal(Original, File.ReadAllText(next));
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstImportActivatesOnlyWithoutALegacyFileAtTheDestination(bool occupied)
    {
        var previous = AppPaths.DataDir;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            AppPaths.OverrideDataDir(folder.FullName);
            var source = Path.Combine(folder.FullName, "first.json");
            var destination = CustomConfigInjector.GetProgramDataPath("first");
            File.WriteAllText(source, Incoming);
            var settings = new AppSettings();
            if (occupied)
            {
                settings.App.ConfigMode = "custom";
                settings.App.CustomConfig = destination;
                CustomConfigInjector.WriteImportCopy(destination, Original);
            }
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = new MainWindowViewModel(store);

            vm.ImportValidatedCustomConfig(source);

            var saved = SettingsLoader.Copy(store.Load(AppPaths.ConfigYamlPath));
            Assert.Equal("custom", saved.App.ConfigMode);
            Assert.Equal(destination, VpnEngine.ResolveCustomConfigPath(saved));
            Assert.Equal(occupied ? Original : Incoming, File.ReadAllText(destination));
            if (occupied) Assert.Empty(saved.App.CustomConfigs);
            else Assert.Equal("first", saved.App.ActiveCustomConfig);
        }
        finally
        {
            AppPaths.OverrideDataDir(previous);
            folder.Delete(recursive: true);
        }
    }

    private static InMemorySettingsStore StoreWithSubscriptionAndForgottenLink()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Subscriptions = new List<SubscriptionEntry>
        {
            new()
            {
                Name = "simple", Url = "https://sub.example/c/1", Enabled = true,
                Servers = new List<VlessServerEntry> { new() { Name = "Sweden VLESS ~ninitux", Server = "155.4.244.204", Port = 443 } },
            },
        };
        settings.App.ActiveSubscriptionServer = "Sweden VLESS ~ninitux";
        settings.Vless.Servers = new List<VlessServerEntry> { new() { Name = "", Server = "130.94.0.171", Port = 443 } };
        var store = new InMemorySettingsStore();
        store.Save(settings, AppPaths.ConfigYamlPath);
        return store;
    }

    [Fact]
    public void RoutingChangeOnTheHomeScreen_KeepsTheSubscription_EvenWhenTheLastAdvancedTabWasServers()
    {
        var store = StoreWithSubscriptionAndForgottenLink();
        using var vm = new MainWindowViewModel(store);
        vm.IsSimpleMode = true;
        vm.IsSubscribeMode = false;
        vm.IsVlessMode = true;

        vm.IsSplitTunnel = !vm.IsSplitTunnel;

        Assert.Equal("subscribe", store.Load(AppPaths.ConfigYamlPath).App.ConfigMode);
    }

    [Fact]
    public void HomeCard_WithASubscription_NamesTheSubscriptionKind_NotTheForgottenLink()
    {
        var store = StoreWithSubscriptionAndForgottenLink();
        using var vm = new MainWindowViewModel(store);

        Assert.Contains(VPNRouter.App.Localization.Strings.SmpKindSubscription, vm.SmpConfigKind);
        Assert.DoesNotContain("130.94.0.171", vm.SmpConfigName);
    }
}
