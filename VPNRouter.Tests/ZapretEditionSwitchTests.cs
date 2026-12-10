using VPNRouter.App.ViewModels.Internals;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class ZapretEditionSwitchTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("vpnrouter-switch-");
    private readonly Func<string>? _previousRoot = ZapretRuntimeDirectory.TestRoot;

    public ZapretEditionSwitchTests() => ZapretRuntimeDirectory.TestRoot = () => _directory.FullName;

    public void Dispose()
    {
        ZapretRuntimeDirectory.TestRoot = _previousRoot;
        _directory.Delete(recursive: true);
    }

    [Fact]
    public void Preflight_rejects_missing_runtime_invalid_options_and_missing_strategy_files()
    {
        var runner = new FakeProcessRunner();
        using var manager = new ZapretManager(runner: runner);
        const string args = "--wf-tcp=443 --dpi-desync=fake";
        Assert.Throws<FileNotFoundException>(() => manager.PrepareStrategyStart(null, args));
        InstallExecutable(ZapretEdition.V1);
        Assert.Throws<FileNotFoundException>(() => manager.PrepareStrategyStart(null, args, verifyPackage: true));
        Assert.Throws<ArgumentException>(() => manager.PrepareStrategyStart(null, "--unsupported"));

        string strategy = Path.Combine(ZapretUpdater.ZapretDir, "general.bat");
        File.WriteAllText(strategy,
            "start \"\" \"%BIN%winws.exe\" --wf-tcp=443 --hostlist=\"%LISTS%missing.txt\" --dpi-desync=fake");
        Assert.Throws<FileNotFoundException>(() => manager.PrepareStrategyStart(strategy, string.Empty));
        Assert.Empty(runner.StartCalls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Restore_is_attempted_only_after_an_unverified_replacement_stops(bool verified, bool refusesStop)
    {
        InstallExecutable(ZapretEdition.V1);
        InstallExecutable(ZapretEdition.V2);
        const string previousArgs = "--wf-tcp=443 --dpi-desync=fake";
        var original = new FakeProcessHandle(501);
        var restored = new FakeProcessHandle(502);
        var candidate = new FakeProcessHandle(601) { RefuseKill = refusesStop };
        var starts = new Queue<FakeProcessHandle>([original, restored]);
        var previousRunner = new FakeProcessRunner().OnStart(_ => true, _ => starts.Dequeue());
        var replacementRunner = new FakeProcessRunner().OnStart(_ => true, _ => candidate);
        using var previous = new ZapretManager(runner: previousRunner);
        using var replacement = new ZapretManager(ZapretEdition.V2, runner: replacementRunner);
        previous.Start(previousArgs);
        var launch = replacement.PrepareStrategyStart(null, "--wf-tcp-out=443");
        var restore = previous.SuspendOwnedStrategy();
        launch();

        try
        {
            ZapretEditionSwitch.RestoreIfFailed(restore, verified, replacement, replacement.TryStop);
            if (verified || refusesStop)
            {
                Assert.Single(previousRunner.StartCalls);
                Assert.Equal(candidate.Pid, replacement.Pid);
            }
            else
            {
                Assert.Equal(restored.Pid, previous.Pid);
                Assert.True(candidate.HasExited);
                Assert.Equal(previousRunner.StartCalls[0].Arguments.ToArray(), previousRunner.StartCalls[1].Arguments.ToArray());
            }
        }
        finally { candidate.RefuseKill = false; }
    }

    private static void InstallExecutable(ZapretEdition edition)
    {
        string path = ZapretUpdater.GetWinwsExePath(edition);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "process fixture");
    }
}
