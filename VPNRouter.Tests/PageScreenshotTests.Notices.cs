using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Controls;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.UpdateSources;
using VPNRouter.Tests.Fakes;
using Conflict = VPNRouter.Core.Services.ConflictingVpnDetector.ConflictingProcessInfo;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "ru")]
    [InlineData(380, 520, "en")]
    public void ConflictPromptNamesEveryTargetAndRejectsAnUpdatedList(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        var store = new InMemorySettingsStore();
        store.SeedRecoveryNotice("parse failed (PrivateParser). Backup: /private/sample/config.yaml.invalid-20270101-120000");
        using var vm = new MainWindowViewModel(store);
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        Assert.Contains("config.yaml.invalid-20270101-120000", vm.SettingsRecoveryNoticeText);
        Assert.Contains(language == "ru" ? "настройки" : "Settings", vm.SettingsRecoveryNoticeText);
        Assert.DoesNotContain("private", vm.SettingsRecoveryNoticeText, StringComparison.OrdinalIgnoreCase);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 0;
        var first = new Conflict("DemoOne", int.MaxValue, "Private location");
        var second = new Conflict("DemoTwo", int.MaxValue - 1, "Private location");
        var observed = DateTime.UtcNow;
        Assert.False(MainWindowViewModel.MatchesObservedConflict(first, first.ProcessName, observed.AddSeconds(1), observed));
        Assert.False(MainWindowViewModel.MatchesObservedConflict(first, second.ProcessName, observed, observed));
        vm.ReportVpnConflict([first, second]);
        vm.UpdateWarningText = new string('X', 96);
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            CaptureVisible(window, $"interaction-notices-{width}-{language}");
            var scroll = window.FindControl<ScrollViewer>("NoticesViewport")!;
            var stop = window.FindControl<ConflictChoiceButton>("ReviewStopConflict")!;
            var ignore = window.FindControl<ConflictChoiceButton>("ReviewIgnoreConflict")!;
            var reload = window.FindControl<Button>("RecheckConflict")!;
            AssertInside(window.FindControl<ListBox>("MainTabs")!, window);
            AssertInside(scroll, window);
            AssertInside(Assert.Single(window.GetVisualDescendants().OfType<TextBox>(),
                t => t.Name == "ManualLinks" && t.IsEffectivelyVisible), window);
            if (width == 380) Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            vm.DismissSettingsRecoveryNoticeCommand.Execute(null);
            Assert.Empty(vm.SettingsRecoveryNoticeText);
            vm.DismissUpdateWarningCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            stop.BringIntoView();
            CaptureVisible(window, $"interaction-conflict-{width}-{language}");
            AssertInside(stop, scroll);
            AssertInside(reload, scroll);
            ClickCenter(stop);
            var content = Assert.IsType<StackPanel>(Assert.IsType<Flyout>(stop.Prompt).Content);
            var root = TopLevel.GetTopLevel(content)!;
            CaptureVisible(root, $"interaction-conflict-prompt-{width}-{language}");
            var labels = string.Join(" ", content.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            Assert.Contains(first.ProcessName, labels);
            Assert.Contains(second.ProcessName, labels);
            Assert.DoesNotContain("Private location", labels);
            var cancel = Assert.Single(content.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, Strings.Cancel));
            Assert.True(cancel.IsFocused);
            var accept = Assert.Single(content.GetVisualDescendants().OfType<Button>(),
                b => Equals(b.Content, Strings.ConflictForceAccept));
            AssertInside(accept, root);
            vm.ReportVpnConflict([first]);
            ClickCenter(accept);
            Assert.Null(vm.KillConflictingVpnCommand.ExecutionTask);
            Assert.Contains(first.ProcessName, vm.L_ConflictKillButton);
            ClickCenter(ignore);
            var other = Assert.IsType<StackPanel>(Assert.IsType<Flyout>(ignore.Prompt).Content);
            var popup = TopLevel.GetTopLevel(other)!;
            popup.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(vm.IgnoreVpnConflictAndConnectCommand.ExecutionTask);
            vm.ReportVpnConflict([]);
            Dispatcher.UIThread.RunJobs();
            Assert.False(stop.IsEffectivelyVisible);
            Assert.True(reload.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DownloadUsesRealProgressAndRejectsLateReports()
    {
        using var restore = new RestoreLanguage();
        var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeUpdateSource
        {
            CheckResult = new("2.55.0", "https://example.invalid/", "test.zip",
                "https://example.invalid/test.zip", 0, null, false, ""),
            DownloadHandler = _ => waiting.Task
        };
        using var vm = new MainWindowViewModel(new InMemorySettingsStore(), null, source);
        vm.SetLanguageRussianCommand.Execute(null);
        var window = new MainWindow { DataContext = vm, Width = 380, Height = 520 };
        try
        {
            window.Show();
            await vm.UpdateVm.CheckManuallyCommand.ExecuteAsync(null);
            Assert.DoesNotContain("МБ", vm.UpdateVm.Message);
            var task = vm.UpdateVm.DownloadAndApplyCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var progress = window.FindControl<ProgressBar>("UpdateProgress")!;
            Assert.True(progress.IsEffectivelyVisible);
            Assert.True(progress.IsIndeterminate);
            Assert.DoesNotContain("{0}", vm.UpdateVm.Message);
            var reporter = Assert.IsAssignableFrom<IProgress<DownloadProgress>>(source.LastProgress);
            reporter.Report(new DownloadProgress(34, null));
            CaptureVisible(window, "interaction-update-unknown-380-ru");
            Assert.True(progress.IsIndeterminate);
            reporter.Report(new DownloadProgress(51, 100));
            CaptureVisible(window, "interaction-update-progress-380-ru");
            Assert.False(progress.IsIndeterminate);
            AssertInside(progress, window.FindControl<Border>("UpdateNotice")!);
            Assert.InRange(progress.Bounds.Width, 90, 100);
            Assert.Equal(51d, progress.Value);
            var percentage = window.FindControl<TextBlock>("DownloadPercentage")!;
            AssertInside(percentage, window);
            Assert.Equal("51%", percentage.Text);
            vm.SetLanguageEnglishCommand.Execute(null);
            Assert.Contains("2.55.0", vm.UpdateVm.Message);
            Assert.Contains("Downloading", vm.UpdateVm.Message);
            waiting.SetException(new IOException("test cancellation"));
            await task;
            var message = vm.UpdateVm.Message;
            reporter.Report(new DownloadProgress(100, 100));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(message, vm.UpdateVm.Message);
            Assert.Equal(0, vm.UpdateVm.DownloadProgress);
            Assert.False(progress.IsEffectivelyVisible);
            Assert.Equal(0, source.ApplyCallCount);
        }
        finally
        {
            waiting.TrySetCanceled();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TrayReflectsSetupTransitionAndReadyStateWithoutAnEndpoint()
    {
        using var vm = GetVm();
        Assert.Equal(Strings.TraySetup, vm.TrayConnectionLabel);
        vm.Servers.Add(new ServerViewModel { Name = "Private name", Server = "private.invalid" });
        Assert.Contains(Strings.TrayStart, vm.TrayConnectionLabel);
        Assert.DoesNotContain("Private", vm.TrayConnectionLabel, StringComparison.OrdinalIgnoreCase);
        vm.IsConnecting = true;
        Assert.Equal(Strings.TrayBusy, vm.TrayConnectionLabel);
        vm.IsConnecting = false;
        vm.IsConnected = true;
        Assert.Equal(Strings.TrayStop, vm.TrayConnectionLabel);
        Assert.Equal(Strings.TrayExitClient, vm.TrayQuitLabel);
    }
}
