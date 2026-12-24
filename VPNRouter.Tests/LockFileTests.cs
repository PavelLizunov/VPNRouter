#nullable enable

using System.Diagnostics;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class LockFileTests
{
    private static string NewLockPath() =>
        @"C:\VPNRouter\test\" + Guid.NewGuid().ToString("N") + ".lock";

    [Fact]
    public void AcquireInstance_FromTwoInstances_SecondGetsNoLockButDoesNotThrow()
    {
        var fs = new InMemoryFileSystem();
        var path = NewLockPath();
        var first = new LockFile(fs, path);
        var second = new LockFile(fs, path);

        first.AcquireInstance();

        var ex = Record.Exception(() => second.AcquireInstance());
        Assert.Null(ex);

        first.ReleaseInstance();
    }
}
