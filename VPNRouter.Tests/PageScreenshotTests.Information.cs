using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core.Services.Diagnostics;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "en")]
    public async Task ArchiveFailureAndFolderFailureHaveDifferentRecovery(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        var archive = Path.Combine("Demo", "Support", "VPNRouter-diagnostics-20270101-120000-2.zip");
        vm.CollectDiagnostics = (_, _) => new DiagnosticsExporter.Result(archive, ["README.txt"], ["private warning"]);
        int requests = 0;
        vm.ExportStatus.Reveal = path => path == archive && ++requests > 1;
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var receipt = Assert.Single(window.GetVisualDescendants().OfType<DiagnosticsReceipt>());
            Assert.False(receipt.IsEffectivelyVisible);
            await vm.ExportDiagnosticsCommand.ExecuteAsync(null);
            CaptureVisible(window, $"interaction-archive-retry-{width}-{language}");
            var reveal = receipt.FindControl<Button>("RevealArchive")!;
            var dismiss = receipt.FindControl<Button>("DismissReceipt")!;
            var location = receipt.FindControl<SelectableTextBlock>("ArchiveLocation")!;
            AssertInside(receipt, window);
            AssertInside(reveal, receipt);
            AssertInside(dismiss, receipt);
            Assert.Equal(1, requests);
            Assert.Equal(archive, location.Text);
            Assert.DoesNotContain("private warning", vm.ExportStatus.Summary);
            Assert.True(vm.ExportStatus.HasWarning);
            Assert.False(vm.ExportStatus.Failed);
            ClickCenter(reveal);
            Assert.Equal(2, requests);
            Assert.Null(vm.ExportStatus.FolderError);
            Assert.Equal(Path.GetFileName(archive), location.Text);
            Assert.Equal(archive, ToolTip.GetTip(location));
            ClickCenter(dismiss);
            Assert.False(receipt.IsEffectivelyVisible);
            vm.CollectDiagnostics = (_, _) => throw new IOException("Private path");
            await vm.ExportDiagnosticsCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(receipt.IsEffectivelyVisible);
            Assert.True(vm.ExportStatus.Failed);
            Assert.False(vm.ExportStatus.HasArchive);
            Assert.DoesNotContain("Private path", vm.ExportStatus.Summary);
            Assert.False(reveal.IsEffectivelyVisible);
            Assert.Equal(2, requests);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(true, "ru")]
    [InlineData(false, "ru")]
    [InlineData(false, "en")]
    public void BackgroundChecksNeverOfferUnavailableOptIn(bool supported, string language)
    {
        using var restore = new RestoreLanguage();
        using var context = new BackgroundProbesContext(platformSupported: supported, language: language);
        var vm = context.Vm;
        var dialog = new BackgroundProbesWindow { DataContext = vm };
        vm.BackgroundProbesRequested += () => dialog.Show();
        try
        {
            vm.ShowBackgroundProbesCommand.Execute(null);
            CaptureVisible(dialog, $"interaction-probes-{(supported ? "available" : "unsupported")}-{language}");
            var change = dialog.FindControl<Button>("ChangeProbesButton")!;
            var close = dialog.FindControl<Button>("CloseProbesButton")!;
            var details = dialog.FindControl<ToggleButton>("ProbesDetailsToggle")!;
            var terms = dialog.FindControl<StackPanel>("ProbesTerms")!;
            AssertInside(close, dialog);
            Assert.True(close.IsFocused);
            Assert.Equal(supported, change.IsEffectivelyVisible);
            Assert.Equal(supported, terms.IsEffectivelyVisible);
            Assert.NotEqual(supported, details.IsEffectivelyVisible);
            if (!supported)
            {
                ClickCenter(details);
                Assert.True(terms.IsEffectivelyVisible);
                Assert.False(change.IsEffectivelyVisible);
                AssertInside(close, dialog);
            }
            else
            {
                AssertInside(change, dialog);
                var toggle = dialog.FindControl<Button>("ToggleProbesExampleButton")!;
                toggle.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                ClickCenter(toggle);
                var example = dialog.FindControl<TextBox>("ProbesSampleTextBox")!;
                Assert.True(example.IsEffectivelyVisible);
                var viewport = dialog.FindControl<ScrollViewer>("ProbesViewport")!;
                Assert.InRange(example.TranslatePoint(default, viewport)!.Value.Y, 0, viewport.Bounds.Height - 1);
                AssertInside(close, dialog);
                CaptureVisible(dialog, $"interaction-probes-example-{language}");
                ClickCenter(change);
                Assert.True(vm.ProbesEnabled);
                context.CanWriteProbes = false;
                ClickCenter(change);
                Assert.True(vm.HasProbesSaveError);
                Assert.True(vm.ProbesIsRevokeAction);
                AssertInside(change, dialog);
                context.CanWriteProbes = true;
                ClickCenter(change);
                Assert.False(vm.HasProbesSaveError);
                Assert.False(vm.ProbesEnabled);
            }
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(dialog.IsVisible);
            if (!supported) Assert.Empty(context.ProbeWrites);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("ru", 320, 280)]
    [InlineData("en", 360, 414)]
    [InlineData("ru", 360, 414)]
    public async Task AboutKeepsLongVersionsReadableAndClosesFromKeyboard(string language, int width, int height)
    {
        using var restore = new RestoreLanguage();
        using var vm = GetVm();
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        const string component = "1.14.0-preview+long-build-suffix-for-wrapping-0123456789abcdef";
        var dialog = new AboutWindow
        {
            Width = width, Height = height, DataContext = vm,
            RequestedThemeVariant = language == "en" ? ThemeVariant.Dark : ThemeVariant.Light,
            ReadComponentVersion = () => component
        };
        try
        {
            dialog.Show();
            var version = dialog.FindControl<SelectableTextBlock>("SingBoxTextBlock")!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (version.Text != component && !timeout.IsCancellationRequested)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.Equal(component, version.Text);
            version.BringIntoView();
            CaptureVisible(dialog, $"interaction-about-{width}-{language}");
            AssertInside(version, dialog);
            Assert.True(version.TextLayout.TextLines.Count >= 2);
            Assert.InRange(version.TextLayout.Height, 1, version.Bounds.Height + 1);
            Assert.InRange(version.TextLayout.Width, 1, version.Bounds.Width + 1);
            var repo = dialog.FindControl<Button>("AboutRepoButton")!;
            var close = dialog.FindControl<Button>("CloseAboutButton")!;
            AssertInside(close, dialog);
            repo.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AssertInside(repo, dialog);
            Assert.True(repo.Focus());
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(dialog.IsVisible);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    }
}
