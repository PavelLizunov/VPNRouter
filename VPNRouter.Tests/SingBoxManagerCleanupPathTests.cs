#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class SingBoxManagerCleanupPathTests
{
    private static SingBoxSettings BuildIdleSettings()
    {
        return new SingBoxSettings
        {
            ExecutablePath = Path.Combine(Path.GetTempPath(), "nonexistent-sing-box-for-b1-test.exe"),
        };
    }

    [Fact]
    public async Task ConcurrentDispose_ManyThreads_NoExceptionThrown()
    {
        using var mgr = new SingBoxManager(BuildIdleSettings());

        await SingBoxManagerConcurrency.RunTogetherAsync(50, mgr.Dispose, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Dispose_LeavesManagerInTerminalState()
    {
        var mgr = new SingBoxManager(BuildIdleSettings());
        mgr.Dispose();

        Assert.Equal(SingBoxState.Stopped, mgr.State);

        mgr.Dispose();
        mgr.Dispose();
        mgr.Dispose();
    }

    private static string FindRepoFile(params string[] segments)
    {
        var thisAssembly = typeof(SingBoxManager).Assembly;
        var coreDir = Path.GetDirectoryName(thisAssembly.Location)!;

        var dir = new DirectoryInfo(coreDir);
        while (dir != null)
        {
            var candidate = Path.Combine((new[] { dir.FullName }).Concat(segments).ToArray());
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return Path.Combine((new[] { Environment.CurrentDirectory }).Concat(segments).ToArray());
    }
}
