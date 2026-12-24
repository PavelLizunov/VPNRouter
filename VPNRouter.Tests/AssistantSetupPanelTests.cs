using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using VPNRouter.App.Services;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class AssistantSetupPanelTests
{
    private static Task<bool> UnexpectedConfirmation(string text, CancellationToken ct) =>
        throw new InvalidOperationException("This request cannot authorize a change.");

    [AvaloniaFact]
    public async Task Unrequested_or_stale_effects_leave_the_settings_and_tunnel_untouched()
    {
        string previousDir = AppPaths.DataDir;
        string temporary = Path.Combine(Path.GetTempPath(), $"assistant-consent-{Guid.NewGuid():N}");
        try
        {
            AppPaths.OverrideDataDir(temporary);
            var settings = new AppSettings();
            settings.App.ConfigMode = "subscribe";
            settings.App.FlushDnsOnStart = false;
            settings.App.RoutingAppsMode = "exclude";
            settings.App.RoutingAppsExclude = ["already.exe"];
            settings.App.Subscriptions = [new() { Url = "https://ninitux.com/sub/synthetic-consent", Enabled = true }];
            SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
            var store = new InMemorySettingsStore();
            store.Save(settings, AppPaths.ConfigYamlPath);
            int calls = 0;
            bool replay = true;
            string browser = "msedge.exe";
            Func<AssistantControl, AssistantStep> propose = c => new(AssistantStepStatus.Act, c, Toggle: true);
            using var logger = new Serilog.LoggerConfiguration().CreateLogger();
            using var vm = new MainWindowViewModel(store, logger)
            {
                ResolveAssistantApplication = app => app == "already.exe" ? app : app == "Edge" || app == "браузер" ? browser : null,
                StepAssistantAsync = (_, _, _, observation, _) =>
                {
                    calls++;
                    if (replay)
                    {
                        var c = observation.Controls.First();
                        return Task.FromResult(new AssistantStep(AssistantStepStatus.Act, c,
                            Toggle: c.Kind == "toggle" ? c.Active != true : null));
                    }
                    return Task.FromResult(propose(Assert.Single(observation.Controls)));
                },
            };
            var panel = new AssistantSetupPanel { DataContext = vm };
            var window = new Window { Content = panel };
            window.Show();
            try
            {
                string original = File.ReadAllText(AppPaths.ConfigYamlPath);
                int saves = store.SaveCount;
                using var stream = typeof(AssistantSetupPanelTests).Assembly.GetManifestResourceStream("AssistantAbstention.json")!;
                var questions = System.Text.Json.JsonSerializer.Deserialize<string[]>(stream)!;
                Assert.Equal(98, questions.Length);
                Assert.Equal("C136D81D2F423177F57005356675B07253E371133ECBE0451B49C356E3B20E24",
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(string.Join("\n", questions)))));
                foreach (string question in questions)
                {
                    Assert.Null(AssistantIntent.Parse(question));
                    var message = await vm.RunAssistantGoalAsync(question, window, panel, UnexpectedConfirmation, default);
                    Assert.False(string.IsNullOrWhiteSpace(message), question);
                }
                string hint = await vm.RunAssistantGoalAsync("How do I connect my VPN?", window, panel, UnexpectedConfirmation, default);
                string commandHint = Strings.AssistantCommandExample("SetVpnConnected", true, null)!;
                Assert.Equal(Strings.AssistantSuggestedCommand(commandHint), hint);
                Assert.InRange(calls, 1, 99);
                Assert.Equal(saves, store.SaveCount);
                Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));
                Assert.False(vm.IsConnected);
                Assert.False(vm.HasAssistantUndo);
                replay = false;
                propose = c => new(AssistantStepStatus.Act, c, Toggle: false);
                Assert.Equal(Strings.AssistantProposalMismatch,
                    await vm.RunAssistantGoalAsync("Connect VPN", window, panel, UnexpectedConfirmation, default));
                var beforeNoOp = calls;
                propose = _ => throw new InvalidOperationException("Already applied changes must be handled locally");
                Assert.Equal(Strings.AssistantAlreadySet, await vm.RunAssistantGoalAsync("Route already.exe directly",
                    window, panel, UnexpectedConfirmation, default));
                Assert.Equal(Strings.AssistantNoChanges, await vm.RunAssistantGoalAsync("Disable DNS flushing on startup",
                    window, panel, UnexpectedConfirmation, default));
                Assert.Equal(beforeNoOp, calls);
                propose = c => new(AssistantStepStatus.Act, c with { Name = "RouteOnlyApplicationForResolvedTarget" });
                Assert.Equal(Strings.AssistantProposalMismatch,
                    await vm.RunAssistantGoalAsync("Пусти Edge напрямую", window, panel, UnexpectedConfirmation, default));
                propose = c => new(AssistantStepStatus.Act, c);
                Assert.Equal(Strings.AssistantSettingsChanged,
                    await vm.RunAssistantGoalAsync("Пусти браузер напрямую", window, panel, (description, _) =>
                    {
                        Assert.Contains("msedge.exe", description);
                        browser = "firefox.exe";
                        return Task.FromResult(true);
                    }, default));
                propose = c => new(AssistantStepStatus.Act, c, Toggle: true);
                const string command = "Enable DNS flushing on startup";
                Assert.Equal(Strings.AssistantNoChanges, await vm.RunAssistantGoalAsync(command, window, panel,
                    (description, _) =>
                    {
                        Assert.Equal(Strings.AssistantChangeDescription("SetFlushDnsOnStart", true, null, false), description);
                        return Task.FromResult(false);
                    }, default));
                using var abort = new CancellationTokenSource();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => vm.RunAssistantGoalAsync(command, window, panel,
                    (_, _) =>
                    {
                        abort.Cancel();
                        return Task.FromResult(true);
                    }, abort.Token));
                Assert.Equal(original, File.ReadAllText(AppPaths.ConfigYamlPath));

                Assert.Equal(Strings.AssistantSettingsChanged, await vm.RunAssistantGoalAsync(command, window, panel,
                    (_, _) =>
                    {
                        File.AppendAllText(AppPaths.ConfigYamlPath, "\n# newer settings\n");
                        return Task.FromResult(true);
                    }, default));
                Assert.EndsWith("# newer settings\n", File.ReadAllText(AppPaths.ConfigYamlPath));
                Assert.Equal(saves, store.SaveCount);
                Assert.False(vm.HasAssistantUndo);
                Assert.False(vm.IsConnected);
            }
            finally { window.Close(); }
        }
        finally
        {
            AppPaths.OverrideDataDir(previousDir);
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData("confirm")]
    [InlineData("enter")]
    [InlineData("decline")]
    [InlineData("escape")]
    [InlineData("outside")]
    [InlineData("subscription")]
    public async Task Only_explicit_confirmation_applies_the_displayed_preference(string response)
    {
        var previousDir = AppPaths.DataDir;
        var temporary = Path.Combine(Path.GetTempPath(), $"assistant-ui-consent-{Guid.NewGuid():N}");
        try
        {
            AppPaths.OverrideDataDir(temporary);
            var settings = new AppSettings();
            settings.App.ConfigMode = "subscribe";
            settings.App.FlushDnsOnStart = false;
            settings.App.Subscriptions = [new() { Url = "https://ninitux.com/sub/synthetic-consent", Enabled = true }];
            SettingsLoader.Save(settings, AppPaths.ConfigYamlPath);
            using var logger = new Serilog.LoggerConfiguration().CreateLogger();
            int requests = 0;
            using var vm = new MainWindowViewModel(RealSettingsStore.Instance, logger)
            {
                StepAssistantAsync = (_, _, _, obs, _) =>
                {
                    requests++;
                    return Task.FromResult(new AssistantStep(AssistantStepStatus.Act, Assert.Single(obs.Controls), Toggle: true));
                },
            };
            var panel = new AssistantSetupPanel { DataContext = vm };
            var outside = new Button { Content = "Outside" };
            var window = new Window { Width = 520, Height = 600, Content = new StackPanel { Children = { panel, outside } } };
            window.Show();
            try
            {
                var run = panel.FindControl<Button>("RunAssistant")!;
                var confirm = panel.FindControl<Button>("ConfirmAssistant")!;
                var status = panel.FindControl<TextBlock>("AssistantStatus")!;
                var input = panel.FindControl<TextBox>("AssistantGoal")!;
                Assert.True(input.IsEffectivelyVisible);
                Assert.False(run.IsEnabled);
                input.Text = "Enable DNS flushing on startup";
                var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                run.PropertyChanged += (_, args) =>
                {
                    if (args.Property == Avalonia.Input.InputElement.IsEnabledProperty && run.IsEnabled)
                        completed.TrySetResult(true);
                };
                Assert.False(confirm.IsVisible);
                if (response == "enter")
                {
                    input.Focus();
                    input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                }
                else run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(confirm.IsVisible);
                Assert.Equal(Strings.AssistantChangeDescription("SetFlushDnsOnStart", true, null, false), status.Text);
                Assert.False(SettingsLoader.Load(AppPaths.ConfigYamlPath).App.FlushDnsOnStart);
                switch (response)
                {
                    case "enter":
                    case "confirm":
                        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        break;
                    case "decline":
                        var decline = panel.FindControl<Button>("CancelAssistant")!;
                        Assert.Equal(Strings.AssistantDecline, decline.Content);
                        decline.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        break;
                    case "escape":
                        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                        break;
                    case "outside":
                        window.UpdateLayout();
                        var center = outside.TranslatePoint(new Point(outside.Bounds.Width / 2, outside.Bounds.Height / 2), window)!.Value;
                        window.MouseDown(center, MouseButton.Left);
                        window.MouseUp(center, MouseButton.Left);
                        break;
                    case "subscription":
                        vm.Subscriptions.Single().Enabled = false;
                        break;
                }
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                Assert.False(confirm.IsVisible);
                var expected = response switch
                {
                    "enter" or "confirm" => Strings.AssistantPreferenceSaved,
                    "subscription" => Strings.AssistantCancelled,
                    _ => Strings.AssistantNoChanges,
                };
                Assert.Equal(expected, status.Text);
                Assert.Equal(response is "confirm" or "enter", SettingsLoader.Load(AppPaths.ConfigYamlPath).App.FlushDnsOnStart);
                Assert.Equal(1, requests);
                Assert.False(vm.IsConnected);
            }
            finally { window.Close(); }
        }
        finally
        {
            AppPaths.OverrideDataDir(previousDir);
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }
}
