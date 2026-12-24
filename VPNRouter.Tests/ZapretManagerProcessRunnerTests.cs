#nullable enable

using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class ZapretManagerProcessRunnerTests : IDisposable
{
    private readonly string _winwsPath = ZapretUpdater.WinwsExePath;
    private readonly bool _seededStub;

    public ZapretManagerProcessRunnerTests()
    {
        try
        {
            Directory.CreateDirectory(ZapretUpdater.BinDir);
            if (!File.Exists(_winwsPath))
            {
                File.WriteAllText(_winwsPath, "fake winws stub for tests");
                _seededStub = true;
            }
            else
            {
                _seededStub = false;
            }
        }
        catch (UnauthorizedAccessException)
        {
            _seededStub = false;
        }
        catch (IOException)
        {
            _seededStub = false;
        }
    }

    public void Dispose()
    {
        try
        {
            if (_seededStub && File.Exists(_winwsPath))
            {
                var content = File.ReadAllText(_winwsPath);
                if (content == "fake winws stub for tests")
                {
                    File.Delete(_winwsPath);
                }
            }
        }
        catch { }
    }

    [Fact]
    public void FailedStopKeepsOwnershipAndBlocksReplacementUntilRetrySucceeds()
    {
        var runner = new FakeProcessRunner();
        var handle = new FakeProcessHandle { RefuseKill = true };
        runner.OnStart(_ => true, _ => handle);
        using var manager = new ZapretManager(runner: runner) { HasDriverConflict = () => false };
        manager.Start("--wf-tcp=443");

        manager.Stop();
        Assert.Equal(handle.Pid, manager.Pid);
        Assert.Throws<InvalidOperationException>(() => manager.Start("--wf-tcp=80"));
        Assert.Single(runner.StartCalls);
        Assert.Equal(0, handle.DisposeCallCount);

        handle.RefuseKill = false;
        manager.Stop();
        Assert.False(manager.IsRunning);
        Assert.Equal(1, handle.DisposeCallCount);
    }
}
