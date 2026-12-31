using System.Text.Json;
using VPNRouter.Android;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
public sealed class AndroidReportConsentTests
{
    [Fact]
    public void OnlyExplicitConsentSurvivesReopeningAndClearingAppDataResetsIt()
    {
        var preferences = new Dictionary<string, bool>();
        AndroidReportConsent Open() => new(
            (key, fallback) => preferences.GetValueOrDefault(key, fallback),
            (key, value) =>
            {
                if (value) preferences[key] = true;
                else preferences.Remove(key);
                return true;
            });

        Assert.False(Open().Read());
        Assert.Empty(preferences);
        Assert.True(Open().Write(true));
        Assert.True(Open().Read());
        Assert.Equal("quality_reports_opt_in", Assert.Single(preferences).Key);
        Assert.True(Open().Write(false));
        Assert.False(Open().Read());
        Assert.Empty(preferences);
        Assert.True(Open().Write(true));
        preferences.Clear();
        Assert.False(Open().Read());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedEnableClearsTheInMemoryPreference(bool throws)
    {
        var writes = new List<bool>();
        var memory = false;
        var consent = new AndroidReportConsent((_, _) => memory, (_, enabled) =>
        {
            writes.Add(enabled);
            memory = enabled;
            if (throws) throw new IOException();
            return false;
        });
        using var reports = new ConnectionReports(consent.Read, consent.Write);
        Assert.False(reports.SetEnabled(true));
        Assert.Equal(new[] { true, false }, writes);
        Assert.False(consent.Read());
        Assert.False(reports.Enabled);
        Assert.Null(reports.Begin());
    }

    [Fact]
    public void CorruptPreferenceAndFailedRevocationAreOffForTheSession()
    {
        var consent = new AndroidReportConsent((_, _) => throw new InvalidCastException(), (_, _) => false);
        Assert.False(consent.Read());
        var stored = true;
        var canWrite = false;
        var failing = new AndroidReportConsent((_, _) => stored, (_, value) =>
        {
            if (!canWrite) return false;
            stored = value;
            return true;
        });
        using var reports = new ConnectionReports(failing.Read, failing.Write);
        Assert.NotNull(reports.Begin());
        Assert.False(reports.SetEnabled(false));
        Assert.False(reports.Enabled);
        Assert.Null(reports.Begin());
        canWrite = true;
        Assert.True(reports.SetEnabled(false));
        Assert.False(failing.Read());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProfileImportAndServerSelectionResetCannotChangeLocalConsent(bool enabled)
    {
        var data = new Dictionary<string, string?>();
        if (enabled) data[AndroidReportConsent.Key] = "true";
        string? Read(string key) => data.GetValueOrDefault(key);
        void Commit(IReadOnlyDictionary<string, string?> updates)
        {
            Assert.DoesNotContain(AndroidReportConsent.Key, updates.Keys);
            foreach (var (key, value) in updates)
            {
                if (value == null) data.Remove(key);
                else data[key] = value;
            }
        }

        const string payload = """
            {"schema":"vpnrouter-config-share","version":1,"config_mode":"manual",
             "manual_vless_uri":"vless://00000000-0000-4000-8000-000000000001@manual.invalid:443?security=none#manual",
             "quality_reports_opt_in":true,"settings":{"theme":"light","quality_reports_opt_in":true}}
            """;
        var imported = Assert.IsType<ConfigShareDocument>(ConfigShareDocument.TryParse(payload).Document);
        Assert.DoesNotContain(AndroidReportConsent.Key, ConfigShareDocument.Serialize(imported));
        AndroidSubscriptionRefresh.ImportProfile(imported, Read, Commit, JsonSerializerOptions.Default);
        Assert.Equal("manual", Read(AndroidSubscriptionRefresh.ConfigMode));
        Assert.Equal(enabled, data.ContainsKey(AndroidReportConsent.Key));
        AndroidSubscriptionRefresh.ResetServerSelection([], Read, Commit, JsonSerializerOptions.Default);
        Assert.Equal(enabled, data.ContainsKey(AndroidReportConsent.Key));
    }
}
