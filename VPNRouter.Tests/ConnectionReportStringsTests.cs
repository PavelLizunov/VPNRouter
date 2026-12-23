using System.Text.Json;
using VPNRouter.Core.Localization;

namespace VPNRouter.Tests;

public sealed class ConnectionReportStringsTests
{
    [Theory]
    [InlineData("ru", "Выкл.", "Вкл.", "Включить", "Выключить")]
    [InlineData("en", "Off", "On", "Enable", "Turn off")]
    public void StateAndConsentActionAreExplicitInEachLanguage(
        string language, string off, string on, string enable, string disable)
    {
        var previous = Strings.Lang;
        try
        {
            Strings.Lang = language;
            Assert.EndsWith(off, Strings.ReportsStatus(false));
            Assert.EndsWith(on, Strings.ReportsStatus(true));
            Assert.Contains("ninitux.com", Strings.ReportsActiveBanner);
            Assert.Contains("JSON", Strings.ReportsShowExample);
            Assert.Contains("JSON", Strings.ReportsHideExample);
            Assert.NotEqual(Strings.ReportsShowExample, Strings.ReportsHideExample);
            Assert.Contains(enable, Strings.ReportsAction(false));
            Assert.Contains(disable, Strings.ReportsAction(true));
            Assert.Contains("ninitux.com", Strings.ReportsScope);
            Assert.Contains("IP", Strings.ReportsNetwork);
            Assert.Contains("UTC", Strings.ReportsNetwork);
            Assert.Contains("HTTPS", Strings.ReportsExample);
            Assert.Contains(language == "en" ? "unverified" : "не проверена", Strings.AndroidReportsExample);
            Assert.Contains(language == "en" ? "Retry" : "Повторите", Strings.ReportsRetryOff);
            if (language == "en") Assert.Contains("pending and in-flight", Strings.ReportsStop);
            Assert.NotEqual(Strings.ReportsSaveError(true), Strings.ReportsSaveError(false));
        }
        finally { Strings.Lang = previous; }
    }

    [Fact]
    public void PreviewUsesOnlyTheFiveFieldsAndADocumentationAddress()
    {
        using var example = JsonDocument.Parse(Strings.ReportsSampleJson);
        var payload = example.RootElement;
        Assert.Equal(new[] { "schema", "node", "protocol", "route", "result" },
            payload.EnumerateObject().Select(property => property.Name));
        Assert.Equal(1, payload.GetProperty("schema").GetInt32());
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("192.0.2.1"u8)),
            payload.GetProperty("node").GetString());
        Assert.Equal("verified", payload.GetProperty("result").GetString());
        using var android = JsonDocument.Parse(Strings.AndroidReportsSampleJson);
        Assert.Equal("unverified", android.RootElement.GetProperty("result").GetString());
        Assert.Equal(payload.GetProperty("node").GetString(), android.RootElement.GetProperty("node").GetString());
    }
}
