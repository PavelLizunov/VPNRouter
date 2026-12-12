using System.Xml.Linq;

namespace VPNRouter.Tests;

[Trait("Category", "Unit")]
[Trait("Layer", "Core")]
public sealed class AndroidDistributionContractTests
{
    private static readonly XNamespace Android = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace Tools = "http://schemas.android.com/tools";
    private const string InstallPermission = "android.permission.REQUEST_INSTALL_PACKAGES";
    private const string PlayCondition = "'$(VpnRouterDistribution)' == 'Play'";

    [Theory]
    [InlineData("file_paths.xml", true)]
    [InlineData("file_paths_play.xml", false)]
    public void FileProvider_DeclaresOnlyChannelShareDirectories(string resource, bool includesUpdates)
    {
        var paths = LoadAndroidXml("Resources", "xml", resource).Elements().ToDictionary(
            element => (string)element.Attribute("name")!,
            element => (element.Name.LocalName, (string)element.Attribute("path")!));

        Assert.Equal(("external-files-path", "diagnostics/"), paths["diagnostics"]);
        Assert.Equal(("cache-path", "diagnostics/"), paths["diagnostics_cache"]);
        Assert.Equal(includesUpdates ? 3 : 2, paths.Count);
        if (includesUpdates)
            Assert.Equal(("cache-path", "updates/"), paths["update_cache"]);
    }

    [Fact]
    public void ManifestOverlays_KeepPackageVisibilityAndMakeInstallPermissionGitHubOnly()
    {
        var manifest = LoadAndroidXml("AndroidManifest.xml");
        var permissions = manifest.Elements("uses-permission").Select(x => (string?)x.Attribute(Android + "name"));
        Assert.Contains("android.permission.QUERY_ALL_PACKAGES", permissions);
        Assert.DoesNotContain(InstallPermission, permissions);
        Assert.Equal("@xml/file_paths_play", ProviderPaths(manifest));

        var github = LoadAndroidXml("AndroidManifest.GitHub.xml");
        var githubPermission = Assert.Single(github.Elements("uses-permission"));
        Assert.Equal(InstallPermission, (string?)githubPermission.Attribute(Android + "name"));
        Assert.Null(githubPermission.Attribute(Tools + "node"));
        Assert.Equal("@xml/file_paths", ProviderPaths(github));

        var play = LoadAndroidXml("AndroidManifest.Play.xml");
        var playPermission = Assert.Single(play.Elements("uses-permission"));
        Assert.Equal(InstallPermission, (string?)playPermission.Attribute(Android + "name"));
        Assert.Equal("remove", (string?)playPermission.Attribute(Tools + "node"));
    }

    [Fact]
    public void PlayProject_ExcludesAndroidAndSourceLinkedCoreUpdateEntryPoints()
    {
        var playItems = LoadAndroidXml("VPNRouter.Android.csproj").Elements("ItemGroup")
            .Where(group => (string?)group.Attribute("Condition") == PlayCondition)
            .SelectMany(group => group.Elements("Compile"))
            .SelectMany(item => ((string)item.Attribute("Remove")!).Split(';'))
            .ToArray();

        Assert.Contains("AndroidApp.AutoUpdate.cs", playItems);
        Assert.Contains("AndroidInstallerAdapter.cs", playItems);
        Assert.Contains("AndroidUpdater.cs", playItems);
        Assert.Contains("../VPNRouter.Core/Services/UpdateSources/*.cs", playItems);
        Assert.Contains("../VPNRouter.Core/Services/UpdateChecker*.cs", playItems);
    }

    private static string? ProviderPaths(XElement manifest)
    {
        var provider = Assert.Single(manifest.Descendants("provider"));
        Assert.Equal("androidx.core.content.FileProvider", (string?)provider.Attribute(Android + "name"));
        var metadata = Assert.Single(provider.Elements("meta-data"));
        Assert.Equal("android.support.FILE_PROVIDER_PATHS", (string?)metadata.Attribute(Android + "name"));
        return (string?)metadata.Attribute(Android + "resource");
    }

    private static XElement LoadAndroidXml(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "VPNRouter.sln")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        var android = Path.Combine(directory!.FullName, "VPNRouter.Android");
        return XElement.Load(Path.Combine(android, Path.Combine(parts)));
    }
}
