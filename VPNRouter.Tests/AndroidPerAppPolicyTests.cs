using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidPerAppPolicyTests
{
    [Fact]
    public void CategoryChangeIsSeparateFromRoutingAndOnlyTargetsTheDisplayedVersion()
    {
        var saved = AndroidPickerCategories.Add([], " Tools ")!;
        var target = Assert.Single(saved);
        Assert.Equal("Tools", target.Name);
        Assert.Null(AndroidPickerCategories.Add(saved, "tools"));
        Assert.Null(AndroidPickerCategories.Add(saved, "CUSTOM"));
        var next = AndroidPickerCategories.Change(saved, target, "org.example.reader", true)!;
        Assert.Empty(target.Apps);
        Assert.Equal("org.example.reader", Assert.Single(Assert.Single(next).Apps));
        Assert.False(AndroidPickerCategories.Same(saved, next));
        Assert.True(AndroidPickerCategories.Same(saved, [new() { Name = "Tools" }]));
        Assert.Null(AndroidPickerCategories.Change(next, target));
        Assert.Null(AndroidPickerCategories.Change([target, new() { Name = "TOOLS" }], target));
        Assert.Empty(AndroidPickerCategories.Change(next, next[0])!);
        Assert.Single(next);
    }

    [Fact]
    public void DraftCanResumeOnlyOverTheSamePersistedPackagesModeAndImport()
    {
        var draft = new AndroidAppPickerDraft("include", "include", ["a", "b"], "original");
        Assert.True(draft.CompleteScan(draft.BeginScan()));
        draft.SelectMode("exclude");
        draft.SetChecked("b", false, (_, _) => throw new InvalidOperationException());
        Assert.True(draft.HasEdits);
        Assert.True(draft.MatchesSaved("include", ["b", "a"], "original"));
        Assert.False(draft.MatchesSaved("include", ["b", "a"], "replacement"));
        Assert.False(draft.MatchesSaved("exclude", ["b", "a"], "original"));
        Assert.False(draft.MatchesSaved("include", ["a"], "original"));
        draft.Confirm((_, _) => false);
        Assert.True(draft.HasEdits);
        draft.Confirm((_, _) => true);
        Assert.False(draft.HasEdits);
        Assert.True(draft.MatchesSaved("exclude", ["a"], "original"));
        Assert.False(draft.MatchesSaved("include", ["a", "b"], "original"));
    }

    [Fact]
    public void Draft_DoesNotPublishMixedRulesDuringReloadModeChangesOrFailedSave()
    {
        var draft = new AndroidAppPickerDraft("include", "include", ["a", "b"]);
        var writes = new List<string>();
        bool Save(string mode, IEnumerable<string> packages)
        {
            writes.Add(mode + ":" + string.Join(",", packages.Order()));
            return writes.Count > 1;
        }
        int stale = draft.BeginScan(), current = draft.BeginScan();
        Assert.False(draft.CompleteScan(stale));
        draft.Confirm(Save);
        Assert.True(draft.CompleteScan(current));
        draft.SelectMode("exclude");
        draft.SetChecked("a", false, Save);
        draft.SelectMode("include");
        draft.SetChecked("c", true, Save);
        Assert.Empty(writes);
        draft.SelectMode("exclude");
        draft.Confirm(Save);
        Assert.True(draft.SaveFailed);
        draft.SetChecked("c", false, Save);
        Assert.Equal("exclude:b,c", Assert.Single(writes));
        draft.Confirm(Save);
        Assert.False(draft.SaveFailed);
        draft.SetChecked("d", true, Save);
        Assert.Equal(new[] { "exclude:b,c", "exclude:b", "exclude:b,d" }, writes);
    }

    // Mirrors the service's connected record after one app was accepted by VpnService.Builder.
    private const string ConnectedInclude = """
        {"ActiveMode":"include","ActivePackages":["fixture.reader"],
         "RequestedMode":"include","RequestedPackages":["fixture.reader"]}
        """;

    [Theory]
    [InlineData("en", "Active · Selected only (1)", "After reconnect · Exclude selected (1)",
        "Next connection · Exclude selected (1)", "Active · Exclude selected (1)")]
    [InlineData("ru", "Сейчас · Только выбранные (1)", "После переподключения · Кроме выбранных (1)",
        "При подключении · Кроме выбранных (1)", "Сейчас · Кроме выбранных (1)")]
    public void SavedSwitchUsesLastConfirmedSessionUntilReconnect(string lang, string activeText,
        string pendingText, string disconnectedText, string reconnectedText)
    {
        var previousLanguage = Strings.Lang;
        try
        {
            Strings.Lang = lang;
            string[] apps = ["fixture.reader"];
            var active = JsonSerializer.Deserialize<AndroidPerAppPolicy>(ConnectedInclude)!;
            Assert.Equal(activeText, Strings.PerAppPolicySummary(active, "include", apps));
            Assert.Equal(activeText + "\n" + pendingText, Strings.PerAppPolicySummary(active, "exclude", apps));
            // A recreated view or a rejected switch reads the same successful session record.
            var reopened = JsonSerializer.Deserialize<AndroidPerAppPolicy>(ConnectedInclude)!;
            Assert.Equal(activeText + "\n" + pendingText, Strings.PerAppPolicySummary(reopened, "exclude", apps));
            // A down notification can follow the button press, or an up notification can arrive late.
            // Consult both the service record and its live instance even when an old policy is still available.
            string OnServiceUpdate(VpnConnectionState state, bool live, AndroidPerAppPolicy recorded)
            {
                var snapshot = new VpnStateSnapshot(state, null, 123, DateTimeOffset.UtcNow);
                var effective = TunnelStateResync.IsConfirmedConnected(snapshot, live) ? recorded : null;
                return Strings.PerAppPolicySummary(effective, "exclude", apps);
            }
            Assert.Equal(activeText + "\n" + pendingText, OnServiceUpdate(VpnConnectionState.Connected, true, reopened));
            Assert.Equal(disconnectedText, OnServiceUpdate(VpnConnectionState.Disconnected, false, reopened));
            Assert.Equal(disconnectedText, OnServiceUpdate(VpnConnectionState.Disconnected, true, reopened));
            Assert.Equal(disconnectedText, OnServiceUpdate(VpnConnectionState.Connected, false, reopened));
            Assert.Equal(disconnectedText, OnServiceUpdate(VpnConnectionState.Connecting, true, reopened));
            var reconnected = new AndroidPerAppPolicy("exclude", apps, "exclude", apps);
            Assert.Equal(reconnectedText, OnServiceUpdate(VpnConnectionState.Connected, true, reconnected));
            var off = Strings.PerAppPolicySummary(reconnected, "off", apps);
            Assert.StartsWith(reconnectedText + "\n", off);
            Assert.EndsWith(lang == "ru" ? "Фильтр приложений выключен" : "App filter off", off);
            // Reverting a saved edit also removes the pending indication.
            Assert.Equal(reconnectedText, Strings.PerAppPolicySummary(reconnected, "exclude", apps));
        }
        finally { Strings.Lang = previousLanguage; }
    }

    [Fact]
    public void ComparesPackageIdentitiesAndIgnoresOrderDuplicatesAndInactiveRememberedLists()
    {
        string[] apps = ["fixture.reader", "fixture.maps"];
        var active = new AndroidPerAppPolicy("include", apps, "include", apps);
        Assert.False(active.HasSavedChanges("include", ["fixture.maps", "fixture.reader", "fixture.maps"]));
        Assert.True(active.HasSavedChanges("include", ["fixture.maps", "fixture.browser"]));
        var swapped = Strings.PerAppPolicySummary(active, "include", ["fixture.maps", "fixture.browser"]);
        Assert.Contains("+ fixture.browser", swapped);
        Assert.Contains("− fixture.reader", swapped);
        Assert.True(active.HasSavedChanges("off", apps));
        // Split packages may come from the profile itself while the picker's saved mode is off.
        var profile = new AndroidPerAppPolicy("exclude", apps, "off", []);
        Assert.False(profile.HasSavedChanges("off", ["fixture.browser"]));
        // Include can succeed with just the installed subset of the requested packages.
        var partial = new AndroidPerAppPolicy("include", ["fixture.reader"], "include", apps);
        Assert.Contains("(1)", Strings.PerAppPolicySummary(partial, "include", apps));
        Assert.False(partial.HasSavedChanges("include", apps));
    }

    [Theory]
    [InlineData("include")]
    [InlineData("exclude")]
    public void SharedUidPreview_ExpandsInstalledGroupsOnceAndKeepsRequestedSelection(string mode)
    {
        string[] selected = ["fixture.reader", "fixture.charts", "fixture.removed", "fixture.reader"];
        var reads = new List<int>();
        var extra = AndroidPerAppPolicy.FindSharedUidPackages(mode, selected, "fixture.client",
            package => package switch
            {
                "fixture.reader" or "fixture.charts" => 42,
                "fixture.client" => 77,
                _ => null,
            },
            uid =>
            {
                reads.Add(uid);
                return uid == 42
                    ? ["fixture.system", "fixture.reader", "fixture.charts", "fixture.system"]
                    : ["fixture.client", "fixture.client.helper"];
            });

        Assert.Equal(mode == "include" ? new[] { 42 } : new[] { 42, 77 }, reads.Order().ToArray());
        Assert.Equal(mode == "include" ? new[] { "fixture.system" } : new[] { "fixture.client.helper", "fixture.system" }, extra);
        Assert.Contains("fixture.system", Strings.PerAppPolicySummary(null, mode, selected, extra));
    }

    [Fact]
    public void SharedUidSnapshot_ExposesImplicitExclusionAndKeepsSavedPolicyDistinct()
    {
        const string json = """
            {"ActiveMode":"exclude","ActivePackages":["fixture.reader","fixture.system"],
             "RequestedMode":"exclude","RequestedPackages":["fixture.reader"],
             "SharedUidPackages":["fixture.system"]}
            """;
        var active = JsonSerializer.Deserialize<AndroidPerAppPolicy>(json)!;
        Assert.Equal(new[] { "fixture.reader", "fixture.system" }, active.ActivePackages);
        Assert.Equal("fixture.system", Assert.Single(active.SharedUidPackages));
        Assert.False(active.HasSavedChanges("exclude", ["fixture.reader"]));
        var current = Strings.PerAppPolicySummary(active, "exclude", ["fixture.reader"], ["fixture.system"]);
        Assert.Contains("(2)", current);
        Assert.EndsWith("fixture.system", current);
        var changedGroup = Strings.PerAppPolicySummary(active, "exclude", ["fixture.reader"], ["fixture.new-sibling"]);
        Assert.StartsWith(current, changedGroup);
        Assert.EndsWith("fixture.new-sibling", changedGroup);
        Assert.Empty(JsonSerializer.Deserialize<AndroidPerAppPolicy>(ConnectedInclude)!.SharedUidPackages);
    }

    [Fact]
    public void SharedUidPreview_OffIgnoresRememberedPackagesButIncludesOwnUidSiblings()
    {
        var extra = AndroidPerAppPolicy.FindSharedUidPackages("off", ["fixture.previous"], "fixture.client",
            package =>
            {
                Assert.Equal("fixture.client", package);
                return 42;
            },
            _ => ["fixture.client", "fixture.client.helper"]);
        Assert.Equal("fixture.client.helper", Assert.Single(extra));
    }
}
