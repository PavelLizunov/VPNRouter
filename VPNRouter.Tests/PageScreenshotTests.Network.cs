using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VPNRouter.App.Localization;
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
    [InlineData(520, 820)]
    [InlineData(380, 520)]
    public void EmptyAdvancedFooterOpensExistingDraftAndKeepsStopAccessible(int width, int height)
    {
        using var restore = new RestoreLanguage();
        using var data = new PublicSearchData();
        using var vm = GetVm();
        vm.SetLanguageRussianCommand.Execute(null);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 2;
        vm.VlessUri = "unfinished";
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var setup = window.FindControl<Button>("FooterSetup")!;
            var connection = window.FindControl<Button>("FooterConnection")!;
            Assert.False(connection.IsEffectivelyVisible);
            Assert.True(setup.IsEffectivelyVisible);
            AssertInside(setup, window);
            ClickCenter(setup);
            Assert.False(vm.IsSimpleMode);
            Assert.True(vm.IsServersTabSelected);
            var input = Assert.Single(window.GetVisualDescendants().OfType<TextBox>(),
                t => t.Name == "ManualLinks" && t.IsEffectivelyVisible);
            Assert.Equal("unfinished", input.Text);
            Assert.True(input.IsFocused);
            AssertInside(input, window);
            Assert.False(setup.IsEffectivelyVisible);
            Assert.False(connection.IsEffectivelyVisible);
            vm.SelectedTabIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.False(setup.IsEffectivelyVisible);
            Assert.False(connection.IsEffectivelyVisible);
            vm.SmpStopUnconfirmed = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(connection.IsEffectivelyVisible);
            vm.SmpStopUnconfirmed = false;
            vm.IsConnected = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(connection.IsEffectivelyVisible);
            AssertInside(connection, window);
            vm.SelectedTabIndex = 5;
            Dispatcher.UIThread.RunJobs();
            Assert.True(connection.IsEffectivelyVisible);
            vm.IsConnected = false;
            vm.Servers.Add(new ServerViewModel { Name = "Example", Server = "example.invalid" });
            Dispatcher.UIThread.RunJobs();
            Assert.False(connection.IsEffectivelyVisible);
            vm.SelectedTabIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Assert.True(connection.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(520, 820, "ru")]
    [InlineData(520, 713, "en")]
    [InlineData(380, 520, "ru")]
    [InlineData(380, 520, "en")]
    public void NetworkChecksSaveFromLabelsRejectInvalidMtuAndReflectLoginState(int width, int height, string language)
    {
        using var restore = new RestoreLanguage();
        var store = new InMemorySettingsStore();
        using var vm = new MainWindowViewModel(store);
        if (language == "ru") vm.SetLanguageRussianCommand.Execute(null);
        else vm.SetLanguageEnglishCommand.Execute(null);
        vm.IsSimpleMode = false;
        vm.SelectedTabIndex = 2;
        vm.SelectedSettingsIndex = 2;
        var owner = new MainWindow { DataContext = vm, Width = width, Height = height };
        void Capture(string name) => CaptureVisible(owner, $"interaction-network-{name}-{width}-{language}");
        try
        {
            owner.Show();
            Dispatcher.UIThread.RunJobs();
            var page = Assert.Single(owner.GetVisualDescendants().OfType<NetworkPage>());
            var viewport = page.FindControl<ScrollViewer>("SettingsViewport")!;
            var bar = page.FindControl<Border>("NetworkPendingBar")!;
            Assert.False(bar.IsEffectivelyVisible);
            foreach (var section in new[] { 0, 3, 5, 2 })
            {
                vm.SelectedSettingsIndex = section;
                Dispatcher.UIThread.RunJobs();
                viewport.ScrollToHome();
                Capture($"section{section}");
                if (section == 0)
                {
                    var hint = page.FindControl<TextBlock>("SplitSummary")!;
                    Assert.Equal(vm.SplitDirectionHint, hint.Text);
                    var old = hint.Text;
                    vm.IsRoutingAppsModeExclude = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.NotEqual(old, hint.Text);
                    Assert.Equal(vm.SplitDirectionHint, hint.Text);
                    Capture("exclude");
                    vm.IsRoutingAppsModeInclude = true;
                    Dispatcher.UIThread.RunJobs();
                }
            }
            var toggle = page.FindControl<CheckBox>("StrictDnsOption")!;
            var label = Assert.IsType<TextBlock>(toggle.Content);
            toggle.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AssertInside(label, viewport);
            var summary = page.FindControl<TextBlock>("DnsOptionsSummary")!;
            Assert.Equal(vm.DnsPreferenceSummary, summary.Text);
            var dns = vm.StrictDns;
            ClickCenter(label);
            Assert.Equal(!dns, vm.StrictDns);
            Assert.Equal(!dns, store.Load(AppPaths.ConfigYamlPath).App.StrictDns);
            Assert.Equal(Strings.DnsPreferenceSummary(!dns || vm.IsFullTunnel || vm.SuperStrictMode,
                vm.IsDnsLeakLockdownAvailable, vm.IsDnsLeakLockdownEnabled), summary.Text);
            summary.BringIntoView();
            Capture("dns-choice");
            AssertInside(summary, viewport);
            Assert.InRange(summary.TextLayout.Height, 1, summary.Bounds.Height + 1);
            toggle.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            store.FailSaves = true;
            ClickCenter(label);
            Assert.Equal(!dns, vm.StrictDns);
            Assert.Equal(!dns, toggle.IsChecked);
            Assert.Equal(vm.DnsPreferenceSummary, summary.Text);
            Assert.Equal(Strings.NetworkSaveFailed, vm.NetworkOptionError);
            store.FailSaves = false;
            vm.ClearNetworkOptionErrorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(bar.IsEffectivelyVisible);
            var mtu = page.FindControl<TextBox>("MtuInput")!;
            mtu.BringIntoView();
            mtu.Focus();
            Dispatcher.UIThread.RunJobs();
            var saved = vm.TunMtu;
            var saves = store.SaveCount;
            mtu.Text = "1501";
            Dispatcher.UIThread.RunJobs();
            owner.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            owner.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(saved, vm.TunMtu);
            Assert.Equal(saves, store.SaveCount);
            var error = page.FindControl<TextBlock>("MtuError")!;
            Assert.Equal(Strings.NetworkMtuRejected, error.Text);
            Assert.True(error.IsEffectivelyVisible);
            AssertInside(error, viewport);
            Capture("mtu");
            owner.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            owner.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(saved.ToString(), mtu.Text);
            Assert.False(error.IsEffectivelyVisible);
            mtu.Text = "1380";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(saved, vm.TunMtu);
            toggle.Focus();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1380, vm.TunMtu);
            Assert.Equal(1380, store.Load(AppPaths.ConfigYamlPath).Tun.Mtu);

            var login = vm.AutostartUi;
            vm.ReadLoginRegistration = () => login;
            vm.SetLoginRegistration = _ => { };
            vm.SelectedSettingsIndex = 5;
            Dispatcher.UIThread.RunJobs();
            var start = page.FindControl<CheckBox>("LoginOption")!;
            start.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            ClickCenter(start);
            Assert.Equal(login, vm.AutostartUi);
            Assert.Equal(login, start.IsChecked);
            Assert.Equal(Strings.LoginOSFailed, vm.LoginIssue);
            var loginError = page.FindControl<TextBlock>("LoginError")!;
            loginError.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AssertInside(loginError, viewport);
            Capture("login-failed");
            vm.SetLoginRegistration = value => login = value;
            vm.AutostartUi = !login;
            Assert.Equal(login, vm.AutostartUi);
            Assert.Empty(vm.LoginIssue);
            Assert.Equal(login, store.Load(AppPaths.ConfigYamlPath).App.AutostartUi);
            vm.SelectedSettingsIndex = 3;
            vm.IsConnected = true;
            vm.StatusText = Strings.SmpStatusConnectedNoDetails;
            vm.ConnectButtonText = Strings.StopVPN;
            Dispatcher.UIThread.RunJobs();
            Assert.False(bar.IsEffectivelyVisible);
            vm.BlockAds = !vm.BlockAds;
            Dispatcher.UIThread.RunJobs();
            Assert.True(bar.IsEffectivelyVisible);
            AssertInside(bar, owner);
            Assert.Equal(Strings.StopVPN, vm.FooterConnectionText);
            Assert.Equal(Strings.SmpStatusConnectedNoDetails, vm.FooterSummary);
            Capture("pending");
            vm.IsConnected = false;
        }
        finally { owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void NetworkWriteRefusalDoesNotClaimSuccessOrChangeEffectiveSettings(bool readOnly)
    {
        var old = SafeMode.Enabled;
        try
        {
            var store = new InMemorySettingsStore();
            var settings = new AppSettings();
            settings.Tun.Ipv6Enabled = true;
            store.Save(settings, AppPaths.ConfigYamlPath);
            using var vm = new MainWindowViewModel(store);
            var before = (vm.StrictMode, vm.StrictDns, vm.ForceIpv4Only, vm.FlushDnsOnStart,
                vm.IsDnsLeakLockdownEnabled, vm.BypassRussianTraffic, vm.BlockAds, vm.TunMtu, vm.ConnectionIntentIndex);
            vm.MtuDraft = "1279";
            Assert.False(vm.CommitMtuDraft());
            Assert.Equal(Strings.NetworkMtuRejected, vm.MtuIssue);
            vm.MtuDraft = "";
            Assert.False(vm.CommitMtuDraft());
            vm.MtuDraft = "1381";
            var saves = store.SaveCount;
            SafeMode.Enabled = readOnly;
            store.FailSaves = !readOnly;
            vm.StrictMode = !vm.StrictMode;
            vm.StrictDns = !vm.StrictDns;
            vm.ForceIpv4Only = !vm.ForceIpv4Only;
            vm.FlushDnsOnStart = !vm.FlushDnsOnStart;
            vm.IsDnsLeakLockdownEnabled = !vm.IsDnsLeakLockdownEnabled;
            vm.BypassRussianTraffic = !vm.BypassRussianTraffic;
            vm.BlockAds = !vm.BlockAds;
            vm.ConnectionIntentIndex = 2;
            var proxy = (vm.AutostartTgProxy, vm.TgProxySecret, vm.TgProxyLink);
            vm.AutostartTgProxy = !vm.AutostartTgProxy;
            Assert.Equal(proxy, (vm.AutostartTgProxy, vm.TgProxySecret, vm.TgProxyLink));
            var prereleases = vm.ReceivePrereleases;
            vm.ReceivePrereleases = !prereleases;
            Assert.Equal(prereleases, vm.ReceivePrereleases);
            Assert.Equal(prereleases, store.Load(AppPaths.ConfigYamlPath).Update.IsExperimental);
            Assert.False(vm.CommitMtuDraft());
            Assert.Equal("1381", vm.MtuDraft);
            Assert.Equal(before, (vm.StrictMode, vm.StrictDns, vm.ForceIpv4Only, vm.FlushDnsOnStart,
                vm.IsDnsLeakLockdownEnabled, vm.BypassRussianTraffic, vm.BlockAds, vm.TunMtu, vm.ConnectionIntentIndex));
            Assert.Equal(saves, store.SaveCount);
            Assert.False(vm.HasPendingAppChanges);
            Assert.Equal(readOnly ? Strings.NetworkSaveSkipped : Strings.NetworkSaveFailed, vm.NetworkOptionError);
            var registration = vm.AutostartUi;
            vm.ReadLoginRegistration = () => registration;
            int calls = 0;
            vm.SetLoginRegistration = value => { calls++; registration = value; };
            vm.AutostartUi = !vm.AutostartUi;
            Assert.Equal(readOnly ? 0 : 1, calls);
            Assert.Equal(registration, vm.AutostartUi);
            Assert.Equal(readOnly ? Strings.NetworkSaveSkipped : Strings.LoginPrefFailed, vm.LoginIssue);
            SafeMode.Enabled = false;
            store.FailSaves = false;
            vm.ReadLoginRegistration = () => throw new IOException("private fixture");
            vm.AutostartUi = !vm.AutostartUi;
            Assert.Equal(Strings.LoginOSUnknown, vm.LoginIssue);
            Assert.True(vm.CommitMtuDraft());
            Assert.Empty(vm.MtuIssue);
            Assert.Equal(1381, store.Load(AppPaths.ConfigYamlPath).Tun.Mtu);
        }
        finally { SafeMode.Enabled = old; }
    }
}
