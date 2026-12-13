using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Automation;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Services;
using VPNRouter.App.ViewModels;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.App.Views;
using VPNRouter.Core;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class BusinessWindowTests
{
    [AvaloniaFact]
    public void SavedSuperStrictMode_DisablesOrdinaryModesButKeepsItsOwnSwitchAvailable()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, BusinessDefaultsTests.MultiServerConnection, BusinessBootstrap.ReadRules());
        settings.App.SuperStrictMode = true;
        settings.App.Language = "en";
        settings.App.BusinessServerSelectionMode = BusinessServerSelectionMode.Manual;
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var window = CreateWindow(vm, 340);
        window.Show();
        try
        {
            window.FindControl<Button>("BusinessModeMenuButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var panel = window.FindControl<Border>("BusinessModePanel")!;
            var modes = panel.GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.Equal(2, modes.Length);
            Assert.All(modes, mode => Assert.False(mode.IsEffectivelyEnabled));
            var strict = window.FindControl<CheckBox>("BusinessSuperStrictMode")!;
            Assert.True(strict.IsChecked);
            Assert.True(strict.IsEffectivelyVisible);
            Assert.True(strict.IsEffectivelyEnabled);

            var status = Assert.Single(panel.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "OS protection unverified");
            vm.SetLanguageRussianCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Защита ОС не подтверждена", status.Text);
            vm.SetLanguageEnglishCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("OS protection unverified", status.Text);
            Assert.True(strict.IsChecked);
            Assert.True(store.Load(AppPaths.ConfigYamlPath).App.SuperStrictMode);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(420)]
    [InlineData(340)]
    public void Pilot_ContainsConnectionModesAndPersistedServerChoice(int width)
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, BusinessDefaultsTests.MultiServerConnection, App.Services.BusinessBootstrap.ReadRules());
        settings.App.Language = "ru";
        settings.App.BusinessServerSelectionMode = BusinessServerSelectionMode.Manual;
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        vm.StatusText = "VPNRouter Business";
        var window = CreateWindow(vm, width);
        window.Show();
        try
        {
            var controls = window.GetVisualDescendants().ToList();
            Assert.Single(controls.OfType<Button>().Where(b => b.Command == vm.ToggleConnectionCommand));
            Assert.Empty(controls.OfType<TextBox>().Where(t => t.IsEffectivelyVisible));
            Assert.Empty(controls.OfType<TabControl>());
            Assert.DoesNotContain(controls.OfType<RadioButton>(), radio => radio.IsEffectivelyVisible);

            var menu = (Flyout)window.FindControl<Button>("BusinessMenuButton")!.Flyout!;
            var serverButton = window.FindControl<Button>("BusinessServerMenuButton")!;
            var modeButton = window.FindControl<Button>("BusinessModeMenuButton")!;
            Assert.Contains(serverButton, controls);
            Assert.Contains(modeButton, controls);
            Assert.False(menu.IsOpen);

            var serverPanel = window.FindControl<Border>("BusinessServerPanel")!;
            var modePanel = window.FindControl<Border>("BusinessModePanel")!;
            Assert.False(serverPanel.IsVisible);
            Assert.False(modePanel.IsVisible);
            serverButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(menu.IsOpen);
            Assert.True(serverPanel.IsVisible);
            Assert.False(modePanel.IsVisible);
            var selector = Assert.Single(serverPanel.GetVisualDescendants().OfType<ComboBox>());
            Assert.False(selector.IsEditable);
            Assert.Equal("BusinessServerSelector", AutomationProperties.GetAutomationId(selector));
            Assert.Equal("Сервер VPN", AutomationProperties.GetName(selector));
            Assert.Same(vm.SelectedServer, Assert.IsType<BusinessServerChoiceViewModel>(selector.SelectedItem).Server);
            Assert.Equal(2, selector.Items.Count);

            var before = store.SaveCount;
            selector.SelectedItem = selector.Items[1];
            Assert.Same(vm.Servers[1], vm.SelectedServer);
            Assert.True(store.SaveCount > before);
            Assert.Equal(BusinessDefaultsTests.ReserveName, store.Load(AppPaths.ConfigYamlPath).Vless.ActiveServer);

            vm.IsConnecting = true;
            Assert.False(selector.IsEffectivelyEnabled);
            vm.IsConnecting = false;
            vm.IsConnected = true;
            Assert.False(selector.IsEffectivelyEnabled);
            vm.IsConnected = false;
            Assert.True(selector.IsEffectivelyEnabled);
            Assert.InRange(selector.Bounds.Width, 1, width);
            Assert.DoesNotContain(serverPanel.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("192.0.2.1") == true);

            modeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(menu.IsOpen);
            Assert.False(serverPanel.IsVisible);
            Assert.True(modePanel.IsVisible);
            var modes = modePanel.GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.Equal(2, modes.Length);
            var strict = window.FindControl<CheckBox>("BusinessSuperStrictMode")!;
            Assert.True(strict.IsEffectivelyVisible);
            Assert.False(strict.IsChecked);
            Assert.Equal(Strings.SuperStrictModeLabel, window.Texts.SuperStrictLabel);
            Assert.True(vm.IsSplitTunnel);
            Assert.True(modes[0].IsChecked);
            Assert.Contains(modeButton.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text == Strings.BusinessSplit);
            modes[1].IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsSplitTunnel);
            Assert.Equal("full", store.Load(AppPaths.ConfigYamlPath).App.RoutingMode);
            Assert.Contains(modeButton.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text == Strings.BusinessFullCompact);
            vm.IsConnecting = true;
            Assert.All(modes, mode => Assert.False(mode.IsEffectivelyEnabled));
            vm.IsConnecting = false;
            vm.IsConnected = true;
            Assert.All(modes, mode => Assert.False(mode.IsEffectivelyEnabled));
            Assert.Contains(modeButton.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text == Strings.BusinessModeServiceManaged);
            vm.IsConnected = false;
            modes[0].IsChecked = true;
            Assert.True(vm.IsSplitTunnel);
            Assert.Equal("split", store.Load(AppPaths.ConfigYamlPath).App.RoutingMode);
            modeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(modePanel.IsVisible);
            var scroll = Assert.IsType<ScrollViewer>(window.Content);
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
        }
        finally { window.Close(); }
        var reloaded = store.Load(AppPaths.ConfigYamlPath);
        BusinessDefaults.Apply(reloaded, BusinessDefaultsTests.MultiServerConnection, App.Services.BusinessBootstrap.ReadRules());
        Assert.Equal(BusinessDefaultsTests.ReserveName, reloaded.Vless.ActiveServer);
        // All data is synthetic. No running desktop or live connection is captured.
        using var captureVm = new MainWindowViewModel(store);
        captureVm.StatusText = "VPNRouter Business";
        ScreenshotHelper.Capture(CreateWindow(captureVm, width), $"business-{width}");
    }

    [AvaloniaFact]
    public async Task HomeServerPanel_ReturnsToAutomaticOrKeepsThePickedServer()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, BusinessDefaultsTests.MultiServerConnection,
            BusinessBootstrap.ReadRules());
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store, null, null, null,
            businessBootstrap: static (_, _) => null)
        {
            ExternalTunnelOwned = static () => false,
        };
        vm.BusinessServerVerifier = (_, _, _) =>
            Task.FromResult(new DeepVerifyResult(true, 12, null, null));
        var window = CreateWindow(vm);
        window.Show();
        try
        {
            window.OpenServerPanel();
            var serverPanel = window.FindControl<Border>("BusinessServerPanel")!;
            var check = serverPanel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => AutomationProperties.GetAutomationId(box) == "BusinessAutoSelect");
            Assert.True(check.IsChecked);
            Assert.Equal(BusinessServerSelectionMode.Automatic,
                store.Load(AppPaths.ConfigYamlPath).App.BusinessServerSelectionMode);

            check.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(BusinessServerSelectionMode.Manual,
                store.Load(AppPaths.ConfigYamlPath).App.BusinessServerSelectionMode);

            check.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            await vm.WaitForBusinessAutoSelectionAsync(TestContext.Current.CancellationToken);
            Assert.Equal(BusinessServerSelectionMode.Automatic,
                store.Load(AppPaths.ConfigYamlPath).App.BusinessServerSelectionMode);

            var selector = window.FindControl<ComboBox>("BusinessServerSelector")!;
            var saved = vm.SelectedServer;
            Assert.Null(selector.SelectedItem);
            selector.SelectedItem = selector.Items.Cast<BusinessServerChoiceViewModel>()
                .Single(choice => ReferenceEquals(choice.Server, saved));
            Dispatcher.UIThread.RunJobs();
            Assert.Same(saved, vm.SelectedServer);
            Assert.False(check.IsChecked);
            Assert.Equal(BusinessServerSelectionMode.Manual,
                store.Load(AppPaths.ConfigYamlPath).App.BusinessServerSelectionMode);
            check.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Null(selector.SelectedItem);
            selector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.False(check.IsChecked);
            Assert.Equal(BusinessDefaultsTests.ReserveName, vm.SelectedServer?.Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ServerSelection_RejectsForeignRowsAndBusyChanges()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, BusinessDefaultsTests.MultiServerConnection, App.Services.BusinessBootstrap.ReadRules());
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var original = vm.SelectedServer;
        var before = store.SaveCount;

        vm.SelectBusinessServer(new ServerViewModel(new VlessServerEntry { Name = "Foreign", Server = "192.0.2.99" }));
        vm.SelectBusinessServer(null);
        vm.IsConnecting = true;
        vm.SelectBusinessServer(vm.Servers[1]);
        vm.IsConnecting = false;
        vm.IsConnected = true;
        vm.SelectBusinessServer(vm.Servers[1]);

        Assert.Same(original, vm.SelectedServer);
        Assert.Equal(before, store.SaveCount);
        vm.IsConnected = false;
    }

    [AvaloniaFact]
    public void Selector_OffersOneNodePerHostAndRetainsBackingVariants()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, BusinessDefaultsTests.SiblingConnection, App.Services.BusinessBootstrap.ReadRules());
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var window = CreateWindow(vm);
        window.Show();
        try
        {
            window.OpenServerPanel();
            var selector = window.FindControl<ComboBox>("BusinessServerSelector")!;
            Assert.Equal(4, vm.Servers.Count);
            Assert.Equal(new[] { "Primary", "Reserve" }, selector.Items.Cast<BusinessServerChoiceViewModel>().Select(s => s.DisplayName));
            selector.SelectedIndex = 1;
            Assert.Equal("Reserve", vm.SelectedServer?.Name);
            Assert.Equal("Reserve", store.Load(AppPaths.ConfigYamlPath).Vless.ActiveServer);
            vm.SelectBusinessServer(vm.Servers[3]);
            Assert.Equal("Reserve", vm.SelectedServer?.Name);
        }
        finally { window.Close(); }
    }

    private static BusinessWindow CreateWindow(MainWindowViewModel vm, int width = 420) =>
        new(static (_, _) => Task.FromResult(ServerProbeResult.Unknown)) { DataContext = vm, Width = width };

    [AvaloniaFact]
    public void FailedConnect_ShowsErrorPillAndEmphasizesRepair()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, BusinessDefaultsTests.MultiServerConnection,
            App.Services.BusinessBootstrap.ReadRules());
        settings.App.Language = "ru";
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var window = CreateWindow(vm);
        window.Show();
        try
        {
            vm.StatusText = $"{Strings.FailedStartVpn} synthetic";
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var pill = window.FindControl<Border>("BusinessStatusPill")!;
            Assert.Contains("error", pill.Classes);
            var repair = window.FindControl<Button>("BusinessRepairButton")!;
            Assert.Contains("business-outline", repair.Classes);
            Assert.DoesNotContain("business-ghost", repair.Classes);

            vm.IsConnecting = true;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.DoesNotContain("error", pill.Classes);
            Assert.Contains("busy", pill.Classes);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ActiveTunnelSummary_UsesTheSuccessTag()
    {
        var store = new InMemorySettingsStore();
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, BusinessDefaultsTests.MultiServerConnection,
            App.Services.BusinessBootstrap.ReadRules());
        settings.App.Language = "ru";
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        var window = CreateWindow(vm);
        window.Show();
        try
        {
            vm.IsConnected = true;
            vm.SetBusinessConnectedServerName("Synthetic active");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Assert.True(window.Texts.IsServerSummaryActive);
            var summary = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => AutomationProperties.GetAutomationId(text) == "BusinessServerSummary"));
            Assert.Contains("active-tag", summary.Classes);
            Assert.DoesNotContain("warn-tag", summary.Classes);

            vm.SetBusinessConnectedServerName(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.Texts.IsServerSummaryActive);
            Assert.Equal(Strings.BusinessModeServiceManaged, window.Texts.ModeSummary);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ServerSelection_WriteFailureKeepsWindowUsableAndReportsGenericError()
    {
        var store = new RejectingSettingsStore();
        var settings = new AppSettings();
        BusinessDefaults.Apply(settings, BusinessDefaultsTests.MultiServerConnection, App.Services.BusinessBootstrap.ReadRules());
        store.Save(settings, AppPaths.ConfigYamlPath);
        using var vm = new MainWindowViewModel(store);
        store.RejectWrites = true;

        var error = Record.Exception(() => vm.SelectBusinessServer(vm.Servers[1]));

        Assert.Null(error);
        Assert.Same(vm.Servers[1], vm.SelectedServer);
        Assert.Equal(Core.Localization.Strings.BusinessServerSaveFailed, vm.StatusText);
        Assert.DoesNotContain("synthetic-write-failure", vm.StatusText);
    }

    private sealed class RejectingSettingsStore : ISettingsStore
    {
        private readonly InMemorySettingsStore inner = new();
        public bool RejectWrites { get; set; }
        public AppSettings Load(string? path = null) => inner.Load(path);
        public void Save(AppSettings settings, string? path = null)
        {
            if (RejectWrites) throw new UnauthorizedAccessException("synthetic-write-failure");
            inner.Save(settings, path);
        }
        public string? ResetToDefaults(string? path = null) => inner.ResetToDefaults(path);
        public string? ConsumeRecoveryNotice() => inner.ConsumeRecoveryNotice();
        public (int Count, string AtUtc) ConsumePlaceholderPruneNotice(AppSettings settings) => inner.ConsumePlaceholderPruneNotice(settings);
        public void StartWatching(string? path = null, Action<AppSettings>? onReload = null) => inner.StartWatching(path, onReload);
        public void StopWatching() => inner.StopWatching();
    }
}
