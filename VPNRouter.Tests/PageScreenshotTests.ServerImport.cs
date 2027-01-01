using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public partial class PageScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "ru")]
    [InlineData(380, 520, "en")]
    public void ManualImportReportsLineNumbersAndCanRetryWithoutReplacingSavedRows(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 0;
        vm.SelectedServerModeIndex = 0;
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            CaptureVisible(window, $"interaction-import-empty-{width}-{language}");
            var page = Assert.Single(window.GetVisualDescendants().OfType<ServersPage>());
            var links = page.FindControl<TextBox>("ManualLinks")!;
            var import = page.FindControl<Button>("ImportServers")!;
            var feedback = page.FindControl<TextBlock>("ManualFeedback")!;
            Assert.True(links.AcceptsReturn);
            Assert.False(import.IsEffectivelyEnabled);
            const string uri = "vless://00000000-0000-4000-8000-000000000001@example.invalid:443?security=none#Example";
            links.Text = $"{uri}\n\nPrivate-invalid-input\n{uri}";
            Dispatcher.UIThread.RunJobs();
            AssertInside(import, window);
            ClickCenter(import);
            var first = Assert.Single(vm.Servers);
            Assert.Same(first, vm.SelectedServer);
            Assert.True(vm.ManualImportFailed);
            Assert.True(feedback.IsEffectivelyVisible);
            Assert.Contains(language == "ru" ? "строку 3" : "line 3", feedback.Text);
            Assert.Contains(language == "ru" ? "исходном списке" : "original list", feedback.Text);
            AssertInside(feedback, window);
            AssertInside(import, window);
            Assert.DoesNotContain("Private", feedback.Text);
            Assert.DoesNotContain("invalid", feedback.Text);
            Assert.Empty(vm.VlessUri);
            Assert.False(import.IsEffectivelyEnabled);
            CaptureVisible(window, $"interaction-import-partial-{width}-{language}");
            var ping = Assert.Single(page.GetVisualDescendants().OfType<TextBlock>(), c => c.Name == "RowPing");
            var header = page.FindControl<TextBlock>("PingHeader")!;
            double Center(Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, 0), window)!.Value.X;
            Assert.InRange(Math.Abs(Center(ping) - Center(header)), 0, 3);
            var second = uri.Replace("example.invalid", "other.invalid", StringComparison.Ordinal);
            links.Text = second;
            Dispatcher.UIThread.RunJobs();
            Assert.False(feedback.IsEffectivelyVisible);
            store.FailSaves = true;
            ClickCenter(import);
            Assert.True(vm.ManualImportFailed);
            Assert.Same(first, Assert.Single(vm.Servers));
            Assert.Same(first, vm.SelectedServer);
            Assert.Equal(second, vm.VlessUri);
            Assert.Single(store.Load(AppPaths.ConfigYamlPath).Vless.Servers);
            store.FailSaves = false;
            ClickCenter(import);
            Assert.Equal(2, vm.Servers.Count);
            Assert.Same(first, vm.SelectedServer);
            Assert.False(vm.ManualImportFailed);
            Assert.Empty(vm.VlessUri);
            var saved = store.Load(AppPaths.ConfigYamlPath);
            Assert.Equal(2, saved.Vless.Servers.Count);
            Assert.NotNull(saved.Vless.ActiveServerRow);
            Assert.False(vm.IsConnecting);
            CaptureVisible(window, $"interaction-import-success-{width}-{language}");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ManualImportPreservesANewerDraftBeforePublication()
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        vm.VlessUri = "vless://00000000-0000-4000-8000-000000000001@example.invalid:443?security=none#Example";
        store.BeforeConditionalPublish = () => vm.VlessUri = "other draft";
        var initial = store.SaveCount;
        vm.AddServerCommand.Execute(null);
        Assert.Equal(initial, store.SaveCount);
        Assert.Empty(vm.Servers);
        Assert.Equal("other draft", vm.VlessUri);
        Assert.Empty(vm.ManualImportFeedback);
    }

    [AvaloniaTheory]
    [InlineData(380, 520, "ru")]
    [InlineData(520, 820, "en")]
    public void ServerEditorOnlyPublishesAfterValidationAndASuccessfulWrite(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 0;
        vm.SelectedServerModeIndex = 0;
        const string uri = "vless://00000000-0000-4000-8000-000000000001@first.invalid:443?security=none#Example";
        vm.VlessUri = uri + "\n" + uri.Replace("first.invalid", "second.invalid", StringComparison.Ordinal);
        vm.AddServerCommand.Execute(null);
        var first = vm.Servers[0];
        var second = vm.Servers[1];
        vm.OpenServerDetailCommand.Execute(first);
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var page = Assert.Single(window.GetVisualDescendants().OfType<ServersPage>());
            var save = page.FindControl<Button>("CommitServerEdit")!;
            var issue = page.FindControl<TextBlock>("ServerEditFeedback")!;
            var port = page.FindControl<TextBox>("ServerFieldPort")!;
            Assert.False(page.FindControl<TextBox>("ServerFieldPublicKey")!.IsEffectivelyVisible);
            Assert.False(page.FindControl<TextBox>("ServerFieldShortId")!.IsEffectivelyVisible);
            Assert.False(save.IsEffectivelyEnabled);
            Assert.True(port.Focus());
            port.Text = "not-a-number";
            Dispatcher.UIThread.RunJobs();
            Assert.True(save.IsEffectivelyEnabled);
            ClickCenter(save);
            Assert.True(issue.IsEffectivelyVisible);
            Assert.Contains("65535", issue.Text);
            AssertInside(issue, window);
            Assert.Equal(443, first.Port);
            CaptureVisible(window, $"interaction-editor-port-{width}-{language}");
            vm.OpenServerDetailCommand.Execute(second);
            Assert.Same(first, vm.DetailServer);
            Assert.Equal("not-a-number", port.Text);
            port.Text = "8443";
            vm.SaveSettingsFromChild();
            Assert.Equal(443, store.Load(AppPaths.ConfigYamlPath).Vless.Servers[0].Port);
            Assert.True(port.Focus());
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(vm.ServerDraft);
            Assert.Equal(443, first.Port);

            vm.OpenServerDetailCommand.Execute(first);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("443", port.Text);
            port.Text = "9443";
            Dispatcher.UIThread.RunJobs();
            store.FailSaves = true;
            ClickCenter(save);
            Assert.True(issue.IsEffectivelyVisible);
            Assert.Same(first, vm.DetailServer);
            Assert.Equal(443, first.Port);
            Assert.Equal("9443", port.Text);
            Assert.Equal(443, store.Load(AppPaths.ConfigYamlPath).Vless.Servers[0].Port);
            store.FailSaves = false;
            ClickCenter(save);
            Assert.Null(vm.DetailServer);
            Assert.Equal(9443, vm.Servers[0].Port);
            Assert.Same(vm.Servers[0], vm.SelectedServer);
            Assert.Same(second, vm.Servers[1]);
            using var restored = new MainWindowViewModel(store);
            Assert.Equal(2, restored.Servers.Count);
            Assert.Equal(9443, restored.SelectedServer!.Port);
            Assert.Equal("first.invalid", restored.SelectedServer.Server);
            Assert.Equal(443, restored.Servers[1].Port);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void StagingEditKeepsUntouchedRemoteFieldsAndNeverNormalizesTheLiveEntry()
    {
        var source = new VlessServerEntry
        {
            Name = "Original  ", Server = "host.invalid", Port = 443, Security = "tls",
            Tls = new VlessTlsConfig { ServerName = null!, Enabled = true },
            Uuid = "  supplied  ", DirectIpv6 = "2001:db8::1"
        };
        var row = new ServerViewModel(source);
        var draft = new ManualServerDraft(row) { Port = "0" };
        var copy = SettingsCloner.CloneVlessServerEntry(row.SnapshotEntry());
        Assert.False(draft.TryApply(copy));
        Assert.Null(source.Tls.ServerName);
        Assert.True(draft.StillMatches(row));
        draft.Port = "9443";
        Assert.True(draft.TryApply(copy));
        Assert.Equal(443, source.Port);
        Assert.Equal(9443, copy.Port);
        Assert.Equal(source.Name, copy.Name);
        Assert.Equal(source.Uuid, copy.Uuid);
        Assert.Null(copy.Tls.ServerName);
        Assert.Equal(source.DirectIpv6, copy.DirectIpv6);
        draft.Server = "another.invalid";
        Assert.True(draft.TryApply(copy));
        Assert.Null(copy.DirectIpv6);
        Assert.Equal("2001:db8::1", source.DirectIpv6);
        source.Uuid = null!;
        var optional = new ManualServerDraft(new ServerViewModel(source)) { Name = "Revised" };
        var renamed = SettingsCloner.CloneVlessServerEntry(source);
        Assert.True(optional.TryApply(renamed));
        Assert.Equal("Revised", renamed.Name);
        Assert.Null(renamed.Uuid);
    }

    [AvaloniaFact]
    public void ServerEditDoesNotCommitOverAReplacedEntryOrDraft()
    {
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        vm.VlessUri = "vless://00000000-0000-4000-8000-000000000001@host.invalid:443?security=none#Example";
        vm.AddServerCommand.Execute(null);
        var row = Assert.Single(vm.Servers);
        vm.OpenServerDetailCommand.Execute(row);
        var draft = Assert.IsType<ManualServerDraft>(vm.ServerDraft);
        draft.Port = "9443";
        store.BeforeConditionalPublish = () => draft.Port = "8443";
        var initial = store.SaveCount;
        vm.SaveServerDetailCommand.Execute(null);
        Assert.Equal(initial, store.SaveCount);
        Assert.Equal("8443", draft.Port);
        Assert.Equal(443, row.Port);
        store.BeforeConditionalPublish = null;
        vm.Servers[0] = new ServerViewModel(row.SourceEntry);
        vm.SaveServerDetailCommand.Execute(null);
        Assert.Equal(initial, store.SaveCount);
        Assert.NotEmpty(draft.Message);
        Assert.Equal(443, vm.Servers[0].Port);
    }
}
