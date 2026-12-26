using System.Security.Cryptography;
using System.Text.Json;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class ConnectionReportConsentTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void OptInIsLocalAndNotImportedFromSettings()
    {
        var path = Path.Combine(_directory, "account");
        var store = new ConnectionReportConsent(path);
        Assert.False(store.Read());
        Assert.False(Directory.Exists(path));
        Directory.CreateDirectory(path);
        var config = Path.Combine(path, "config.yaml");
        File.WriteAllText(config, "app:\n  quality_reports_opt_in: true");
        Assert.False(store.Read());
        Assert.True(store.Write(true));
        Assert.True(new ConnectionReportConsent(path).Read());
        Assert.False(new ConnectionReportConsent(Path.Combine(_directory, "other")).Read());
        File.WriteAllText(config, "app: {}");
        Assert.True(store.Read());
        Assert.True(store.Write(false));
        Assert.False(new ConnectionReportConsent(path).Read());
        Assert.True(store.Write(false));
        Assert.Equal(config, Assert.Single(Directory.GetFiles(path)));
        Assert.Equal("app: {}", File.ReadAllText(config));
    }

    [Theory]
    [InlineData("")]
    [InlineData("true")]
    [InlineData("opt-in-v2")]
    [InlineData("opt-in-v1\n")]
    public void NoConsentFromDamagedOrFutureMarker(string content)
    {
        var store = new ConnectionReportConsent(_directory);
        Assert.True(store.Write(true));
        var file = Path.Combine(_directory, "connection-reports.v1");
        File.WriteAllText(file, content);
        Assert.False(store.Read());
        Assert.True(store.Write(true));
        Assert.True(store.Read());
        Assert.True(store.Write(false));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void FailedGrantRepairCannotLeaveAValidLegacyOptIn()
    {
        var path = Path.Combine(_directory, "connection-reports.v1");
        File.WriteAllBytes(path, "opt-in-v1"u8);
        Directory.CreateDirectory(path + ".grant");
        var store = new ConnectionReportConsent(_directory);
        Assert.False(store.Read());
        Assert.False(store.Write(true));
        Directory.Delete(path + ".grant");
        Assert.False(store.Read());
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void InaccessibleStoreFailsClosed()
    {
        var file = Path.Combine(_directory, "file");
        File.WriteAllText(file, "existing");
        foreach (var path in new string?[] { null, "", "relative", file })
        {
            var store = new ConnectionReportConsent(path);
            Assert.False(store.Read());
            Assert.False(store.Write(true));
        }
        Assert.Equal("existing", File.ReadAllText(file));
    }

    [Fact]
    public void PreviewUsesOnlyTheFiveFieldsAndADocumentationAddress()
    {
        using var example = JsonDocument.Parse(Strings.ReportsSampleJson);
        var payload = example.RootElement;
        Assert.Equal(new[] { "schema", "node", "protocol", "route", "result" },
            payload.EnumerateObject().Select(property => property.Name));
        Assert.Equal(1, payload.GetProperty("schema").GetInt32());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData("192.0.2.1"u8)),
            payload.GetProperty("node").GetString());
        Assert.Equal("verified", payload.GetProperty("result").GetString());

        using var android = JsonDocument.Parse(Strings.AndroidReportsSampleJson);
        Assert.Equal("unverified", android.RootElement.GetProperty("result").GetString());
        Assert.Equal(payload.GetProperty("node").GetString(), android.RootElement.GetProperty("node").GetString());
    }
}
