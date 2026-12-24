using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class ZapretUpdaterAtomicityTests : IDisposable
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly Func<string>? _originalTestRoot = ZapretRuntimeDirectory.TestRoot;
    private string Live => Path.Combine(_root, "zapret");

    public ZapretUpdaterAtomicityTests() => ZapretRuntimeDirectory.TestRoot = () => _root;

    public void Dispose()
    {
        ZapretRuntimeDirectory.TestRoot = _originalTestRoot;
        Directory.Delete(_root, recursive: true);
    }

    private Task PublishWhileContended(Action accessPackage) => PublishWhileContended(() =>
    {
        accessPackage();
        return Task.CompletedTask;
    });

    private async Task PublishWhileContended(Func<Task> accessPackage)
    {
        Directory.CreateDirectory(Live);
        File.WriteAllText(Path.Combine(Live, "version.txt"), "old");
        var staged = Path.Combine(_root, "staged");
        Directory.CreateDirectory(Path.Combine(staged, "lists"));
        File.WriteAllText(Path.Combine(staged, "version.txt"), "new");
        File.WriteAllText(Path.Combine(staged, "lists", "ipset-all.txt"), "192.0.2.0/24");

        var contended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalObserver = ZapretRuntimeDirectory.TestLockContended;
        ZapretRuntimeDirectory.TestLockContended = () => contended.TrySetResult();
        var access = Task.CompletedTask;
        try
        {
            using var publisher = File.Open(Path.Combine(_root, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            Directory.Move(Live, Live + ".previous");
            access = Task.Run(accessPackage, TestContext.Current.CancellationToken);
            var first = await Task.WhenAny(contended.Task, access).WaitAsync(WaitTimeout, TestContext.Current.CancellationToken);
            Assert.Same(contended.Task, first);
            Assert.False(Directory.Exists(Live));
            Directory.Move(staged, Live);
            Directory.Delete(Live + ".previous", recursive: true);
        }
        finally
        {
            ZapretRuntimeDirectory.TestLockContended = originalObserver;
            await access.WaitAsync(WaitTimeout);
        }
    }

    [Fact]
    public void FailedReplacementRestoresTheCompletePreviousPackage()
    {
        Directory.CreateDirectory(Live);
        var previousFile = Path.Combine(Live, "version.txt");
        File.WriteAllText(previousFile, "previous");

        var staged = Directory.CreateDirectory(Path.Combine(_root, "staged")).FullName;
        var failure = new IOException("fixture publish failure");
        var error = Assert.Throws<IOException>(() => ZapretUpdater.PublishVerifiedPackage(staged, () =>
        {
            Assert.False(Directory.Exists(Live));
            throw failure;
        }));
        Assert.Same(failure, error);
        Assert.Equal("previous", File.ReadAllText(previousFile));
        Assert.False(Directory.Exists(Live + ".previous"));
    }
}
