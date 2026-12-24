#nullable enable

using System.Text;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class HostsManagerTests
{
    private const string FakeHostsPath = @"C:\Test\Windows\System32\drivers\etc\hosts";

    private const string DiscordMarkerStart = "# === VPNRouter Discord hosts START ===";
    private const string DiscordMarkerEnd = "# === VPNRouter Discord hosts END ===";
    private const string FlowsealMarkerStart = "# === VPNRouter Flowseal hosts START ===";
    private const string FlowsealMarkerEnd = "# === VPNRouter Flowseal hosts END ===";
    private const int FinlandRangeStart = 10000;
    private const int FinlandRangeEnd = 10199;
    private const int FinlandCount = FinlandRangeEnd - FinlandRangeStart + 1;
    private const string DiscordIp = "104.25.158.178";

    private static HostsManager NewManager(IFileSystem fs, FakeProcessRunner? runner = null, IHttpClient? http = null)
        => new(fs, FakeHostsPath, http, runner ?? StubRunner()) { SystemDirectory = Path.GetTempPath() };

    [Fact]
    public void Install_CalledTwice_NeverDuplicatesDiscordBlock()
    {
        var fs = new InMemoryFileSystem();
        fs.Seed(FakeHostsPath, "127.0.0.1 localhost\n");
        var sut = NewManager(fs);

        var first = sut.InstallInstance();
        var second = sut.InstallInstance();

        Assert.True(first.success);
        Assert.True(second.success);
        Assert.Equal("Already installed", second.message);

        var content = fs.ReadAllText(FakeHostsPath);
        Assert.Equal(1, CountOccurrences(content, DiscordMarkerStart));
        Assert.Equal(1, CountOccurrences(content, DiscordMarkerEnd));

        var ipLines = content
            .Split('\n')
            .Count(l => l.StartsWith(DiscordIp, StringComparison.Ordinal));
        Assert.Equal(FinlandCount, ipLines);
    }

    [Fact]
    public void RoundTrip_InstallThenUninstall_RestoresOriginalContent()
    {
        var original =
            "127.0.0.1 localhost\n" +
            "::1 localhost\n" +
            "127.0.0.1 dev.example.com\n" +
            "0.0.0.0 ads.evil.tld\n";
        var fs = new InMemoryFileSystem();
        fs.Seed(FakeHostsPath, original);
        var sut = NewManager(fs);

        Assert.True(sut.InstallInstance().success);
        Assert.Contains(DiscordMarkerStart, fs.ReadAllText(FakeHostsPath));

        Assert.True(sut.UninstallInstance().success);
        var afterUninstall = fs.ReadAllText(FakeHostsPath);

        Assert.DoesNotContain(DiscordMarkerStart, afterUninstall);
        Assert.DoesNotContain(DiscordMarkerEnd, afterUninstall);
        Assert.DoesNotContain("finland", afterUninstall);

        foreach (var line in original.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            Assert.Contains(line, afterUninstall);
    }

    [Theory]
    [InlineData(false, DiscordMarkerStart)]
    [InlineData(true, FlowsealMarkerStart)]
    [InlineData(false, DiscordMarkerStart + "\n" + DiscordMarkerStart + "\n" + DiscordMarkerEnd)]
    [InlineData(true, FlowsealMarkerStart + "\n" + FlowsealMarkerStart + "\n" + FlowsealMarkerEnd)]
    [InlineData(false, DiscordMarkerEnd)]
    [InlineData(true, FlowsealMarkerEnd)]
    [InlineData(false, DiscordMarkerStart + "\n" + FlowsealMarkerEnd + "\n" + DiscordMarkerEnd)]
    [InlineData(true, FlowsealMarkerStart + "\n" + DiscordMarkerEnd + "\n" + FlowsealMarkerEnd)]
    [InlineData(false, DiscordMarkerStart + "\n" + FlowsealMarkerStart + "\n" + FlowsealMarkerEnd + "\n" + DiscordMarkerEnd)]
    [InlineData(true, FlowsealMarkerStart + "\n" + DiscordMarkerStart + "\n" + DiscordMarkerEnd + "\n" + FlowsealMarkerEnd)]
    [InlineData(false, DiscordMarkerStart + "\n" + DiscordMarkerEnd + "\n" + FlowsealMarkerStart)]
    [InlineData(true, FlowsealMarkerStart + "\n" + FlowsealMarkerEnd + "\n" + DiscordMarkerStart)]
    public void Uninstall_MalformedManagedMarkers_LeavesHostsAndDnsUntouched(bool removeFlowseal, string markers)
    {
        var original = $"127.0.0.1 localhost\r\n{markers.Replace("\n", "\r\n")}\r\n10.0.0.1 keep-me";
        var fs = new InMemoryFileSystem();
        fs.Seed(FakeHostsPath, original);
        var runner = StubRunner();
        var sut = NewManager(fs, runner);

        var (ok, message) = removeFlowseal ? sut.UninstallFlowsealInstance() : sut.UninstallInstance();

        Assert.False(ok);
        Assert.Contains("VPNRouter", message, StringComparison.Ordinal);
        AssertHostsUntouched(fs, runner, original);
    }

    [Theory]
    [InlineData("185.199.109.133 release-assets.githubusercontent.com", false)]
    [InlineData("185.199.109.133 RELEASE-ASSETS.GitHubUserContent.com", false)]
    [InlineData("185.199.109.133 release-assets.githubusercontent.com.", false)]
    [InlineData("185.199.109.133 objects.githubusercontent.com", false)]
    [InlineData("140.82.121.3 github.com", false)]
    [InlineData("140.82.121.6 api.github.com", false)]
    [InlineData("185.199.109.133 raw.githubusercontent.com", true)]
    [InlineData("185.199.108.133 avatars.githubusercontent.com", true)]
    [InlineData("149.154.167.220 telegram.org", true)]
    [InlineData("104.25.158.178 finland10000.discord.media", true)]
    [InlineData("127.0.0.1 localhost", true)]
    public void StripUpdatePathGitHubPins_KeepsExpectedHosts(string line, bool kept)
    {
        var result = HostsManager.StripUpdatePathGitHubPins(new[] { line });
        Assert.Equal(kept, result.Count == 1 && result[0] == line);
    }

    private static void AssertHostsUntouched(InMemoryFileSystem fs, FakeProcessRunner runner, string original)
    {
        Assert.Equal(original, fs.ReadAllText(FakeHostsPath));
        Assert.DoesNotContain(fs.AccessLog, call => call.StartsWith("Write", StringComparison.Ordinal)
            || call.StartsWith("Append", StringComparison.Ordinal));
        Assert.Empty(runner.RunCalls);
    }

    private static FakeProcessRunner StubRunner()
    {
        var runner = new FakeProcessRunner();
        runner.OnRun(_ => true,
            new ProcessResult(ExitCode: 0, Stdout: "", Stderr: "",
                Duration: TimeSpan.FromMilliseconds(10), TimedOut: false));
        return runner;
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        if (string.IsNullOrEmpty(needle)) return 0;
        var count = 0;
        var idx = 0;
        while ((idx = haystack.IndexOf(needle, idx, StringComparison.Ordinal)) != -1)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }
}
