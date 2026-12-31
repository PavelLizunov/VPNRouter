using VPNRouter.Core.Platform.Linux;

namespace VPNRouter.Tests;

public sealed class LinuxDesktopPackageTests
{
    [Fact]
    public void OnlyTheDesktopInstallRootSelectsThePackagedRuntime()
    {
        Assert.Equal(OperatingSystem.IsLinux(), LinuxDesktopPackage.IsPackageDirectory("/opt/vpnrouter/"));
        Assert.False(LinuxDesktopPackage.IsPackageDirectory("/opt/vpnrouter.backup"));
        Assert.False(LinuxDesktopPackage.IsPackageDirectory("/tmp/.mount_example/usr/bin"));
        Assert.False(LinuxDesktopPackage.IsPackageDirectory("/usr/lib/vpnrouter-headless/runtime"));
        Assert.False(LinuxDesktopPackage.IsPackageDirectory("/opt/vpnrouter/../vpnrouter"));
    }

    [Fact]
    public void PackageRequiresRootOwnedRegularExecutableWithOneLink()
    {
        const uint regular = 0x8000, directory = 0x4000, executable = 0x1ed;
        static bool Trusted(uint mode, uint uid = 0, uint mask = 15, uint links = 1) =>
            LinuxDesktopPackage.HasProtectedMetadata(mask, uid, mode, links, directory: false);
        Assert.True(Trusted(regular | executable));
        Assert.False(Trusted(regular | executable, uid: 1000));
        Assert.False(Trusted(regular | executable, links: 2));
        foreach (var missing in new uint[] { 1, 2, 4, 8 })
            Assert.False(Trusted(regular | executable, mask: 15 ^ missing));
        foreach (var mode in new uint[] { 0x81ff, 0x81a4, 0x89ed, 0x41ed, 0xa1ed, 0x11ed })
            Assert.False(Trusted(mode));
        Assert.True(LinuxDesktopPackage.HasProtectedMetadata(11, 0, directory | executable, 2, true));
        Assert.False(LinuxDesktopPackage.HasProtectedMetadata(11, 0, directory | 0x1ff, 2, true));
        Assert.False(LinuxDesktopPackage.HasProtectedMetadata(11, 0, regular | executable, 1, true));
    }

    [Fact]
    public void PackageRejectsLinksAndWritableAncestorsOnDisk()
    {
        if (!OperatingSystem.IsLinux()) return;
        Assert.True(LinuxDesktopPackage.IsProtectedDirectory("/"));
        Assert.False(LinuxDesktopPackage.IsRuntimeTrusted("/tmp/sing-box"));
        var checkedPaths = new List<string>();
        Assert.False(LinuxDesktopPackage.HasProtectedDirectoryChain("/opt/vpnrouter/", path =>
        {
            checkedPaths.Add(path);
            return path != "/opt";
        }));
        Assert.Equal(new[] { "/opt/vpnrouter", "/opt" }, checkedPaths);
        checkedPaths.Clear();
        Assert.True(LinuxDesktopPackage.HasProtectedDirectoryChain("/opt/vpnrouter", path =>
        {
            checkedPaths.Add(path);
            return true;
        }));
        Assert.Equal(new[] { "/opt/vpnrouter", "/opt", "/" }, checkedPaths);
        var root = Directory.CreateTempSubdirectory("vpnrouter-package-");
        try
        {
            var link = Path.Combine(root.FullName, "link");
            Directory.CreateSymbolicLink(link, "/");
            Assert.False(LinuxDesktopPackage.IsProtectedPath(link, directory: true));
            Assert.False(LinuxDesktopPackage.IsProtectedDirectory(link + "/"));
            var runtime = Path.Combine(root.FullName, "sing-box");
            File.CreateSymbolicLink(runtime, "/bin/true");
            Assert.False(LinuxDesktopPackage.IsProtectedPath(runtime, directory: false));
            var parent = root.CreateSubdirectory("shared");
            var child = parent.CreateSubdirectory("bin");
            File.SetUnixFileMode(parent.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.UserExecute | UnixFileMode.GroupWrite);
            Assert.False(LinuxDesktopPackage.IsProtectedDirectory(child.FullName));
        }
        finally { root.Delete(recursive: true); }
    }
}
