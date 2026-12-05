#if PLATFORM_WINDOWS
using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Service;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class VPNRouterServiceZapretAutostartTests
{
    [Fact]
    public async Task Autostart_RetriesImmediateExitWithoutRecordingSuccess()
    {
        using var root = new TestRuntimeRoot();
        var first = new FakeProcessHandle(pid: 88010);
        var second = new FakeProcessHandle(pid: 88011);
        var children = new Queue<FakeProcessHandle>([first, second]);
        var runner = new FakeProcessRunner().OnStart(_ => true, _ => children.Dequeue());
        runner.AfterObserversAttached = (_, handle) => handle.SignalExit(handle == first ? 0 : -1);
        var manager = new ZapretManager(runner: runner);
        var events = new List<(string Message, EventLogEntryType Type)>();
        using var service = new VPNRouterService(NullLogger<VPNRouterService>.Instance, new InMemorySettingsStore(),
            default, manager, (message, type) => events.Add((message, type)));

        await service.AutostartZapretAsync(new AppSettings(), TestContext.Current.CancellationToken, backoffSeconds: [0]);

        Assert.Equal(2, runner.StartCalls.Count);
        Assert.False(manager.IsRunning);
        var failure = Assert.Single(events);
        Assert.Equal(EventLogEntryType.Error, failure.Type);
        Assert.Contains("could not confirm a running helper", failure.Message);
    }

    private sealed class TestRuntimeRoot : IDisposable
    {
        private readonly Func<string>? _previousRoot = ZapretRuntimeDirectory.TestRoot;
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

        public TestRuntimeRoot()
        {
            ZapretRuntimeDirectory.TestRoot = () => _directory.FullName;
            Directory.CreateDirectory(ZapretUpdater.BinDir);
            File.WriteAllText(ZapretUpdater.WinwsExePath, "fixture");
        }

        public void Dispose()
        {
            ZapretRuntimeDirectory.TestRoot = _previousRoot;
            _directory.Delete(recursive: true);
        }
    }
}
#endif
