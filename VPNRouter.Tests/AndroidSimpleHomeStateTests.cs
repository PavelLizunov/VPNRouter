using VPNRouter.Android;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidSimpleHomeStateTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConnectionNoticeSurvivesOnlyTheSameDisconnectedAttempt(bool cancelled)
    {
        var owner = new AndroidTunnelEvent("attempt", "before", null);
        var notice = new AndroidConnectionNotice(owner, "failure", cancelled);
        Assert.True(notice.AppliesTo(owner, VpnConnectionState.Disconnected));
        if (cancelled) Assert.Equal(Strings.AndroidVpnPermissionCancelled, notice.Text);
        else Assert.Contains("failure", notice.Text);

        foreach (var state in new[] { VpnConnectionState.Connecting, VpnConnectionState.Connected, VpnConnectionState.Disconnecting })
            Assert.False(notice.AppliesTo(owner, state));
        foreach (var newer in new[] { owner with { Command = "retry" }, owner with { StateEvent = "later" },
                                     owner with { Session = "active" }, owner with { SelectionSuperseded = true } })
            Assert.False(notice.AppliesTo(newer, VpnConnectionState.Disconnected));
    }

    [Fact]
    public void AdvancedConnectionActionsDoNotConsumeHiddenDraftsOrCompeteWithPublicConnect()
    {
        AndroidFooterAction Footer(VpnConnectionState state = VpnConnectionState.Disconnected,
            bool active = false, bool cancel = false, bool saved = true, bool picker = false,
            bool apps = false, AndroidHomeAction home = AndroidHomeAction.Connect) =>
            AndroidSimpleHomeState.FooterAction(state, active, cancel, home, saved, picker, apps);
        Assert.Equal(AndroidFooterAction.Start, Footer());
        Assert.Equal(AndroidFooterAction.Hidden, Footer(saved: false));
        Assert.Equal(AndroidFooterAction.Hidden, Footer(picker: true));
        Assert.Equal(AndroidFooterAction.Hidden, Footer(home: AndroidHomeAction.Loading));
        Assert.Equal(AndroidFooterAction.ChooseApps, Footer(home: AndroidHomeAction.ChooseApps));
        Assert.Equal(AndroidFooterAction.Hidden, Footer(home: AndroidHomeAction.ChooseApps, apps: true));
        Assert.Equal(AndroidFooterAction.Cancel, Footer(VpnConnectionState.Connecting, cancel: true));
        Assert.Equal(AndroidFooterAction.Waiting, Footer(VpnConnectionState.Connecting));
        Assert.Equal(AndroidFooterAction.Waiting, Footer(VpnConnectionState.Disconnecting, active: true));
        Assert.Equal(AndroidFooterAction.Stop, Footer(VpnConnectionState.Connected, active: true, saved: false, picker: true));
    }

    [Fact]
    public void OnlyOneOptionalOfferPerSessionAndNoActionForAStaleSession()
    {
        var offers = new AndroidHomeTips();
        offers.Update(null, true, true, true);
        Assert.Equal(AndroidHomeTip.None, offers.Current);
        offers.Update("a", true, true, true);
        Assert.Equal(AndroidHomeTip.Notifications, offers.Current);
        Assert.False(offers.Dismiss("a", AndroidHomeTip.Battery));
        Assert.False(offers.Dismiss("other", AndroidHomeTip.Notifications));
        Assert.True(offers.Dismiss("a", AndroidHomeTip.Notifications));
        Assert.False(offers.Dismiss("a", AndroidHomeTip.Notifications));
        offers.Update("a", false, true, true);
        Assert.Equal(AndroidHomeTip.None, offers.Current);
        offers.Update("b", false, true, true);
        Assert.Equal(AndroidHomeTip.AlwaysOn, offers.Current);
        offers.Update("b", false, false, true);
        Assert.Equal(AndroidHomeTip.None, offers.Current);
        offers.Update("c", false, false, true);
        Assert.Equal(AndroidHomeTip.Battery, offers.Current);
        offers.Update(null, true, true, true);
        Assert.Equal(AndroidHomeTip.None, offers.Current);
        Assert.False(offers.Dismiss("c", AndroidHomeTip.Battery));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(115)]
    [InlineData(299)]
    public void RapidTapsCannotReverseOneActionButAPauseAllowsTheNext(int interval)
    {
        var vpn = new AndroidTapGuard();
        var otherWindow = new AndroidTapGuard();
        const int timeout = 300;
        long now = 0;
        Assert.True(vpn.TryAccept(now, timeout));
        for (var tap = 1; tap <= 5; tap++)
        {
            now += interval;
            Assert.False(vpn.TryAccept(now, timeout));
        }
        Assert.True(otherWindow.TryAccept(now, timeout));
        Assert.False(otherWindow.TryAccept(now + 115, timeout));
        Assert.True(vpn.TryAccept(now + timeout, timeout));
        Assert.True(otherWindow.TryAccept(now + 115 + timeout, timeout));
    }

    [Fact]
    public void TapWindowUsesTheDeviceIntervalAndLongMonotonicTimestamps()
    {
        var guard = new AndroidTapGuard();
        long start = int.MaxValue - 1L;
        Assert.True(guard.TryAccept(start, 500));
        Assert.False(guard.TryAccept(start + 350, 500));
        Assert.True(guard.TryAccept(start + 850, 500));
        Assert.True(guard.TryAccept(start + 1050, 150));
    }

    [Theory]
    [InlineData(23, 1, true, false, false, "Unsupported")]
    [InlineData(24, 2, true, false, true, "Configured")]
    [InlineData(28, 0, null, false, true, "Unknown")]
    [InlineData(29, 0, true, true, true, "Configured")]
    [InlineData(30, 0, false, true, true, "NotConfigured")]
    [InlineData(30, 0, null, true, true, "Unknown")]
    [InlineData(30, 2, true, true, false, "NotConfigured")]
    [InlineData(31, 0, true, true, false, "Unknown")]
    [InlineData(36, 1, null, true, false, "Configured")]
    [InlineData(36, 2, null, true, false, "NotConfigured")]
    public void Autostart_reads_only_reliable_sources_for_the_platform(
        int sdk, int service, bool? legacy, bool expectNativeRead, bool expectLegacyRead, string expected)
    {
        var nativeReads = 0;
        var legacyReads = 0;
        int ReadNative()
        {
            nativeReads++;
            return service;
        }

        bool? ReadLegacy()
        {
            legacyReads++;
            return legacy;
        }

        var status = AndroidSimpleHomeState.Autostart(sdk, ReadNative, ReadLegacy);
        Assert.Equal(expected, status.ToString());
        Assert.Equal(expectNativeRead ? 1 : 0, nativeReads);
        Assert.Equal(expectLegacyRead ? 1 : 0, legacyReads);
    }

    [Theory]
    [InlineData(29, "Configured", "NotConfigured")]
    [InlineData(30, "Configured", "NotConfigured")]
    [InlineData(31, "Unknown", "Unknown")]
    public void Autostart_refresh_replaces_the_native_negative_when_the_tunnel_is_no_longer_owned(
        int sdk, string afterStop, string afterSettingChange)
    {
        var service = 2;
        var legacy = true;
        string Refresh() => AndroidSimpleHomeState.Autostart(sdk, () => service, () => legacy).ToString();

        Assert.Equal("NotConfigured", Refresh());
        service = 0;
        Assert.Equal(afterStop, Refresh());
        legacy = false;
        Assert.Equal(afterSettingChange, Refresh());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void Hero_uses_the_same_copy_for_disconnect_empty_setup_transition_and_error_dismissal(string language)
    {
        var previous = Strings.Lang;
        try
        {
            Strings.Lang = language;
            Assert.Equal((Strings.SimpleStatusTitleOff, Strings.SmpStatusDisconnectedHint),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Disconnected, true, false));
            Assert.Equal((Strings.SmpHeroAddConfigTitle, Strings.AndroidHomeSourceHint),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Disconnected, false, false));
            Assert.Contains("QR", Strings.AndroidHomeSourceHint);
            Assert.DoesNotContain("error", Strings.AndroidVpnPermissionCancelled, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ошиб", Strings.AndroidVpnPermissionCancelled, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.Equals(Strings.AndroidDiscardEdits, Strings.SmpCtaCancel, StringComparison.OrdinalIgnoreCase));
            Assert.NotEqual(Strings.AndroidRemoveManualRow, Strings.AndroidRemoveRowWarning);
            Assert.Equal((Strings.AndroidSubscriptionsOff, Strings.AndroidSubscriptionsOffHint),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Disconnected, false, false, disabledSubscriptions: 2));
            Assert.Equal((Strings.SimpleStatusTitleOff, Strings.SmpStatusDisconnectedHint),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Disconnected, true, false, disabledSubscriptions: 1));
            Assert.Equal((Strings.SmpHeroErrorTitle, string.Empty),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Disconnected, false, true, disabledSubscriptions: 2));
            Assert.Contains("(2)", Strings.AndroidOpenSavedSubscriptions(2));
            var compact = Strings.SmpAutoPickProgress(1, 2, showCancelHint: false);
            Assert.StartsWith(compact, Strings.SmpAutoPickProgress(1, 2));
            Assert.DoesNotContain(language == "ru" ? "Нажмите" : "Tap", compact);
            Assert.Equal((Strings.SmpHeroErrorTitle, string.Empty),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Disconnected, false, true));
            Assert.Equal((Strings.SmpStatusConnecting, Strings.SmpStatusConnectingHint),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Connecting, false, false));
            Assert.Equal((Strings.AndroidHomeDisconnecting, string.Empty),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Disconnecting, true, false));
            Assert.Equal(("uptime", "traffic"),
                AndroidSimpleHomeState.Hero(VpnConnectionState.Connected, true, false, "uptime", "traffic"));
        }
        finally
        {
            Strings.Lang = previous;
        }
    }

    [Theory]
    [InlineData("ru")]
    [InlineData("en")]
    public void AndroidReportDoesNotPresentDesktopProcessesAsAnAndroidConnection(string language)
    {
        var previous = Strings.Lang;
        try
        {
            Strings.Lang = language;
            HealthCheck.Result[] desktopStatus =
            [
                new(HealthCheck.Finding.Stopped, HealthCheck.Level.Ok, "no process"),
                new(HealthCheck.Finding.NoState, HealthCheck.Level.Ok, "absent on disk"),
            ];
            Assert.Equal(Strings.SetupWizardNoResults, AndroidHealthSummary.Describe(desktopStatus));
            HealthCheck.Result[] local =
            [
                .. desktopStatus,
                new(HealthCheck.Finding.Runtime, HealthCheck.Level.Ok, "raw runtime data"),
                new(HealthCheck.Finding.Folder, HealthCheck.Level.Warn, "/private/path"),
                new(HealthCheck.Level.Err, "private marker"),
            ];
            var report = AndroidHealthSummary.Describe(local);
            Assert.StartsWith(Strings.SetupWizardChecksSummary(1, 1), report);
            Assert.Contains(Strings.AndroidChecksScope, report);
            Assert.Contains(Strings.SetupWizardFinding(HealthCheck.Finding.Runtime), report);
            Assert.Contains(Strings.AndroidHealthUnknown, report);
            Assert.DoesNotContain("private", report);
            Assert.DoesNotContain(Strings.SetupWizardFinding(HealthCheck.Finding.NoState), report);
            Assert.DoesNotContain(Strings.SetupWizardFinding(HealthCheck.Finding.Stopped), report);
            Assert.Contains("/private/path", HealthCheck.FormatReport(local));
        }
        finally { Strings.Lang = previous; }
    }

    [Theory]
    [InlineData("include", 0, false, false)]
    [InlineData("include", 1, false, true)]
    [InlineData("include", 1, true, false)]
    [InlineData("exclude", 0, false, true)]
    [InlineData("exclude", 3, true, false)]
    [InlineData("off", 2, false, false)]
    public void HomeKeepsTheActivePolicyVisibleAcrossSavedModeChanges(
        string mode, int count, bool strict, bool savedVisible)
    {
        Assert.True(AndroidSimpleHomeState.ShowRoutingSummary(true, mode, count, strict));
        Assert.Equal(savedVisible, AndroidSimpleHomeState.ShowRoutingSummary(false, mode, count, strict));
    }

    [Theory]
    [InlineData("include", 0, false, true)]
    [InlineData("include", 1, false, false)]
    [InlineData("include", 0, true, false)]
    [InlineData("exclude", 0, false, false)]
    [InlineData("off", 0, false, false)]
    public void HomeOffersTheMissingStepOnlyForAnActiveEmptyAllowlist(
        string mode, int count, bool strict, bool needsApps)
    {
        Assert.Equal(needsApps, AndroidSimpleHomeState.NeedsApps(mode, count, strict));
        const VpnConnectionState idle = VpnConnectionState.Disconnected;
        Assert.Equal(AndroidHomeAction.Hidden, AndroidSimpleHomeState.PrimaryAction(idle, false, false, needsApps));
        Assert.Equal(AndroidHomeAction.Loading, AndroidSimpleHomeState.PrimaryAction(idle, true, false, needsApps));
        Assert.Equal(needsApps ? AndroidHomeAction.ChooseApps : AndroidHomeAction.Connect,
            AndroidSimpleHomeState.PrimaryAction(idle, false, true, needsApps));
        foreach (var state in new[] { VpnConnectionState.Connecting, VpnConnectionState.Connected, VpnConnectionState.Disconnecting })
            foreach (bool loading in new[] { false, true })
                Assert.Equal(AndroidHomeAction.Hidden, AndroidSimpleHomeState.PrimaryAction(state, loading, true, needsApps));
    }

    [Theory]
    [InlineData(VpnConnectionState.Connected, true, false, true, true, true, true, false)]
    [InlineData(VpnConnectionState.Connected, true, false, false, true, true, false, true)]
    [InlineData(VpnConnectionState.Connected, true, false, true, false, true, false, true)]
    [InlineData(VpnConnectionState.Connected, true, false, true, true, false, false, true)]
    [InlineData(VpnConnectionState.Connected, false, false, true, true, true, false, true)]
    [InlineData(VpnConnectionState.Connected, true, true, true, true, true, true, true)]
    [InlineData(VpnConnectionState.Connecting, true, false, false, false, false, false, true)]
    [InlineData(VpnConnectionState.Disconnecting, true, false, true, true, true, false, true)]
    [InlineData(VpnConnectionState.Disconnected, true, true, false, false, false, false, true)]
    [InlineData(VpnConnectionState.Disconnected, true, false, false, false, false, false, false)]
    public void Observe_requires_current_ownership_and_live_evidence_and_reports_transitions(
        VpnConnectionState phase, bool current, bool preparing, bool owned, bool service, bool transport,
        bool expectedConnected, bool expectedBusy)
    {
        var state = new VpnStateSnapshot(phase, null, 1, DateTimeOffset.UnixEpoch);
        Assert.Equal((expectedConnected, expectedBusy),
            AndroidSimpleHomeState.Observe(state, current, preparing, owned, service, transport));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void Routing_hint_reuses_desktop_copy_only_for_configured_include_rules(string language)
    {
        var previous = Strings.Lang;
        try
        {
            Strings.Lang = language;
            Assert.Equal(Strings.SmpTipSplit, AndroidSimpleHomeState.RoutingHint("include", 1));
            Assert.Equal(Strings.AndroidHomeChooseAppsHint, AndroidSimpleHomeState.RoutingHint("include", 0));
            Assert.Equal(Strings.PerAppHintExclude, AndroidSimpleHomeState.RoutingHint("exclude", 1));
            Assert.Equal(Strings.AndroidHomeAllTrafficHint, AndroidSimpleHomeState.RoutingHint("off", 1));
        }
        finally
        {
            Strings.Lang = previous;
        }
    }

    [Fact]
    public void Composer_notice_is_absent_when_empty_and_matches_the_actual_submission_path()
    {
        Assert.Null(AndroidSimpleHomeState.AssistantComposerNotice(string.Empty));
        Assert.Null(AndroidSimpleHomeState.AssistantComposerNotice("  "));
        Assert.Null(AndroidSimpleHomeState.AssistantComposerNotice("Enable strict DNS"));
        Assert.Null(AndroidSimpleHomeState.AssistantComposerNotice("https://fixture.invalid/key"));
        Assert.Equal(Strings.AssistantLocalNotice, AndroidSimpleHomeState.AssistantComposerNotice("Use app rules"));
        Assert.Equal(Strings.AssistantDataNotice, AndroidSimpleHomeState.AssistantComposerNotice("Where can I change settings?"));
        Assert.False(AndroidSimpleHomeState.IsValidAssistantGoal("open\nsettings"));
        Assert.False(AndroidSimpleHomeState.IsValidAssistantGoal(new string('a', 385)));
    }

    [Theory]
    [InlineData("Open applications", "OpenPage", "OpenApplications")]
    [InlineData("Открой подписки", "OpenPage", "OpenSubscriptions")]
    [InlineData("Connect VPN", "Connect", null)]
    [InlineData("Отключи VPN", "Disconnect", null)]
    [InlineData("Use app rules", "UseApps", null)]
    [InlineData("Весь трафик", "UseAllTraffic", null)]
    [InlineData("Route only Firefox through the VPN", "ConfigureAppRule", null)]
    [InlineData("Enable strict DNS", "Unsupported", null)]
    [InlineData("Enable DNS flushing on startup", "Unsupported", null)]
    [InlineData("Open tools", "Unsupported", null)]
    [InlineData("I want all games to go directly", "Unsupported", null)]
    [InlineData("Where should I look to manage my subscription?", "Online", null)]
    public void Assistant_resolves_supported_local_intents_before_considering_the_gateway(
        string goal, string expected, string? expectedControl)
    {
        var (action, control) = AndroidSimpleHomeState.AssistantAction(goal);
        Assert.Equal(expected, action.ToString());
        Assert.Equal(expectedControl, control);
    }
}
