using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(520, 820, "ru")]
    [InlineData(520, 713, "en")]
    [InlineData(380, 520, "ru")]
    [InlineData(380, 520, "en")]
    public void SearchAndAddressEditorKeepTheSelectedServer(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        using var vm = ThreeServers(out var store);
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = true;
        var owner = new MainWindow { Width = width, Height = height, DataContext = vm };
        void Capture(string name) => CaptureVisible(owner, $"interaction-picker-{name}-{width}-{language}");
        try
        {
            owner.Show();
            Dispatcher.UIThread.RunJobs();
            var home = Assert.Single(owner.GetVisualDescendants().OfType<SimplePage>());
            var previous = vm.SelectedSubscriptionServer;
            Assert.NotNull(previous);
            var saved = store.SaveCount;
            var open = home.FindControl<ToggleButton>("SimpleChangeServer")!;
            open.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AssertInside(open, owner);
            ClickCenter(open);
            var picker = home.FindControl<SubscriptionServerPicker>("SimplePicker")!;
            Assert.True(picker.IsEffectivelyVisible);
            var toggle = picker.FindControl<ToggleButton>("SimpleServerSearchButton")!;
            toggle.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AssertInside(toggle, owner);
            Capture("open");
            ClickCenter(toggle);
            var search = picker.FindControl<TextBox>("SimpleServerSearch")!;
            Assert.True(search.IsFocused);
            search.Text = "not in this list";
            Dispatcher.UIThread.RunJobs();
            var clear = picker.FindControl<Button>("ClearServerSearch")!;
            Assert.True(clear.IsEffectivelyVisible);
            AssertInside(clear, owner);
            AssertInside(search, owner);
            Capture("none");
            ClickCenter(clear);
            Assert.True(string.IsNullOrEmpty(search.Text));
            Assert.True(search.IsFocused);
            search.Text = "Bravo";
            Dispatcher.UIThread.RunJobs();
            Assert.Single(picker.FindControl<ListBox>("SimpleServerResults")!.Items);
            Capture("found");
            Assert.Same(previous, vm.SelectedSubscriptionServer);
            Assert.Equal(saved, store.SaveCount);

            vm.IsSimpleMode = false;
            vm.SelectedTabIndex = 1;
            Dispatcher.UIThread.RunJobs();
            var page = Assert.Single(owner.GetVisualDescendants().OfType<SubscribePage>(), p => p.IsEffectivelyVisible);
            var link = page.FindControl<SubscriptionLinkEditor>("AdvancedLink")!;
            var edit = link.FindControl<ToggleButton>("SimpleLinkButton")!;
            edit.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            ClickCenter(edit);
            var input = link.FindControl<TextBox>("SimpleConfigLink")!;
            Assert.True(input.IsFocused);
            AssertInside(input, owner);
            Assert.False(page.FindControl<Expander>("AddSubscriptionSection")!.IsEffectivelyVisible);
            var draft = input.Text;
            input.Text = "https://new.invalid/list";
            Dispatcher.UIThread.RunJobs();
            Capture("link");
            owner.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            owner.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(input.IsEffectivelyVisible);
            Assert.True(page.FindControl<Expander>("AddSubscriptionSection")!.IsEffectivelyVisible);
            Assert.Same(previous, vm.SelectedSubscriptionServer);
            ClickCenter(edit);
            Assert.Equal(draft, input.Text);
        }
        finally { owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(520, 820, "ru")]
    [InlineData(520, 713, "en")]
    [InlineData(380, 520, "ru")]
    public void EmptyJsonHasOneAddActionAndReportsCanBeClosed(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        using var context = new ConnectionReportsContext(language: language);
        var vm = context.Vm;
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 0;
        vm.SelectedServerModeIndex = 1;
        var owner = new MainWindow { Width = width, Height = height, DataContext = vm };
        try
        {
            owner.Show();
            CaptureVisible(owner, $"interaction-json-empty-{width}-{language}");
            var buttons = owner.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
            var add = Assert.Single(buttons, b => ReferenceEquals(b.Command, vm.AddCustomConfigCommand));
            AssertInside(add, owner);
            Assert.DoesNotContain(buttons, b => ReferenceEquals(b.Command, vm.RemoveCustomConfigCommand));
            var reports = new ConnectionReportsWindow { DataContext = vm };
            if (width == 380) { reports.Width = width; reports.Height = height; }
            try
            {
                reports.Show(owner);
                CaptureVisible(reports, $"interaction-reports-{width}-{language}");
                var close = reports.FindControl<Button>("CloseReportsButton")!;
                AssertInside(close, reports);
                var opt = reports.FindControl<Button>("ChangeReportsButton")!;
                Assert.True(opt.IsEffectivelyVisible && opt.IsEffectivelyEnabled);
                AssertInside(opt, reports);
                var toggle = reports.FindControl<Button>("ToggleExampleButton")!;
                toggle.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                ClickCenter(toggle);
                var example = reports.FindControl<TextBox>("ReportsSampleTextBox")!;
                Assert.True(example.IsEffectivelyVisible);
                var viewport = reports.FindControl<ScrollViewer>("ReportsViewport")!;
                Assert.InRange(example.TranslatePoint(default, viewport)!.Value.Y, 0, viewport.Bounds.Height - 1);
                AssertInside(close, reports);
                CaptureVisible(reports, $"interaction-reports-example-{width}-{language}");
                ClickCenter(close);
                Assert.False(reports.IsVisible);
                Assert.Empty(context.Writes);
                Assert.Equal(0, context.Handler.Requests);
            }
            finally { if (reports.IsVisible) reports.Close(); }
        }
        finally { owner.Close(); }
    }
}
