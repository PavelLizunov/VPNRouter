using System.Security.Cryptography;
using System.Text.Json;
using VPNRouter.Core.Platform.macOS;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;
using Xunit;

namespace VPNRouter.Tests;

public class MacPrivilegedClientTests : IDisposable
{
    private readonly string _config =
        Path.Combine(Path.GetTempPath(), "vpnrouter-mac-client-" + Guid.NewGuid().ToString("N") + ".json");

    public MacPrivilegedClientTests() => File.WriteAllText(_config, "{\"log\":{\"output\":\"\"}}");

    public void Dispose()
    {
        try { File.Delete(_config); } catch { }
    }

    [Fact]
    public void Probe_failure_is_not_ready()
    {
        var fake = new FakeProcessRunner();
        fake.OnRun(c => c.ExecutablePath == MacPrivilegePaths.SudoPath,
            new ProcessResult(1, "", "sudo: a password is required", TimeSpan.Zero, false));

        Assert.False(new MacPrivilegedClient(fake).Probe().Ready);
    }

    [Fact]
    public void Stop_rejects_invalid_identity_without_invoking_helper()
    {
        var fake = new FakeProcessRunner();
        var client = new MacPrivilegedClient(fake);

        Assert.False(client.Stop(1, 1234));
        Assert.False(client.Stop(4321, 0));
        Assert.Empty(fake.RunCalls);
    }
}
