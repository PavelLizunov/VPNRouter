#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class ISettingsStoreContractTests : IDisposable
{
    private readonly string _tempDir;
    private readonly bool _wasSafeMode;

    public ISettingsStoreContractTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(),
            "VPNRouter.3G1." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _wasSafeMode = SafeMode.Enabled;
    }

    public void Dispose()
    {
        SafeMode.Enabled = _wasSafeMode;
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string PathFor(string name) => Path.Combine(_tempDir, name);

    [Fact]
    public void Real_SaveThenLoad_RoundTrips_ViaTempFile()
    {
        var path = PathFor("roundtrip.yaml");
        var wasSafeMode = SafeMode.Enabled;
        try
        {
            SafeMode.Enabled = false;
            var s = new AppSettings();
            s.App.Theme = "dark";
            RealSettingsStore.Instance.Save(s, path);
            var reloaded = RealSettingsStore.Instance.Load(path);
            Assert.Equal("dark", reloaded.App.Theme);
        }
        finally { SafeMode.Enabled = wasSafeMode; }
    }
}
