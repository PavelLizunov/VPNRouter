#nullable enable

using System.Runtime.InteropServices;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class IProcessRunnerContractTests
{
    private static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    [Fact]
    public async Task RunAsync_TimeoutExceeded_KillsAndReturnsTimedOut()
    {
        if (!IsWindows) return;

        var runner = new ProcessRunner();
        var request = new ProcessRequest(
            ExecutablePath: "cmd.exe",
            Arguments: new[] { "/c", "ping", "-n", "30", "127.0.0.1" },
            Timeout: TimeSpan.FromMilliseconds(500));

        var startedAt = DateTime.UtcNow;
        var result = await runner.RunAsync(request, TestContext.Current.CancellationToken);
        var elapsed = DateTime.UtcNow - startedAt;

        Assert.True(result.TimedOut, "Expected TimedOut=true on timeout");
        Assert.True(elapsed < TimeSpan.FromSeconds(5),
            $"Expected fast kill; took {elapsed.TotalSeconds}s");
    }
}
