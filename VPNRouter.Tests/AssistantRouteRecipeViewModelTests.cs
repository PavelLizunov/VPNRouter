using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class AssistantRouteRecipeViewModelTests
{
    [AvaloniaFact]
    public async Task Games_recipe_saves_mode_and_exact_list_and_undo_restores_them()
    {
        using var scope = new Scope();
        var settings = NewSettings();
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantGameDetectionSupported = true,
            ReadAssistantGameProcesses = _ => ["GameB.exe", "gameA.exe", "GameA.exe", "OldGame.exe"],
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            string? preview = null;
            string result = await vm.RunAssistantGoalAsync("пустить все игры вне впн", window, panel,
                (description, _) =>
                {
                    preview = description;
                    return Task.FromResult(true);
                }, default);

            Assert.Equal(Strings.AssistantGamesSaved, result);
            Assert.NotNull(preview);
            Assert.Contains("gameA.exe, GameB.exe", preview);
            Assert.Contains("Все, кроме выбранных", preview);

            var saved = SettingsLoader.Load(AppPaths.ConfigYamlPath);
            Assert.Equal("split", saved.App.RoutingMode);
            Assert.Equal("exclude", saved.App.RoutingAppsMode);
            Assert.Equal(new[] { "OldGame.exe", "gameA.exe", "GameB.exe" }, saved.App.RoutingAppsExclude);
            Assert.Equal(new[] { "firefox.exe" }, saved.App.RoutingAppsInclude);
            Assert.False(saved.App.BypassRussianTraffic);
            Assert.True(vm.HasAssistantUndo);
            Assert.Contains(vm.BypassAppGroups.SelectMany(group => group.Apps),
                app => app.ProcessName == "gameA.exe" && app.IsChecked);

            Assert.Equal(Strings.AssistantUndone, await vm.UndoAssistantGoalAsync(default));
            var restored = SettingsLoader.Load(AppPaths.ConfigYamlPath);
            Assert.Equal("include", restored.App.RoutingAppsMode);
            Assert.Equal(new[] { "OldGame.exe" }, restored.App.RoutingAppsExclude);
            Assert.Equal(new[] { "firefox.exe" }, restored.App.RoutingAppsInclude);
            Assert.False(vm.HasAssistantUndo);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Games_recipe_decline_changes_nothing()
    {
        using var scope = new Scope();
        var settings = NewSettings();
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        string original = File.ReadAllText(AppPaths.ConfigYamlPath);
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantGameDetectionSupported = true,
            ReadAssistantGameProcesses = _ => ["GameA.exe"],
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            Assert.Equal(Strings.AssistantNoChanges, await vm.RunAssistantGoalAsync(
                "Route all games directly", window, panel, (_, _) => Task.FromResult(false), default));
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(vm.HasAssistantUndo);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Games_recipe_cancellation_changes_nothing()
    {
        using var scope = new Scope();
        var settings = NewSettings();
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        string original = File.ReadAllText(AppPaths.ConfigYamlPath);
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantGameDetectionSupported = true,
            ReadAssistantGameProcesses = _ => ["GameA.exe"],
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            using var abort = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => vm.RunAssistantGoalAsync(
                "пустить все игры вне впн", window, panel, (_, _) =>
                {
                    abort.Cancel();
                    return Task.FromResult(true);
                }, abort.Token));
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(vm.HasAssistantUndo);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Games_recipe_reports_missing_inventory_or_scan_failure_without_a_confirmation(bool scanFailed)
    {
        using var scope = new Scope();
        var settings = NewSettings();
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        string original = File.ReadAllText(AppPaths.ConfigYamlPath);
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantGameDetectionSupported = true,
            ReadAssistantGameProcesses = _ => scanFailed ? throw new IOException() : [],
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            Assert.Equal(scanFailed ? Strings.AssistantGamesScanFailed : Strings.AssistantGamesNotFound, await vm.RunAssistantGoalAsync(
                "send all games outside the VPN", window, panel, UnexpectedConfirmation, default));
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(vm.HasAssistantUndo);
        }
        finally { window.Close(); }

        using var unsupported = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantGameDetectionSupported = false,
            ReadAssistantGameProcesses = _ =>
                throw new InvalidOperationException("Unsupported platforms must not scan."),
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var unsupportedPanel = new AssistantSetupPanel { DataContext = unsupported };
        var unsupportedWindow = new Window { Content = unsupportedPanel };
        unsupportedWindow.Show();
        try
        {
            Assert.Equal(Strings.AssistantGamesPlatformUnsupported, await unsupported.RunAssistantGoalAsync(
                "send all games outside the VPN", unsupportedWindow, unsupportedPanel, UnexpectedConfirmation, default));
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(unsupported.HasAssistantUndo);
        }
        finally { unsupportedWindow.Close(); }
    }

    [AvaloniaFact]
    public async Task Relevant_conflicts_and_unsupported_config_mode_block_before_confirmation()
    {
        using var scope = new Scope();
        var settings = NewSettings();
        settings.App.CustomRules = [new CustomRule { Action = "proxy", Type = "domain", Value = "example.com" }];
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        string original = File.ReadAllText(AppPaths.ConfigYamlPath);
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantGameDetectionSupported = true,
            ReadAssistantGameProcesses = _ => ["GameA.exe"],
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            Assert.Equal(Strings.AssistantRuleConflict, await vm.RunAssistantGoalAsync(
                "пустить все игры вне впн", window, panel, UnexpectedConfirmation, default));
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));

            var customConfig = NewSettings();
            customConfig.App.ConfigMode = "custom";
            SettingsLoader.Save(customConfig, AppPaths.ConfigYamlPath);
            original = File.ReadAllText(AppPaths.ConfigYamlPath);
            Assert.Equal(Strings.AssistantRecipeConfigMode, await vm.RunAssistantGoalAsync(
                "сделать ру сайты вне впн", window, panel, UnexpectedConfirmation, default));
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(vm.HasAssistantUndo);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Ambiguous_text_keeps_the_existing_hint_path_and_changes_nothing()
    {
        using var scope = new Scope();
        var settings = NewSettings();
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        string original = File.ReadAllText(AppPaths.ConfigYamlPath);
        int calls = 0;
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            StepAssistantAsync = (_, _, _, _, _) =>
            {
                calls++;
                return Task.FromResult(new AssistantStep(AssistantStepStatus.Clarify));
            },
        };
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            Assert.Equal(Strings.AssistantSingleCommand, await vm.RunAssistantGoalAsync(
                "Route all games directly and connect the VPN", window, panel, UnexpectedConfirmation, default));
            Assert.Equal(1, calls);
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(vm.HasAssistantUndo);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Russian_sites_recipe_changes_only_the_bypass_and_undo_restores_it()
    {
        using var scope = new Scope();
        var settings = NewSettings();
        settings.App.RoutingMode = "full";
        settings.App.RoutingAppsInclude = ["firefox.exe"];
        settings.App.RoutingAppsExclude = ["OldGame.exe"];
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantRuRuleSetAvailable = () => true,
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            string? preview = null;
            string result = await vm.RunAssistantGoalAsync("сделать ру сайты вне впн", window, panel,
                (description, _) =>
                {
                    preview = description;
                    return Task.FromResult(true);
                }, default);

            Assert.Equal(Strings.AssistantRuSaved, result);
            Assert.NotNull(preview);
            Assert.Contains(".ru, .su, .рф", preview);
            Assert.Contains("Остальной трафик", preview);

            var saved = SettingsLoader.Load(AppPaths.ConfigYamlPath);
            Assert.True(saved.App.BypassRussianTraffic);
            Assert.Equal("full", saved.App.RoutingMode);
            Assert.Equal(new[] { "OldGame.exe" }, saved.App.RoutingAppsExclude);
            Assert.Equal(new[] { "firefox.exe" }, saved.App.RoutingAppsInclude);
            Assert.True(vm.HasAssistantUndo);

            Assert.Equal(Strings.AssistantUndone, await vm.UndoAssistantGoalAsync(default));
            Assert.False(SettingsLoader.Load(AppPaths.ConfigYamlPath).App.BypassRussianTraffic);
            Assert.False(vm.HasAssistantUndo);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Russian_sites_recipe_reports_an_already_enabled_bypass_without_changes()
    {
        using var scope = new Scope();
        var settings = NewSettings();
        settings.App.BypassRussianTraffic = true;
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        string original = File.ReadAllText(AppPaths.ConfigYamlPath);
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantRuRuleSetAvailable = () => true,
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            Assert.Equal(Strings.AssistantRuAlreadyOn, await vm.RunAssistantGoalAsync(
                "enable the russian traffic bypass", window, panel, UnexpectedConfirmation, default));
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(vm.HasAssistantUndo);
        }
        finally { window.Close(); }

        using var pendingVm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantRuRuleSetAvailable = () => false,
            StepAssistantAsync = (_, _, _, _, _) =>
                throw new InvalidOperationException("Local recipes must not call the provider."),
        };
        var pendingPanel = new AssistantSetupPanel { DataContext = pendingVm };
        var pendingWindow = new Window { Content = pendingPanel };
        pendingWindow.Show();
        try
        {
            Assert.Equal(Strings.AssistantRuRuleSetsPending, await pendingVm.RunAssistantGoalAsync(
                "сделать ру сайты вне впн", pendingWindow, pendingPanel, UnexpectedConfirmation, default));
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(pendingVm.HasAssistantUndo);
        }
        finally { pendingWindow.Close(); }
    }

    [AvaloniaFact]
    public async Task Connected_regional_retry_downloads_only_after_confirmation_and_keeps_the_session_on_failure()
    {
        using var scope = new Scope();
        var settings = NewSettings();
        settings.App.BypassRussianTraffic = true;
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        int downloads = 0;
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantRuRuleSetAvailable = () => false,
            EnsureAssistantRuRuleSetsAsync = _ => { downloads++; return Task.FromResult(false); },
            StepAssistantAsync = (_, _, _, _, _) => throw new InvalidOperationException("Unexpected provider call."),
        };
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var engine = Assert.IsType<VpnEngine>(typeof(MainWindowViewModel).GetField("_engine", fields)!.GetValue(vm));
        using var manager = new SingBoxManager(new SingBoxSettings(), http: new FakeHttpClient(), runner: new FakeProcessRunner());
        var handle = new FakeProcessHandle();
        var handleField = typeof(SingBoxManager).GetField("_handle", fields)!;
        var managerField = typeof(VpnEngine).GetField("_singBox", fields)!;
        var session = new AcceptedTunnelInfo(settings, """{"route":{"final":"proxy","rules":[]}}""", "", null,
            new Dictionary<string, VlessServerEntry>());
        handleField.SetValue(manager, handle);
        managerField.SetValue(engine, manager);
        engine.CommitTunnelInfo(session);
        var panel = new AssistantSetupPanel { DataContext = vm };
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            var original = File.ReadAllText(AppPaths.ConfigYamlPath);
            var result = await vm.RunAssistantGoalAsync("сделать ру сайты вне впн", window, panel, (preview, _) =>
            {
                Assert.Equal(0, downloads);
                Assert.Contains(Strings.AssistantRecipeRestartNotice, preview);
                return Task.FromResult(true);
            }, default);
            Assert.Equal(Strings.AssistantRuRuleSetsMissing, result);
            Assert.Equal(1, downloads);
            Assert.Same(session, engine.AcceptedTunnel);
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.False(handle.HasExited);
            Assert.False(vm.HasAssistantUndo);
        }
        finally
        {
            managerField.SetValue(engine, null);
            handleField.SetValue(manager, null);
            handle.Dispose();
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("Хочу, чтобы игры шли мимо VPN", "games", 380, 660)]
    [InlineData("Хочу, чтобы игры шли мимо VPN", "games", 520, 820)]
    [InlineData("Сделать ру сайты вне впн", "russia", 380, 520)]
    public async Task Home_accepts_free_text_and_previews_the_actual_change(string goal, string scenario, int width, int height)
    {
        using var scope = new Scope();
        var settings = NewSettings();
        settings.App.UiMode = "simple";
        settings.App.RoutingAppsExclude = [];
        settings.App.Subscriptions[0].Servers = [new() { Name = "Stockholm", Server = "test.invalid", Port = 443, Security = "none", Uuid = Guid.Empty.ToString() }];
        SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
        var games = Enumerable.Range(1, 48).Select(index => $"synthetic-steam-game-{index}.exe").Prepend("game.exe").ToArray();
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
        {
            IsAssistantGameDetectionSupported = true,
            ReadAssistantGameProcesses = _ => games,
            IsAssistantRuRuleSetAvailable = () => false,
            StepAssistantAsync = (_, _, _, _, _) => throw new InvalidOperationException("Unexpected provider call."),
        };
        var page = new SimplePage { DataContext = vm };
        var window = new Window { Content = page, Width = width, Height = height, RequestedThemeVariant = ThemeVariant.Light };
        window.Show();
        try
        {
            var panel = page.FindControl<AssistantSetupPanel>("SetupAssistant")!;
            var launcher = page.FindControl<Button>("OpenAssistant")!;
            var input = panel.FindControl<TextBox>("AssistantGoal")!;
            var confirm = panel.FindControl<Button>("ConfirmAssistant")!;
            var cancel = panel.FindControl<Button>("CancelAssistant")!;
            var status = panel.FindControl<TextBlock>("AssistantStatus")!;
            var undo = panel.FindControl<Button>("UndoAssistant")!;
            var scroll = panel.FindControl<ScrollViewer>("AssistantBodyScroll")!;
            var original = File.ReadAllText(AppPaths.ConfigYamlPath);
            var notice = panel.FindControl<TextBlock>("AssistantNotice")!;
            Assert.False(page.FindControl<Grid>("AssistantOverlay")!.IsVisible);
            Assert.False(input.IsAttachedToVisualTree() && input.IsEffectivelyVisible);
            Assert.False(input.Focus());
            launcher.BringIntoView();
            Click(launcher);
            if (scenario == "games")
            {
                Capture($"interaction-assistant-diagnostics-{width}-ru");
                scroll.ScrollToEnd();
                Capture($"interaction-assistant-repair-{width}-ru");
            }
            Click(panel.FindControl<ListBoxItem>("AssistantSettingsTab")!);
            Assert.True(input.IsAttachedToVisualTree());
            Assert.True(input.IsEffectivelyVisible);
            Assert.Equal(Strings.AssistantGoalExample, input.PlaceholderText);
            if (scenario == "games") Capture($"interaction-assistant-empty-{width}-ru");
            input.Text = "Как настроить VPN?";
            Assert.Equal(Strings.AssistantDataNotice, notice.Text);
            Assert.Equal(notice.Text, AutomationProperties.GetHelpText(input));
            input.Focus();
            input.Text = goal;
            Assert.Equal(Strings.AssistantLocalNotice, notice.Text);
            Assert.Equal(notice.Text, AutomationProperties.GetHelpText(input));
            var send = panel.FindControl<Button>("RunAssistant")!;
            if (scenario == "games") Click(send);
            else
            {
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            }
            await WaitFor(() => confirm.IsEffectivelyVisible, status);
            if (scenario == "games")
            {
                Click(panel.FindControl<TextBlock>("AssistantHeading")!);
                Assert.True(confirm.IsEffectivelyVisible);
                Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
                var scrim = page.FindControl<Border>("AssistantScrim")!;
                var hero = page.FindControl<StackPanel>("SimpleHero")!;
                var outside = Center(hero);
                foreach (var decline in new[] { outside, Center(panel.FindControl<Button>("CloseAssistant")!) })
                {
                    if (decline == outside) Assert.Same(scrim, window.InputHitTest(decline));
                    ClickAt(decline);
                    await WaitFor(() => send.IsEffectivelyEnabled, status);
                    Assert.True(panel.IsEffectivelyVisible);
                    Assert.False(confirm.IsEffectivelyVisible);
                    Assert.Equal(Strings.AssistantNoChanges, status.Text);
                    Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
                    Assert.False(vm.HasAssistantUndo);
                    send.BringIntoView();
                    Click(send);
                    await WaitFor(() => confirm.IsEffectivelyVisible, status);
                }
            }
            Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
            Assert.Contains(scenario == "games" ? "game.exe" : ".ru, .su, .рф", status.Text);
            Assert.Equal("Применить", confirm.Content);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(cancel.IsFocused);
            if (scenario == "games")
            {
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                Assert.True(scroll.Offset.Y > 0);
                var start = status.TranslatePoint(default, scroll)!.Value.Y;
                Assert.InRange(start, -1, 16);
            }
            Capture($"simple-home-assistant-{scenario}-preview-ru-{width}");
            var before = Center(confirm);
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(before, Center(confirm));
            var end = scroll.TranslatePoint(new Point(0, scroll.Bounds.Height), panel)!.Value.Y;
            foreach (var action in new[] { confirm, cancel })
            {
                var point = action.TranslatePoint(default, panel)!.Value;
                Assert.InRange(point.Y, end, panel.Bounds.Height - action.Bounds.Height);
                Assert.InRange(point.X, 0, panel.Bounds.Width - action.Bounds.Width);
                var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(Center(action)));
                Assert.True(ReferenceEquals(action, hit) || hit.GetVisualAncestors().Contains(action));
            }
            Click(confirm);
            await WaitFor(() => undo.IsEffectivelyVisible, status);
            var saved = SettingsLoader.Load(AppPaths.ConfigYamlPath);
            Assert.Equal(scenario == "games" ? "exclude" : "include", saved.App.RoutingAppsMode);
            Assert.Equal(scenario == "russia", saved.App.BypassRussianTraffic);
            Click(undo);
            await WaitFor(() => status.Text == Strings.AssistantUndone, status);
            Assert.False(undo.IsEffectivelyVisible);
            var restored = SettingsLoader.Load(AppPaths.ConfigYamlPath);
            Assert.Equal(settings.App.RoutingAppsMode, restored.App.RoutingAppsMode);
            Assert.Equal(settings.App.RoutingAppsExclude, restored.App.RoutingAppsExclude);
            Assert.Equal(settings.App.BypassRussianTraffic, restored.App.BypassRussianTraffic);

            void Capture(string name)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var image = window.CaptureRenderedFrame();
                Assert.NotNull(image);
                image.Save(Path.Combine(ScreenshotHelper.ScreenshotsDir, name + ".png"), PngBitmapEncoderOptions.Default);
            }

            void Click(Control control)
            {
                window.UpdateLayout();
                ClickAt(Center(control));
            }

            Point Center(Control control) =>
                control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

            void ClickAt(Point point)
            {
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
        }
        finally { window.Close(); }
    }

    private static async Task WaitFor(Func<bool> predicate, TextBlock status)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!predicate() && !timeout.IsCancellationRequested)
            await Task.Delay(15);
        Assert.True(predicate(), status.Text);
    }

    private static Task<bool> UnexpectedConfirmation(string text, CancellationToken ct) =>
        throw new InvalidOperationException("This request cannot authorize a change.");

    private static AppSettings NewSettings()
    {
        var settings = new AppSettings();
        settings.App.ConfigMode = "subscribe";
        settings.App.Language = "ru";
        settings.App.RoutingMode = "split";
        settings.App.RoutingAppsMode = "include";
        settings.App.RoutingAppsIncludeInitialized = true;
        settings.App.RoutingAppsInclude = ["firefox.exe"];
        settings.App.RoutingAppsExclude = ["OldGame.exe"];
        settings.App.BypassRussianTraffic = false;
        settings.App.Subscriptions = [new() { Url = "https://ninitux.com/sub/synthetic-recipes", Enabled = true }];
        return settings;
    }

    private sealed class Scope : IDisposable
    {
        private readonly string _previousDirectory;
        private readonly string _previousLanguage;
        private readonly string _root;

        internal Scope()
        {
            _previousDirectory = AppPaths.DataDir;
            _previousLanguage = Strings.Lang;
            _root = Path.Combine(Path.GetTempPath(), $"vpnrouter-recipes-{Guid.NewGuid():N}");
            AppPaths.OverrideDataDir(_root);
        }

        public void Dispose()
        {
            AppPaths.OverrideDataDir(_previousDirectory);
            Strings.Lang = _previousLanguage;
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // A diagnostics handle can keep the temporary directory briefly busy.
            }
        }
    }
}
