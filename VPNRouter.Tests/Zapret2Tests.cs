#nullable enable

using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Serilog;
using VPNRouter.App.ViewModels;
using VPNRouter.App.Views.Pages;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class Zapret2Tests : IDisposable
{
    private const string V2Tag = "2.0.0";
    private const string V2ApiUrl = "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/tags/2.0.0";
    private const string V2ZipUrl = "https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip";

    private static readonly ILogger SilentLogger = new LoggerConfiguration().CreateLogger();

    private readonly string _originalDataDir;
    private readonly string _tempDataDir;
    private readonly List<MainWindowViewModel> _models = new();

    public Zapret2Tests()
    {
        _originalDataDir = AppPaths.DataDir;
        var tempRoot = ResolveTestDirectory(new DirectoryInfo(Path.GetTempPath()));
        _tempDataDir = Path.Combine(tempRoot, $"vpnrouter-zapret2-tests-{Guid.NewGuid():N}");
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
        foreach (var vm in _models)
        {
            try { vm.Dispose(); }
            catch { }
        }
        AppPaths.OverrideDataDir(_originalDataDir);
        try { Directory.Delete(_tempDataDir, recursive: true); }
        catch { }
    }

    private const int PeOffset = 0x80;
    private const int CoffOffset = PeOffset + 4;
    private const int OptionalOffset = CoffOffset + 20;
    private const int SectionOffset = OptionalOffset + 240;

    private static byte[] PeImage(string component)
    {
        var driver = component.EndsWith(".sys", StringComparison.Ordinal);
        var bytes = new byte[1024];
        void Word(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), value);
        void Dword(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        void Qword(int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset), value);

        "MZ"u8.CopyTo(bytes);
        Dword(0x3c, PeOffset);
        "PE\0\0"u8.CopyTo(bytes.AsSpan(PeOffset));
        Word(CoffOffset, 0x8664);
        Word(CoffOffset + 2, 1);
        Word(CoffOffset + 16, 240);
        Word(CoffOffset + 18, component.EndsWith(".dll", StringComparison.Ordinal) ? (ushort)0x2022 : (ushort)0x0022);

        Word(OptionalOffset, 0x20b);
        Dword(OptionalOffset + 4, 512);
        Dword(OptionalOffset + 16, 0x1000);
        Dword(OptionalOffset + 20, 0x1000);
        Qword(OptionalOffset + 24, 0x140000000);
        Dword(OptionalOffset + 32, 0x1000);
        Dword(OptionalOffset + 36, 512);
        Word(OptionalOffset + 40, 6);
        Word(OptionalOffset + 48, 6);
        Dword(OptionalOffset + 56, 0x2000);
        Dword(OptionalOffset + 60, 512);
        Word(OptionalOffset + 68, driver ? (ushort)1 : (ushort)3);
        Qword(OptionalOffset + 72, 0x100000);
        Qword(OptionalOffset + 80, 0x1000);
        Qword(OptionalOffset + 88, 0x100000);
        Qword(OptionalOffset + 96, 0x1000);
        Dword(OptionalOffset + 108, 16);
        Dword(OptionalOffset + 120, 0x1040);
        Dword(OptionalOffset + 124, 20);
        Dword(OptionalOffset + 176, 0x1060);

        ".text"u8.CopyTo(bytes.AsSpan(SectionOffset));
        Dword(SectionOffset + 8, 512);
        Dword(SectionOffset + 12, 0x1000);
        Dword(SectionOffset + 16, 512);
        Dword(SectionOffset + 20, 512);
        Dword(SectionOffset + 36, 0x60000020);
        return bytes;
    }

    private const string SampleV2Bat =
        "@echo off\r\n" +
        "start \"zapret: general\" /min \"%BIN%winws2.exe\" --wf-tcp-out=80,443,%GameFilterTCP% --wf-udp-out=443,%GameFilterUDP% ^\r\n" +
        "--lua-init=@\"%LUA%zapret-lib.lua\" --lua-init=@\"%LUA%zapret-antidpi.lua\" --lua-init=@\"%LUA%blobs.lua\" %YoutubeWSOptions% ^\r\n" +
        "\r\n" +
        "--filter-tcp=443 --hostlist=\"%LISTS%list-general.txt\" --hostlist=\"%LISTS%list-general-user.txt\" --lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero --new ^\r\n" +
        "%YoutubeWSProfile% ^\r\n" +
        "--filter-udp=443 --hostlist=\"%LISTS%list-general.txt\" --lua-desync=fake:repeats=6\r\n";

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

    private static byte[] PackageV2(string prefix = "zapret-discord-youtube-2.0.0/", bool includeWssizeRetry = true)
    {
        List<(string Path, byte[] Content)> entries =
        [
            (prefix + "bin/winws2.exe", PeImage("winws2.exe")),
            (prefix + "bin/WinDivert.dll", PeImage("WinDivert.dll")),
            (prefix + "bin/cygwin1.dll", PeImage("cygwin1.dll")),
            (prefix + "bin/WinDivert64.sys", PeImage("WinDivert64.sys")),
            (prefix + "service.bat", Encoding.UTF8.GetBytes("@echo off\r\nset \"LOCAL_VERSION=2.0.0\"\r\n")),
            (prefix + "lists/list-general.txt", "example.com\r\n"u8.ToArray()),
            (prefix + "lists/ipset-all.txt", "203.0.113.0/24\r\n"u8.ToArray()),
            (prefix + "lua/blobs.lua", "-- blobs\r\n"u8.ToArray()),
            (prefix + "lua/zapret-lib.lua", "-- lib\r\n"u8.ToArray()),
            (prefix + "lua/zapret-antidpi.lua", "-- antidpi\r\n"u8.ToArray()),
            (prefix + "lua/wssize-compensate.lua", "-- wssize\r\n"u8.ToArray()),
            (prefix + "general.bat", Encoding.UTF8.GetBytes(SampleV2Bat)),
        ];
        if (includeWssizeRetry)
            entries.Add((prefix + "lua/wssize-retry.lua", "-- retry\r\n"u8.ToArray()));
        return ZipBytes(entries.ToArray());
    }

    private static FakeHttpClient ReleaseV2(byte[] zip)
    {
        var digest = "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(zip));
        var json = JsonSerializer.Serialize(new
        {
            tag_name = V2Tag,
            assets = new object[]
            {
                new
                {
                    name = $"zapret-discord-youtube-{V2Tag}.zip",
                    browser_download_url = V2ZipUrl,
                    size = zip.Length,
                    digest
                }
            }
        });
        return new FakeHttpClient().Setup(V2ApiUrl, json).SetupStream(V2ZipUrl, zip);
    }

    [Theory]
    [InlineData(ZapretActions.YoutubeWsMode.Disabled, false, null)]
    [InlineData(ZapretActions.YoutubeWsMode.WsDisorder, true, "multidisorder:pos=1,midsld-1:ip_id=zero")]
    [InlineData(ZapretActions.YoutubeWsMode.WsDisorder2, true, "multidisorder:pos=1,sld+2,midsld+2,endhost-3:ip_id=zero")]
    [InlineData(ZapretActions.YoutubeWsMode.WsFake, true, "--blob=gz:0x00000000")]
    public void ExtractWinwsArgsFromLines_V2_HandlesBlankLinesLuaAndYoutubeWsModes(
        ZapretActions.YoutubeWsMode mode, bool expectProfile, string? expectedToken)
    {
        var lines = SampleV2Bat.Split("\r\n");
        var args = ZapretUpdater.ExtractWinwsArgsFromLines(
            lines, "%BIN%", "%LISTS%",
            ZapretActions.GameFilterMode.All, "1024-65535", "1024-65535",
            ZapretEdition.V2, "%LUA%", mode);

        Assert.NotNull(args);
        Assert.Contains("--wf-tcp-out=80,443,1024-65535", args);
        Assert.Contains("--wf-udp-out=443,1024-65535", args);
        Assert.Contains("--lua-init=@\"%LUA%zapret-lib.lua\"", args);
        Assert.Contains("--filter-udp=443", args);
        Assert.DoesNotContain("%YoutubeWSOptions%", args);
        Assert.DoesNotContain("%YoutubeWSProfile%", args);

        if (expectProfile)
        {
            Assert.Contains("--name=GooglevideoWS", args);
            Assert.Contains("wssize-compensate.lua", args);
            Assert.Contains("wssize-retry.lua", args);
            Assert.Contains(expectedToken!, args);
        }
        else
        {
            Assert.DoesNotContain("--name=GooglevideoWS", args);
            Assert.DoesNotContain("wssize-compensate.lua", args);
        }
    }

    [Theory]
    [InlineData(ZapretActions.GameFilterMode.Off, "--wf-tcp-out=80,443 ", "--wf-udp-out=443 ")]
    [InlineData(ZapretActions.GameFilterMode.All, "--wf-tcp-out=80,443,1024-65535 ", "--wf-udp-out=443,1024-65535 ")]
    [InlineData(ZapretActions.GameFilterMode.TcpOnly, "--wf-tcp-out=80,443,1024-65535 ", "--wf-udp-out=443 ")]
    [InlineData(ZapretActions.GameFilterMode.UdpOnly, "--wf-tcp-out=80,443 ", "--wf-udp-out=443,1024-65535 ")]
    public void ExtractWinwsArgsFromLines_V2_GameFilterModes_ExpandTcpAndUdpIndependently(
        ZapretActions.GameFilterMode mode, string expectedTcp, string expectedUdp)
    {
        var lines = SampleV2Bat.Split("\r\n");
        var args = ZapretUpdater.ExtractWinwsArgsFromLines(
            lines, "%BIN%", "%LISTS%", mode, "1024-65535", "1024-65535",
            ZapretEdition.V2, "%LUA%", ZapretActions.YoutubeWsMode.Disabled);

        Assert.NotNull(args);
        Assert.Contains(expectedTcp, args);
        Assert.Contains(expectedUdp, args);
    }

    [Fact]
    public async Task DownloadAndExtract_V2_UnwrapsTopFolderInstallsIntoZapret2AndIsolatesFromV1()
    {
        var http = ReleaseV2(PackageV2());
        var updater = new ZapretUpdater(SilentLogger, http, ZapretEdition.V2);

        await updater.DownloadAndExtractAsync(TestContext.Current.CancellationToken);

        Assert.True(ZapretUpdater.IsInstalled(ZapretEdition.V2));
        Assert.False(ZapretUpdater.IsInstalled(ZapretEdition.V1));
        Assert.False(ZapretRuntimeDirectory.HasWinws2(ZapretRuntimeDirectory.Root));
        Assert.Equal("2.0.0", ZapretUpdater.GetLocalVersion(ZapretEdition.V2));
        Assert.True(ZapretUpdater.HasUsableInstalledPackage(ZapretUpdater.GetZapretDir(ZapretEdition.V2), ZapretEdition.V2));

        var strategies = ZapretUpdater.ParseStrategies(ZapretEdition.V2);
        var general = Assert.Single(strategies);
        Assert.Equal("general", general.Name);
        Assert.Contains("--wf-tcp-out=", general.Arguments);
        Assert.Contains("--lua-desync=", general.Arguments);
        Assert.Contains("--name=GooglevideoWS", general.Arguments);
    }

    [Fact]
    public async Task DownloadAndExtract_V2_RejectsMissingLuaScript()
    {
        var http = ReleaseV2(PackageV2(includeWssizeRetry: false));
        var updater = new ZapretUpdater(SilentLogger, http, ZapretEdition.V2);

        var ex = await Assert.ThrowsAsync<ZapretDownloadException>(
            () => updater.DownloadAndExtractAsync(TestContext.Current.CancellationToken));

        Assert.Equal(ZapretErrorCategory.Invalid, ex.Category);
        Assert.False(ZapretUpdater.IsInstalled(ZapretEdition.V2));
    }

    [Fact]
    public async Task DownloadAndExtract_V2_PreservesYoutubeWsSettingAcrossUpdate()
    {
        var zip = PackageV2();
        var first = new ZapretUpdater(SilentLogger, ReleaseV2(zip), ZapretEdition.V2);
        await first.DownloadAndExtractAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ZapretActions.YoutubeWsMode.WsDisorder, ZapretActions.GetYoutubeWsMode(ZapretEdition.V2));

        ZapretActions.SetYoutubeWsMode(ZapretActions.YoutubeWsMode.WsFake, ZapretEdition.V2);
        Assert.Equal(ZapretActions.YoutubeWsMode.WsFake, ZapretActions.GetYoutubeWsMode(ZapretEdition.V2));

        var second = new ZapretUpdater(SilentLogger, ReleaseV2(zip), ZapretEdition.V2);
        await second.DownloadAndExtractAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ZapretActions.YoutubeWsMode.WsFake, ZapretActions.GetYoutubeWsMode(ZapretEdition.V2));
        var general = Assert.Single(ZapretUpdater.ParseStrategies(ZapretEdition.V2));
        Assert.Contains("--blob=gz:0x00000000", general.Arguments);
    }

    [Fact]
    public void ExpandArguments_V2_ExpandsLuaAndValidatesCustomArgs()
    {
        var expanded = ZapretManager.ExpandArguments(
            "--wf-tcp-out=443 --lua-init=@\"%LUA%zapret-lib.lua\" --lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero --blob=gz:0x00000000",
            fromPackage: false,
            ZapretEdition.V2);

        var expectedLua = "@" + Path.Combine(ZapretUpdater.GetLuaDir(ZapretEdition.V2), "zapret-lib.lua");
        Assert.Contains($"--lua-init={expectedLua}", expanded);
        Assert.Contains("--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero", expanded);
        Assert.Contains("--blob=gz:0x00000000", expanded);

        foreach (var bad in new[]
        {
            "--lua-init=@C:\\evil.lua",
            "--lua-init=zapret-lib.lua",
            "--lua-init=@%LUA%..\\escape.lua",
            "--hostlist=%LISTS%..\\secret.txt",
            "--filter-tcp=443:8443",
            "--dpi-desync=fake",
        })
        {
            Assert.Throws<ArgumentException>(() =>
                ZapretManager.ExpandArguments(bad, fromPackage: false, ZapretEdition.V2));
        }
    }

    [Fact]
    public void ServiceOwnership_ProtectedBinV2_RecognizesSharedWinDivertAndWinws2Service()
    {
        var paths = new ZapretServiceOwnership("legacy", "protected-v1", "protected-v2");

        var v1Driver = new FakeRegistration(new(@"\??\" + Path.Combine("protected-v1", "WinDivert64.sys"), 1, 3)) { IsActive = true };
        var v2Driver = new FakeRegistration(new(@"\??\" + Path.Combine("protected-v2", "WinDivert64.sys"), 1, 3)) { IsActive = true };
        var foreignDriver = new FakeRegistration(new(@"\??\" + Path.Combine("foreign", "WinDivert64.sys"), 1, 3)) { IsActive = true };

        Assert.False(ZapretActions.HasDriverConflict(paths, (name, _) => name == "WinDivert" ? v1Driver : null));
        Assert.False(ZapretActions.HasDriverConflict(paths, (name, _) => name == "WinDivert" ? v2Driver : null));
        Assert.True(ZapretActions.HasDriverConflict(paths, (name, _) => name == "WinDivert" ? foreignDriver : null));

        var v2Image = "\"" + Path.Combine("protected-v2", "winws2.exe") + "\" --chdir --wf-tcp-out=443";
        var v2Service = new FakeRegistration(new(v2Image, 16, 2)) { IsActive = true };
        var result = ZapretActions.ApplyServiceStrategy(paths, v2Image, (name, _) =>
            name switch
            {
                "zapret" => v2Service,
                "WinDivert" => v2Driver,
                _ => null
            },
            _ => throw new InvalidOperationException("must not create when existing service matches"));

        Assert.Equal(ZapretActions.ServiceApply.Running, result);
    }

    [Fact]
    public void ProbeCache_IsolatesV1AndV2Files()
    {
        ZapretProbeCache.RecordSuccess("general (V1)", 4, 4, SilentLogger, ZapretEdition.V1);
        ZapretProbeCache.RecordSuccess("general (V2)", 3, 4, SilentLogger, ZapretEdition.V2);

        var v1 = ZapretProbeCache.TryLoad(SilentLogger, ZapretEdition.V1);
        var v2 = ZapretProbeCache.TryLoad(SilentLogger, ZapretEdition.V2);

        Assert.NotNull(v1);
        Assert.NotNull(v2);
        Assert.Equal("general (V1)", v1!.Strategy);
        Assert.Equal("general (V2)", v2!.Strategy);
        Assert.True(File.Exists(Path.Combine(AppPaths.CacheDir, "zapret_probe.json")));
        Assert.True(File.Exists(Path.Combine(AppPaths.CacheDir, "zapret2_probe.json")));

        ZapretProbeCache.Clear(SilentLogger, ZapretEdition.V2);
        Assert.Null(ZapretProbeCache.TryLoad(SilentLogger, ZapretEdition.V2));
        Assert.Equal("general (V1)", ZapretProbeCache.TryLoad(SilentLogger, ZapretEdition.V1)?.Strategy);
    }

    [Fact]
    public void AppConfig_Zapret2Settings_RoundTripThroughYaml()
    {
        var path = Path.Combine(_tempDataDir, "config-roundtrip.yaml");
        var settings = SettingsLoader.Parse("schema_version: 8\n");
        settings.App.Zapret2Enabled = true;
        settings.App.Zapret2Strategy = "general (ALT2)";
        settings.App.Zapret2CustomArgs = "--wf-tcp-out=443 --lua-desync=fake";

        SettingsLoader.Save(settings, path);
        var loaded = SettingsLoader.Load(path);

        Assert.True(loaded.App.Zapret2Enabled);
        Assert.Equal("general (ALT2)", loaded.App.Zapret2Strategy);
        Assert.Equal("--wf-tcp-out=443 --lua-desync=fake", loaded.App.Zapret2CustomArgs);
    }

    [AvaloniaFact]
    public void DpiBypass2Page_And_ToolsPage_InstantiateAndNavigateCleanly()
    {
        var vm = new MainWindowViewModel(new InMemorySettingsStore());
        _models.Add(vm);

        vm.NavigateToZapret2Command.Execute(null);
        Assert.Equal(4, vm.SelectedTabIndex);
        Assert.Equal(1, vm.SelectedToolIndex);
        Assert.True(vm.IsZapret2ToolSelected);
        Assert.False(vm.IsZapretToolSelected);
        Assert.False(vm.IsTgProxyToolSelected);

        vm.NavigateToTgProxyCommand.Execute(null);
        Assert.Equal(4, vm.SelectedTabIndex);
        Assert.Equal(2, vm.SelectedToolIndex);
        Assert.True(vm.IsTgProxyToolSelected);
        Assert.False(vm.IsZapret2ToolSelected);

        var page = new DpiBypass2Page { DataContext = vm };
        var pageV1 = new DpiBypassPage { DataContext = vm };
        var tools = new ToolsPage { DataContext = vm };
        var window = new Window { Content = page };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Zapret 1", vm.LblToolZapret);
            Assert.Equal("Zapret 2", vm.LblToolZapret2);
            Assert.NotNull(page.FindControl<ComboBox>("YoutubeWsModePicker"));
            Assert.NotNull(page.FindControl<Button>("Zapret2AdvancedToggleButton"));
            window.Content = pageV1;
            Dispatcher.UIThread.RunJobs();
            window.Content = tools;
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ZapretEditions_IdentityBadges_CrossEditionNotice_And_SimpleV2Flow_Work()
    {
        Assert.Contains("v1.10.4", VPNRouter.Core.Localization.Strings.Zapret1EditionBadge("1.10.4"));
        Assert.DoesNotContain("vNot", VPNRouter.Core.Localization.Strings.Zapret1EditionBadge("Not installed"));
        Assert.Contains("v2.0.0", VPNRouter.Core.Localization.Strings.Zapret2EditionBadge("2.0.0"));
        Assert.DoesNotContain("v?", VPNRouter.Core.Localization.Strings.Zapret2EditionBadge("?"));

        var vm = new MainWindowViewModel(new InMemorySettingsStore());
        _models.Add(vm);

        Assert.Contains("Zapret 1", vm.LblZapretEditionBadge);
        Assert.Contains("Zapret 2", vm.Zapret2Vm.LblZapretEditionBadge);
        Assert.False(vm.Zapret2Vm.IsZapretInstalled);
        Assert.False(vm.Zapret2Vm.IsQuickControlVisible);
        Assert.Equal(VPNRouter.Core.Localization.Strings.Zapret2StartButtonNotInstalled, vm.Zapret2Vm.LblZapretMagicButton);

        Assert.False(vm.Zapret2Vm.IsAdvancedExpanded);
        vm.Zapret2Vm.ToggleAdvancedCommand.Execute(null);
        Assert.True(vm.Zapret2Vm.IsAdvancedExpanded);
        vm.Zapret2Vm.ToggleAdvancedCommand.Execute(null);
        Assert.False(vm.Zapret2Vm.IsAdvancedExpanded);

        vm.Zapret2Vm.SetZapretTabCommand.Execute("2");
        Assert.True(vm.Zapret2Vm.IsZapretTab2);
        vm.Zapret2Vm.SetZapretTabCommand.Execute("3");
        Assert.Equal(2, vm.Zapret2Vm.ZapretActiveTabIndex);

        var v1Notified = false;
        var v2Notified = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.IsOtherZapretEditionRunning))
                v1Notified = true;
        };
        vm.Zapret2Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Zapret2ViewModel.IsOtherZapretEditionRunning))
                v2Notified = true;
        };

        Assert.False(vm.IsOtherZapretEditionRunning);
        Assert.False(vm.Zapret2Vm.IsOtherZapretEditionRunning);

        vm.ZapretEnabled = true;
        Assert.True(v2Notified);
        Assert.True(vm.Zapret2Vm.IsOtherZapretEditionRunning);
        Assert.False(vm.IsOtherZapretEditionRunning);
        Assert.Contains("Zapret 1", vm.Zapret2Vm.LblOtherZapretEditionNotice);
        Assert.Contains("Zapret 2", vm.Zapret2Vm.LblOtherZapretEditionNotice);

        vm.ZapretEnabled = false;
        vm.Zapret2Vm.ZapretEnabled = true;
        Assert.True(v1Notified);
        Assert.True(vm.IsOtherZapretEditionRunning);
        Assert.False(vm.Zapret2Vm.IsOtherZapretEditionRunning);
        Assert.Contains("Zapret 2", vm.LblOtherZapretEditionNotice);
        Assert.Contains("Zapret 1", vm.LblOtherZapretEditionNotice);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Narrow_status_footer_exposes_the_full_message(bool isV2)
    {
        var vm = new MainWindowViewModel(new InMemorySettingsStore());
        _models.Add(vm);
        string message = string.Concat(Enumerable.Repeat("A detailed strategy status message. ", 20));
        vm.ZapretStatus = message;
        vm.Zapret2Vm.ZapretStatus = message;
        UserControl page = isV2 ? new DpiBypass2Page() : new DpiBypassPage();
        page.DataContext = vm;
        var window = new Window { Content = page, Width = 360, Height = 640 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var status = Assert.Single(page.GetVisualDescendants().OfType<TextBlock>(),
                text => Equals(ToolTip.GetTip(text), message));
            Assert.Equal(message, status.Text);
            Assert.InRange(status.Bounds.Width, 1, 360);
        }
        finally { window.Close(); }
    }

#if PLATFORM_WINDOWS
    [AvaloniaFact]
    public async Task Zapret2ViewModel_YoutubeWsModeChange_PersistsAndReloadsStrategies()
    {
        var updater = new ZapretUpdater(SilentLogger, ReleaseV2(PackageV2()), ZapretEdition.V2);
        await updater.DownloadAndExtractAsync(TestContext.Current.CancellationToken);

        var vm = new MainWindowViewModel(new InMemorySettingsStore());
        _models.Add(vm);

        Assert.True(vm.Zapret2Vm.IsZapretInstalled);
        Assert.True(vm.Zapret2Vm.IsQuickControlVisible);
        Assert.Equal(VPNRouter.Core.Localization.Strings.Zapret2StartButtonInstalled, vm.Zapret2Vm.LblZapretMagicButton);
        Assert.Contains("v2.0.0", vm.Zapret2Vm.LblZapretEditionBadge);
        Assert.Equal((int)ZapretActions.YoutubeWsMode.WsDisorder, vm.Zapret2Vm.YoutubeWsModeIndex);
        Assert.Contains("general", vm.Zapret2Vm.ZapretStrategies);

        vm.Zapret2Vm.YoutubeWsModeIndex = (int)ZapretActions.YoutubeWsMode.WsFake;

        Assert.Equal(ZapretActions.YoutubeWsMode.WsFake, ZapretActions.GetYoutubeWsMode(ZapretEdition.V2));
        var general = Assert.Single(ZapretUpdater.ParseStrategies(ZapretEdition.V2));
        Assert.Contains("--blob=gz:0x00000000", general.Arguments);

        vm.Zapret2Vm.ZapretEnabled = true;
        vm.Zapret2Vm.YoutubeWsModeIndex = (int)ZapretActions.YoutubeWsMode.WsDisorder2;
        Assert.Equal(VPNRouter.Core.Localization.Strings.Zapret2YoutubeWsRestartHint, vm.Zapret2Vm.ZapretStatus);
    }

    [AvaloniaFact]
    public async Task Zapret2ViewModel_SwitchingBetweenV1AndV2_StopsPreviouslyOwnedHelper()
    {
        await new ZapretUpdater(SilentLogger, ZapretUpdaterDownloadTests.ReleaseForGuiUpdate(validPackage: true))
            .DownloadAndExtractAsync(TestContext.Current.CancellationToken);
        await new ZapretUpdater(SilentLogger, ReleaseV2(PackageV2()), ZapretEdition.V2)
            .DownloadAndExtractAsync(TestContext.Current.CancellationToken);

        var v1Handles = new Queue<FakeProcessHandle>([new FakeProcessHandle(5101), new FakeProcessHandle(5102)]);
        var v2Handles = new Queue<FakeProcessHandle>([new FakeProcessHandle(6201)]);
        var v1Runner = new FakeProcessRunner().OnStart(_ => true, _ => v1Handles.Dequeue());
        var v2Runner = new FakeProcessRunner().OnStart(_ => true, _ => v2Handles.Dequeue());

        var vm = new MainWindowViewModel(new InMemorySettingsStore());
        _models.Add(vm);

        var v1Manager = new ZapretManager(ZapretEdition.V1, SilentLogger, v1Runner)
        {
            HasDriverConflict = () => false,
            HasCompetingHelper = _ => false
        };
        var v2Manager = new ZapretManager(ZapretEdition.V2, SilentLogger, v2Runner)
        {
            HasDriverConflict = () => false,
            HasCompetingHelper = _ => false
        };
        typeof(MainWindowViewModel)
            .GetField("_zapret", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm, v1Manager);
        typeof(Zapret2ViewModel)
            .GetField("_zapret", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm.Zapret2Vm, v2Manager);

        vm.ZapretStrategyIndex = vm.ZapretStrategies.IndexOf("general");
        await vm.StartZapretWithSelectedStrategyCommand.ExecuteAsync(null);
        Assert.True(vm.ZapretEnabled);
        Assert.False(vm.Zapret2Vm.ZapretEnabled);

        vm.Zapret2Vm.ZapretStrategyIndex = vm.Zapret2Vm.ZapretStrategies.IndexOf("general");
        await vm.Zapret2Vm.StartZapretWithSelectedStrategyCommand.ExecuteAsync(null);
        Assert.False(vm.ZapretEnabled);
        Assert.True(vm.Zapret2Vm.ZapretEnabled);
        Assert.False(v1Manager.HasOwnedProcess);
        Assert.True(v2Manager.HasOwnedProcess);
        Assert.EndsWith("winws2.exe", v2Runner.StartCalls[0].ExecutablePath, StringComparison.OrdinalIgnoreCase);

        await vm.StartZapretWithSelectedStrategyCommand.ExecuteAsync(null);
        Assert.True(vm.ZapretEnabled);
        Assert.False(vm.Zapret2Vm.ZapretEnabled);
        Assert.False(v2Manager.HasOwnedProcess);
    }

    [AvaloniaTheory]
    [InlineData(false, "invalid-arguments")]
    [InlineData(true, "missing-package")]
    [InlineData(false, "start-exception")]
    [InlineData(true, "early-exit")]
    [InlineData(false, "acquisition-failure")]
    [InlineData(true, "probe-failure")]
    public async Task Failed_switch_preserves_or_restores_the_running_edition(bool v2WasRunning, string failure)
    {
        var ct = TestContext.Current.CancellationToken;
        await new ZapretUpdater(SilentLogger, ZapretUpdaterDownloadTests.ReleaseForGuiUpdate(validPackage: true))
            .DownloadAndExtractAsync(ct);
        await new ZapretUpdater(SilentLogger, ReleaseV2(PackageV2()), ZapretEdition.V2)
            .DownloadAndExtractAsync(ct);

        var previousEdition = v2WasRunning ? ZapretEdition.V2 : ZapretEdition.V1;
        var replacementEdition = v2WasRunning ? ZapretEdition.V1 : ZapretEdition.V2;
        var original = new FakeProcessHandle(5101);
        var restored = new FakeProcessHandle(5102);
        var starts = new Queue<FakeProcessHandle>([original, restored]);
        var previousRunner = new FakeProcessRunner().OnStart(_ => true, _ => starts.Dequeue());
        var replacementRunner = new FakeProcessRunner().OnStart(_ => true, _ =>
        {
            if (failure == "start-exception") throw new IOException("Simulated launch failure");
            return new FakeProcessHandle(6201);
        });
        if (failure == "early-exit")
            replacementRunner.AfterObserversAttached = (_, handle) => handle.SignalExit(1);

        var vm = new MainWindowViewModel(new InMemorySettingsStore())
        {
            DiscordHostsInstalled = true,
            FlowsealHostsInstalled = true,
        };
        _models.Add(vm);
        var previous = SetManager(vm, previousEdition, previousRunner);
        var replacement = SetManager(vm, replacementEdition, replacementRunner);
        previous.Start(v2WasRunning ? "--wf-tcp-out=9443" : "--wf-tcp=9443");
        vm.ZapretEnabled = !v2WasRunning;
        vm.Zapret2Vm.ZapretEnabled = v2WasRunning;
        if (v2WasRunning) vm.Zapret2Vm.ZapretWinningStrategy = "previous";
        else vm.ZapretWinningStrategy = "previous";

        vm.ZapretStrategyIndex = vm.ZapretStrategies.IndexOf("general");
        vm.Zapret2Vm.ZapretStrategyIndex = vm.Zapret2Vm.ZapretStrategies.IndexOf("general");
        if (failure == "invalid-arguments")
        {
            vm.Zapret2Vm.ZapretStrategyIndex = vm.Zapret2Vm.ZapretStrategies.IndexOf("custom");
            vm.Zapret2Vm.ZapretCustomArgs = "--unsupported";
        }
        if (failure is "missing-package" or "acquisition-failure")
            File.Delete(ZapretUpdater.GetWinwsExePath(replacementEdition));
        if (failure == "acquisition-failure")
            vm.Zapret2Vm.CreateZapretUpdater = logger => new ZapretUpdater(logger,
                ReleaseV2(PackageV2(includeWssizeRetry: false)), ZapretEdition.V2);

        var oldProbe = MainWindowViewModel.InstalledProbe;
        var oldAny = ZapretAutoStrategy.AnyWinwsRunning;
        var probed = false;
        try
        {
            ZapretAutoStrategy.AnyWinwsRunning = () => previous.HasOwnedProcess;
            if (failure == "probe-failure")
            {
                MainWindowViewModel.InstalledProbe = (_, _, _, _) =>
                {
                    probed = true;
                    Assert.False(previous.HasOwnedProcess);
                    return Task.FromResult(new ZapretAutoStrategy.StrategySweepResult(null, 0, 0, null));
                };
                await vm.ZapretOneClickCommand.ExecuteAsync(null);
            }
            else if (failure == "acquisition-failure") await vm.Zapret2Vm.ZapretOneClickCommand.ExecuteAsync(null);
            else if (v2WasRunning) await vm.StartZapretWithSelectedStrategyCommand.ExecuteAsync(null);
            else await vm.Zapret2Vm.StartZapretWithSelectedStrategyCommand.ExecuteAsync(null);
        }
        finally
        {
            MainWindowViewModel.InstalledProbe = oldProbe;
            ZapretAutoStrategy.AnyWinwsRunning = oldAny;
        }

        bool expectedRestore = failure is "start-exception" or "early-exit" or "probe-failure";
        Assert.Equal(failure == "probe-failure", probed);
        Assert.Equal(expectedRestore ? 1 : 0, original.KillCallCount);
        Assert.Equal(expectedRestore ? restored.Pid : original.Pid, previous.Pid);
        Assert.Equal(expectedRestore ? 2 : 1, previousRunner.StartCalls.Count);
        if (expectedRestore)
            Assert.Equal(previousRunner.StartCalls[0].Arguments.ToArray(), previousRunner.StartCalls[1].Arguments.ToArray());
        Assert.False(replacement.HasOwnedProcess);
        Assert.Equal(!v2WasRunning, vm.ZapretEnabled);
        Assert.Equal(v2WasRunning, vm.Zapret2Vm.ZapretEnabled);
        Assert.Equal("previous", v2WasRunning ? vm.Zapret2Vm.ZapretWinningStrategy : vm.ZapretWinningStrategy);
    }

    private static ZapretManager SetManager(MainWindowViewModel vm, ZapretEdition edition, FakeProcessRunner runner)
    {
        var manager = new ZapretManager(edition, SilentLogger, runner)
        {
            HasDriverConflict = () => false,
            HasCompetingHelper = _ => false,
        };
        object owner = edition == ZapretEdition.V1 ? vm : vm.Zapret2Vm;
        owner.GetType().GetField("_zapret", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, manager);
        return manager;
    }
#endif
}
