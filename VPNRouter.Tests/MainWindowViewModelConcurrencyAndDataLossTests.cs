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
}
