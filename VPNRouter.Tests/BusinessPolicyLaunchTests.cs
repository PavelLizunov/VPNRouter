using System.Security.Cryptography;
using System.Text.Json;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class BusinessPolicyLaunchTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "policy-launch-test-" + Guid.NewGuid().ToString("N"));

    public BusinessPolicyLaunchTests() => Directory.CreateDirectory(_directory);

    internal static BusinessPolicySnapshot Policy(long revision = 7) => new(
        "test-policy", "fixture-key", revision, 1794657600, true,
        [new BusinessPolicyRule("example.com", "direct", "")], new string('A', 64));

    private static void EmitMarker(BusinessPolicyLaunch launch)
    {
        if (OperatingSystem.IsMacOS())
            launch.ObservePrivilegedStartup("\u001b[36mINFO\u001b[0m[0000] sing-box started (0.12s)");
        else
            File.AppendAllText(launch.LogPath, "INFO sing-box started (0.12s)\n");
    }

    [Fact]
    public async Task PackagedCore_AcknowledgesOwnedLaunchWithoutNetworkAccess()
    {
        var directory = Environment.GetEnvironmentVariable("VPNROUTER_BUSINESS_SHARED_PAYLOAD_DIR");
        Assert.SkipUnless(!string.IsNullOrEmpty(directory), "Runs in native package CI.");
        var binary = Path.Combine(directory!, OperatingSystem.IsWindows() ? "sing-box.exe" : "sing-box");
        Assert.True(File.Exists(binary));
        using var launch = new BusinessPolicyLaunch("{}", Policy(), _directory);
        var request = new ProcessRequest(binary, ["run", "-c", launch.ConfigPath], _directory);
        using var handle = new ProcessRunner().Start(request, process =>
        {
            if (OperatingSystem.IsMacOS())
                process.ErrorLine += (_, line) => launch.ObservePrivilegedStartup(line);
        });
        try
        {
            launch.Bind(handle);
            await launch.WaitForAcknowledgementAsync(() => launch.IsOwnedLive(handle), TestContext.Current.CancellationToken);
            Assert.True(launch.Acknowledged);
        }
        finally
        {
            handle.SuppressExitedEvent();
            handle.Kill(entireProcessTree: false);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await handle.WaitForExitAsync(deadline.Token);
        }
    }

    [Theory]
    [InlineData("INFO[0001] sing-box started (0.12s)", true)]
    [InlineData("\u001b[36mINFO\u001b[0m[0000] sing-box started (0s)", true)]
    [InlineData("INFO sing-box started (0s)", false)]
    [InlineData("INFO[0000] outbound: sing-box started (0s)", false)]
    [InlineData("INFO[0000] sing-box started (0s) extra", false)]
    [InlineData("INFO[0001 sing-box started (0s)", false)]
    [InlineData("INFO[000x] sing-box started (0s)", false)]
    [InlineData("WARN[0000] sing-box started (0s)", false)]
    public void PrivilegedMarker_RequiresExactCorePrefixAndMessage(string line, bool expected)
    {
        Assert.Equal(expected, BusinessPolicyLaunch.IsPrivilegedAcknowledgement(line));
        Assert.Equal(line == "INFO sing-box started (0s)", BusinessPolicyLaunch.IsAcknowledgement(line));
    }

    [Fact]
    public async Task Launch_EarlyCoreMarker_AcknowledgesExactPrivateConfig()
    {
        const string source = "{\"route\":{\"final\":\"proxy\"},\"log\":{\"disabled\":true}}";
        using var launch = new BusinessPolicyLaunch(source, Policy(), _directory);
        using var handle = new FakeProcessHandle(100);
        launch.Bind(handle);
        // sing-box can write this before ProcessRunner.Start returns its handle.
        EmitMarker(launch);
        await launch.WaitForAcknowledgementAsync(() => launch.IsOwnedLive(handle), TestContext.Current.CancellationToken);
        Assert.True(launch.Acknowledged);
        var bytes = File.ReadAllBytes(launch.ConfigPath);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), launch.ConfigurationDigest);
        using var effective = JsonDocument.Parse(bytes);
        Assert.Equal("proxy", effective.RootElement.GetProperty("route").GetProperty("final").GetString());
        var log = effective.RootElement.GetProperty("log");
        Assert.False(log.GetProperty("disabled").GetBoolean());
        Assert.False(log.GetProperty("timestamp").GetBoolean());
        Assert.Equal("info", log.GetProperty("level").GetString());
        Assert.Equal(OperatingSystem.IsMacOS() ? string.Empty : launch.LogPath, log.GetProperty("output").GetString());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(Path.GetDirectoryName(launch.ConfigPath)!));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(launch.ConfigPath));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Launch_OldLogAndSamePid_DoNotAcknowledgeReplacement(bool changeConfig)
    {
        using var prior = new BusinessPolicyLaunch("{}", Policy(), _directory);
        var replacement = changeConfig ? "{\"route\":{\"final\":\"proxy\"}}" : "{}";
        using var next = new BusinessPolicyLaunch(replacement, Policy(8), _directory);
        using var priorHandle = new FakeProcessHandle(100);
        using var nextHandle = new FakeProcessHandle(100);
        prior.Bind(priorHandle);
        next.Bind(nextHandle);
        EmitMarker(prior);
        await prior.WaitForAcknowledgementAsync(() => prior.IsOwnedLive(priorHandle), TestContext.Current.CancellationToken);
        using var cancel = new CancellationTokenSource();
        var pending = next.WaitForAcknowledgementAsync(() => next.IsOwnedLive(nextHandle), cancel.Token);
        Assert.False(pending.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(next.Acknowledged);
        Assert.NotEqual(prior.LaunchId, next.LaunchId);
        Assert.NotEqual(prior.ConfigPath, next.ConfigPath);
        Assert.NotEqual(prior.LogPath, next.LogPath);
        // Only file logging embeds a unique path in otherwise identical JSON.
        if (OperatingSystem.IsMacOS() && !changeConfig)
            Assert.Equal(prior.ConfigurationDigest, next.ConfigurationDigest);
        else
            Assert.NotEqual(prior.ConfigurationDigest, next.ConfigurationDigest);
        Assert.False(next.IsOwnedLive(priorHandle));
        EmitMarker(next);
        await next.WaitForAcknowledgementAsync(() => next.IsOwnedLive(nextHandle), TestContext.Current.CancellationToken);
        Assert.True(next.Acknowledged);
    }

    [Theory]
    [InlineData("INFO sing-box started (0.12s)", true)]
    [InlineData("INFO sing-box started (0s)", true)]
    [InlineData("ERROR sing-box started (0.12s)", false)]
    [InlineData("INFO outbound/proxy: sing-box started (0.12s)", false)]
    [InlineData("INFO sing-box started (NaNs)", false)]
    [InlineData("INFO sing-box started (-1s)", false)]
    [InlineData("INFO sing-box started (1e6s)", false)]
    [InlineData("INFO sing-box started (0.12s) extra", false)]
    public void Marker_RequiresExactCoreSuccessfulStart(string line, bool expected) =>
        Assert.Equal(expected, BusinessPolicyLaunch.IsAcknowledgement(line));

    [Fact]
    public async Task Launch_ExitOrOwnershipChange_RejectsEvenWithMarker()
    {
        using var launch = new BusinessPolicyLaunch("{}", Policy(), _directory);
        using var handle = new FakeProcessHandle(100);
        launch.Bind(handle);
        EmitMarker(launch);
        await Assert.ThrowsAsync<InvalidDataException>(() => launch.WaitForAcknowledgementAsync(
            () => false, TestContext.Current.CancellationToken));
        handle.SignalExit(1);
        await Assert.ThrowsAsync<InvalidDataException>(() => launch.WaitForAcknowledgementAsync(
            () => true, TestContext.Current.CancellationToken));
        Assert.False(launch.Acknowledged);
    }

    [Fact]
    public async Task Launch_NoMarker_DeadlineDoesNotReportAcceptance()
    {
        using var launch = new BusinessPolicyLaunch("{}", Policy(), _directory);
        using var handle = new FakeProcessHandle(100);
        launch.Bind(handle);
        await Assert.ThrowsAsync<InvalidDataException>(() => launch.WaitForAcknowledgementAsync(
            () => true, TestContext.Current.CancellationToken, timeout: TimeSpan.Zero));
        Assert.False(launch.Acknowledged);
    }

    [Fact]
    public async Task Launch_LogWithoutCompleteMarkerOrOverLimit_FailsClosed()
    {
        using var launch = new BusinessPolicyLaunch("{}", Policy(), _directory);
        using var handle = new FakeProcessHandle(100);
        launch.Bind(handle);
        File.AppendAllText(launch.LogPath, "INFO sing-box started (0.12s)");
        using var cancel = new CancellationTokenSource();
        var pending = launch.WaitForAcknowledgementAsync(() => true, cancel.Token);
        Assert.False(pending.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        File.AppendAllText(launch.LogPath, new string('x', 1024 * 1024 + 1));
        await Assert.ThrowsAsync<InvalidDataException>(() => launch.WaitForAcknowledgementAsync(
            () => true, TestContext.Current.CancellationToken,
            timeout: OperatingSystem.IsMacOS() ? TimeSpan.FromMilliseconds(200) : null));
        Assert.False(launch.Acknowledged);
    }

    [Fact]
    public void DiagnosticTail_IsBoundedAndRedacted_WithoutChangingAcknowledgementLog()
    {
        using var launch = new BusinessPolicyLaunch("{}", Policy(), _directory);
        const string secret = "synthetic-private-reader-not-live";
        File.WriteAllText(launch.LogPath, new string('x', 70 * 1024) + "\nINFO token=" + secret +
            "\nERROR synthetic network failure\n");
        var tail = launch.ReadRedactedDiagnosticTail();
        Assert.DoesNotContain(secret, tail);
        Assert.Contains("synthetic network failure", tail);
        Assert.True(tail.Length <= 64 * 1024);
        Assert.Contains(secret, File.ReadAllText(launch.LogPath));
        Assert.False(launch.Acknowledged);
    }

    [Fact]
    public void Launch_DisposeRemovesOnlyItsOwnedFiles()
    {
        var retained = Path.Combine(_directory, "unrelated.json");
        File.WriteAllText(retained, "{}");
        var launch = new BusinessPolicyLaunch("{}", Policy(), _directory);
        var config = launch.ConfigPath;
        var log = launch.LogPath;
        launch.Dispose();
        launch.Dispose();
        Assert.False(File.Exists(config));
        Assert.False(File.Exists(log));
        Assert.True(File.Exists(retained));
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
    }
}
