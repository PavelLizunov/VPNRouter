using System.Security.Cryptography;
using System.Text.Json;
using VPNRouter.Core.Localization;

namespace VPNRouter.Tests;

public sealed class BackgroundProbeStringsTests
{
    [Theory]
    [InlineData("ru", "Помочь проекту", "Выкл.", "Вкл.", "Включить", "Выключить")]
    [InlineData("en", "Help the project", "Off", "On", "Enable", "Turn off")]
    public void BilingualDisclosuresCoverTrafficRecipientIpAndControl(
        string language, string title, string off, string on, string enable, string disable)
    {
        var previous = Strings.Lang;
        try
        {
            Strings.Lang = language;
            Assert.Equal(title, Strings.HelpProjectTitle);
            Assert.EndsWith(off, Strings.HelpProjectStatus(false));
            Assert.EndsWith(on, Strings.HelpProjectStatus(true));
            Assert.Contains("ninitux.com", Strings.HelpProjectActiveBanner);
            Assert.False(string.IsNullOrWhiteSpace(Strings.HelpProjectQuickOff));
            Assert.Contains(enable, Strings.HelpProjectAction(false));
            Assert.Contains(disable, Strings.HelpProjectAction(true));
            Assert.Contains("15", Strings.HelpProjectScope);
            Assert.Contains("ninitux.com", Strings.HelpProjectScope);
            Assert.Contains("VLESS REALITY", Strings.HelpProjectScope);
            Assert.Contains("ninitux.com", Strings.HelpProjectData);
            Assert.Contains("www.gstatic.com", Strings.HelpProjectNetwork);
            Assert.Contains("www.cloudflare.com", Strings.HelpProjectGuards);
            Assert.Contains("IP", Strings.HelpProjectNetwork);
            Assert.Contains("ASN", Strings.HelpProjectNetwork);
            Assert.Contains("UTC", Strings.HelpProjectNetwork);
            Assert.Contains("5", Strings.HelpProjectNetwork);
            Assert.Contains("Windows", Strings.HelpProjectWindowsOnly);
            Assert.Contains("HTTPS", Strings.HelpProjectExample);
            Assert.NotEqual(Strings.HelpProjectSaveError(true), Strings.HelpProjectSaveError(false));
            Assert.False(string.IsNullOrWhiteSpace(Strings.HelpProjectResetError));
        }
        finally { Strings.Lang = previous; }
    }

    [Fact]
    public void PreviewPayloadMatchesExactFiveFieldProbeContract()
    {
        using var example = JsonDocument.Parse(Strings.HelpProjectSampleJson);
        var payload = example.RootElement;
        Assert.Equal(new[] { "schema", "node", "protocol", "route", "result" },
            payload.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.Equal(1, payload.GetProperty("schema").GetInt32());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData("192.0.2.1"u8)),
            payload.GetProperty("node").GetString());
        Assert.Equal("vless", payload.GetProperty("protocol").GetString());
        Assert.Equal("direct", payload.GetProperty("route").GetString());
        Assert.Equal("verified", payload.GetProperty("result").GetString());
    }
}
