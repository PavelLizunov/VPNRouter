#nullable enable

using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;
using VPNRouter.Core;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

/// <summary>
/// Characterization tests for <see cref="ZapretUpdater.DownloadAndExtractAsync"/>: how a Flowseal GitHub release
/// becomes an installed zapret folder, and which <see cref="ZapretErrorCategory"/> each failure gets.
/// The test host redirects the runtime to an isolated temporary directory.
/// </summary>
public sealed class ZapretUpdaterDownloadTests : IDisposable
{
    private const string ReleaseTag = "1.10.4";
    private const string ApiUrl = "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/tags/1.10.4";
    private const string ZipUrl = "https://github.com/Flowseal/zapret-discord-youtube/releases/download/1.10.4/zapret-discord-youtube-1.10.4.zip";

    private static readonly ILogger SilentLogger = new LoggerConfiguration().CreateLogger();

    private readonly string _originalDataDir;
    private readonly string _tempDataDir;

    public ZapretUpdaterDownloadTests()
    {
        _originalDataDir = AppPaths.DataDir;
        var tempRoot = ResolveTestDirectory(new DirectoryInfo(Path.GetTempPath()));
        _tempDataDir = Path.Combine(tempRoot, $"vpnrouter-zapret-download-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDataDir);
        AppPaths.OverrideDataDir(_tempDataDir);
    }

    private static string ResolveTestDirectory(DirectoryInfo directory)
    {
        if (directory.Parent is not { } parent) return directory.FullName;
        if (directory.ResolveLinkTarget(returnFinalTarget: true) is DirectoryInfo target) return ResolveTestDirectory(target);
        return Path.Combine(ResolveTestDirectory(parent), directory.Name);
    }

    public void Dispose()
    {
        AppPaths.OverrideDataDir(_originalDataDir);
        try { Directory.Delete(_tempDataDir, recursive: true); }
        catch { }
    }

    private static byte[] Zip(params (string Path, string Content)[] entries) =>
        ZipBytes(entries.Select(entry => (entry.Path, Encoding.UTF8.GetBytes(entry.Content))).ToArray());

    private static byte[] ZipBytes(params (string Path, byte[] Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                using var stream = archive.CreateEntry(path).Open();
                stream.Write(content);
            }
        }
        return ms.ToArray();
    }

    private const int PeOffset = 0x80;
    private const int CoffOffset = PeOffset + 4;
    private const int OptionalOffset = CoffOffset + 20;
    private const int SectionOffset = OptionalOffset + 240;

    private static byte[] PeImage(string component)
    {
        // One file-backed section of zeroes. These fixtures are only read as binary data.
        var driver = component.EndsWith(".sys", StringComparison.Ordinal);
        var bytes = new byte[1024];
        void Word(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), value);
        void Dword(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        void Qword(int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset), value);

        "MZ"u8.CopyTo(bytes);
        Dword(0x3c, PeOffset);
        "PE\0\0"u8.CopyTo(bytes.AsSpan(PeOffset));
        Word(CoffOffset, 0x8664); // AMD64
        Word(CoffOffset + 2, 1);
        Word(CoffOffset + 16, 240);
        Word(CoffOffset + 18, component.EndsWith(".dll", StringComparison.Ordinal) ? (ushort)0x2022 : (ushort)0x0022);

        Word(OptionalOffset, 0x20b); // PE32+
        Dword(OptionalOffset + 4, 512); // SizeOfCode
        Dword(OptionalOffset + 16, 0x1000); // AddressOfEntryPoint
        Dword(OptionalOffset + 20, 0x1000); // BaseOfCode
        Qword(OptionalOffset + 24, 0x140000000);
        Dword(OptionalOffset + 32, 0x1000); // SectionAlignment
        Dword(OptionalOffset + 36, 512); // FileAlignment
        Word(OptionalOffset + 40, 6); // MajorOperatingSystemVersion
        Word(OptionalOffset + 48, 6); // MajorSubsystemVersion
        Dword(OptionalOffset + 56, 0x2000); // SizeOfImage
        Dword(OptionalOffset + 60, 512); // SizeOfHeaders
        Word(OptionalOffset + 68, driver ? (ushort)1 : (ushort)3);
        Qword(OptionalOffset + 72, 0x100000); // Stack reserve/commit and heap reserve/commit
        Qword(OptionalOffset + 80, 0x1000);
        Qword(OptionalOffset + 88, 0x100000);
        Qword(OptionalOffset + 96, 0x1000);
        Dword(OptionalOffset + 108, 16);
        Dword(OptionalOffset + 120, 0x1040); // Import directory with a terminating, zeroed descriptor
        Dword(OptionalOffset + 124, 20);
        Dword(OptionalOffset + 176, 0x1060); // GlobalPtr has an address but no size

        ".text"u8.CopyTo(bytes.AsSpan(SectionOffset));
        Dword(SectionOffset + 8, 512); // VirtualSize
        Dword(SectionOffset + 12, 0x1000); // VirtualAddress
        Dword(SectionOffset + 16, 512); // SizeOfRawData
        Dword(SectionOffset + 20, 512); // PointerToRawData
        Dword(SectionOffset + 36, 0x60000020); // Code, readable, executable
        return bytes;
    }

    private static byte[] Package(string prefix = "", string? service = null, string? strategy = null,
        Func<string, byte[]>? image = null, bool stockOffIpSet = false)
    {
        image ??= PeImage;
        List<(string Path, byte[] Content)> entries =
        [
            (prefix + "bin/winws.exe", image("winws.exe")), (prefix + "bin/WinDivert.dll", image("WinDivert.dll")),
            (prefix + "bin/cygwin1.dll", image("cygwin1.dll")), (prefix + "bin/WinDivert64.sys", image("WinDivert64.sys")),
            (prefix + "service.bat", Encoding.UTF8.GetBytes(service ?? "@echo off")), (prefix + "utils/test zapret.ps1", "# fixture"u8.ToArray()),
            (prefix + "utils/check_updates.enabled", "enabled"u8.ToArray()), (prefix + "lists/list-general.txt", "example.com"u8.ToArray()),
            (prefix + "lists/ipset-all.txt", (stockOffIpSet ? "203.0.113.113/32\r\n"u8 : "203.0.113.0/24"u8).ToArray()),
            (prefix + "general.bat", Encoding.UTF8.GetBytes(strategy ?? "start \"\" \"%BIN%winws.exe\" --wf-tcp=443 --dpi-desync=fake"))
        ];
        if (stockOffIpSet) entries.Add((prefix + "lists/ipset-all.txt.backup", "203.0.113.0/24"u8.ToArray()));
        return ZipBytes(entries.ToArray());
    }

    private static string ReleaseJson(string? zipUrl, byte[]? archive = null, string? zipball = null, string tag = ReleaseTag)
    {
        var assets = new List<object> { new { name = "release-notes.zip", browser_download_url = "https://x.test/notes.zip", size = 10 } };
        if (zipUrl != null)
            assets.Add(new { name = $"zapret-discord-youtube-{tag}.zip", browser_download_url = zipUrl, size = archive?.Length,
                digest = archive is null ? null : "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(archive)) });
        return zipball == null
            ? JsonSerializer.Serialize(new { tag_name = tag, assets })
            : JsonSerializer.Serialize(new { tag_name = tag, assets, zipball_url = zipball });
    }

    private static (ZapretUpdater Updater, FakeHttpClient Http, List<string> Status) Create(FakeHttpClient http)
    {
        var updater = new ZapretUpdater(SilentLogger, http);
        var status = new List<string>();
        updater.StatusChanged += status.Add;
        return (updater, http, status);
    }

    // ---- installation ----

    [Fact]
    public async Task Download_ReleaseWithSingleTopFolder_UnwrapsItInstallsFilesAndTakesVersionFromServiceBat()
    {
        var zip = Package("zapret-discord-youtube-1.10.4/", service: "@echo off\r\nset \"LOCAL_VERSION=v1.10.4\"\r\n");
        var http = new FakeHttpClient()
            .Setup(ApiUrl, ReleaseJson(ZipUrl, zip))
            .SetupStream(ZipUrl, zip);
        var (updater, _, status) = Create(http);

        await updater.DownloadAndExtractAsync(TestContext.Current.CancellationToken);

        Assert.True(ZapretUpdater.IsInstalled());
        Assert.Equal("example.com", File.ReadAllText(Path.Combine(ZapretUpdater.ListsDir, "list-general.txt")));
        Assert.True(File.Exists(Path.Combine(ZapretUpdater.ZapretDir, "general.bat")));
        Assert.Equal("v1.10.4", File.ReadAllText(ZapretUpdater.VersionFilePath));
        Assert.Equal("v1.10.4", ZapretUpdater.GetLocalVersion());
        Assert.Equal(
            new[] { "Fetching release info...", "Downloading 1.10.4...", "Extracting...", "Installing...", "Installed v1.10.4" },
            status);

        var api = Assert.Single(http.SentRequests);
        Assert.Equal(ApiUrl, api.Uri.ToString());
        Assert.Equal("application/vnd.github.v3+json", api.Headers!["Accept"]);
        var download = Assert.Single(http.SentStreamingRequests);
        Assert.Equal(ZipUrl, download.Uri.ToString());
        Assert.Equal(TimeSpan.FromMinutes(5), download.Timeout);
    }

    // ---- failures before the install step (run everywhere) ----------------------------------------

    [Fact]
    public async Task Download_IncompleteRuntimeCannotReplaceWorkingPackage()
    {
        await InstallPreviousFixture();
        var broken = Package(strategy: "rem no launch command");
        await Assert.ThrowsAsync<ZapretDownloadException>(() => InstallFixture(broken));
        Assert.Equal("1.9.7", ZapretUpdater.GetLocalVersion());
    }

    private static async Task InstallPreviousFixture()
    {
        await InstallFixture();
        File.WriteAllText(ZapretUpdater.VersionFilePath, "1.9.7");
    }

    private static Task InstallFixture(byte[]? zip = null)
    {
        zip ??= Package();
        var http = new FakeHttpClient()
            .Setup(ApiUrl, ReleaseJson(ZipUrl, zip))
            .SetupStream(ZipUrl, zip);
        return Create(http).Updater.DownloadAndExtractAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Download_DigestMismatchDoesNotCreateAnInstallation()
    {
        var zip = Zip(("bin/winws.exe", "fixture"));
        var different = (byte[])zip.Clone();
        different[^1] ^= 1;
        var http = new FakeHttpClient()
            .Setup(ApiUrl, ReleaseJson(ZipUrl, zip))
            .SetupStream(ZipUrl, different);
        var (updater, _, _) = Create(http);

        var ex = await Assert.ThrowsAsync<ZapretDownloadException>(
            () => updater.DownloadAndExtractAsync(TestContext.Current.CancellationToken));
        Assert.Equal(ZapretErrorCategory.Corrupted, ex.Category);
        Assert.False(ZapretUpdater.IsInstalled());
    }
}
