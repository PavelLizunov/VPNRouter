using System;
using System.IO;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public class SettingsLoaderAtomicSaveTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsLoaderAtomicSaveTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(),
            "VPNRouter.P05." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string PathFor(string filename) => Path.Combine(_tempDir, filename);

    private static AppSettings NewSettings(string server) => new AppSettings
    {
        Vless = new VlessConfig
        {
            Servers = { new VlessServerEntry { Server = server, Port = 443 } }
        }
    };

    [Fact]
    public void Save_FailedTempWrite_LeavesPreviousConfigIntact()
    {
        var path = PathFor("interrupted.yaml");
        SettingsLoader.Save(NewSettings("good.example.com"), path);
        var originalBytes = File.ReadAllBytes(path);

        Directory.CreateDirectory(path + ".tmp");

        Assert.ThrowsAny<Exception>(
            () => SettingsLoader.Save(NewSettings("bad.example.com"), path));

        Assert.Equal(originalBytes, File.ReadAllBytes(path));
        var reloaded = SettingsLoader.Load(path);
        Assert.DoesNotContain(reloaded.Vless.Servers, e => e.Server == "bad.example.com");
    }

    [Fact]
    public void Save_Success_LeavesNoTempFile()
    {
        var path = PathFor("clean.yaml");

        SettingsLoader.Save(NewSettings("node.example.com"), path);

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConditionalSave_PublishesOnlyAfterStagedFileIsAccepted(bool accept)
    {
        var path = PathFor("conditional.yaml");
        SettingsLoader.Save(NewSettings("old.example.com"), path);
        var previous = File.ReadAllBytes(path);

        var published = SettingsLoader.TrySave(NewSettings("new.example.com"), path, publish =>
        {
            Assert.Contains("new.example.com", File.ReadAllText(path + ".tmp"));
            Assert.Equal(previous, File.ReadAllBytes(path));
            if (accept) publish();
            return accept;
        });

        Assert.Equal(accept, published);
        Assert.False(File.Exists(path + ".tmp"));
        if (accept) Assert.Contains("new.example.com", File.ReadAllText(path));
        else Assert.Equal(previous, File.ReadAllBytes(path));
    }
}
