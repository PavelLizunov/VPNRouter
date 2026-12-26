#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class SingBoxManagerConcurrentStopTests
{
    private static SingBoxSettings BuildIdleSettings()
    {
        return new SingBoxSettings
        {
            ExecutablePath = Path.Combine(Path.GetTempPath(), "nonexistent-sing-box-for-b2-test.exe"),
        };
    }



    [Fact]
    public async Task ConcurrentStop_ManyThreads_NoExceptionThrown()
    {
        using var mgr = new SingBoxManager(BuildIdleSettings());

        await SingBoxManagerConcurrency.RunTogetherAsync(100, mgr.Stop, TestContext.Current.CancellationToken);

        Assert.Equal(SingBoxState.Stopped, mgr.State);
    }

    [Fact]
    public void SequentialStop_AfterFirstStop_StillExecutesBody()
    {
        using var mgr = new SingBoxManager(BuildIdleSettings());

        mgr.Stop();
        Assert.Equal(SingBoxState.Stopped, mgr.State);

        mgr.Stop();
        Assert.Equal(SingBoxState.Stopped, mgr.State);

        mgr.Stop();
        Assert.Equal(SingBoxState.Stopped, mgr.State);
    }

    private static string FindRepoFile(string startDir, params string[] segments)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            var candidate = Path.Combine((new[] { dir.FullName }).Concat(segments).ToArray());
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return Path.Combine((new[] { Environment.CurrentDirectory }).Concat(segments).ToArray());
    }
}

internal static class SingBoxManagerConcurrency
{
    internal static async Task RunTogetherAsync(int count, Action action, CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = cancellation.Token;
        using var barrier = new Barrier(count);
        var tasks = new List<Task>(count);
        try
        {
            // Blocking at the barrier must leave the thread pool free to run other work.
            for (int i = 0; i < count; i++)
            {
                tasks.Add(Task.Factory.StartNew(() =>
                {
                    barrier.SignalAndWait(token);
                    action();
                }, token, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            }
        }
        catch (Exception ex)
        {
            // A failed thread start leaves the barrier short. Unblock and join all earlier workers.
            cancellation.Cancel();
            tasks.Add(Task.FromException(ex));
        }

        await Task.WhenAll(tasks);
    }
}
