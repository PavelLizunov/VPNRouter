using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VPNRouter.Tests;

/// <summary>
/// The Android adb test hook (plans/phase-h68-android-test-hook-2026-09-30.md) exposes an exported receiver that can
/// change the saved config and start the tunnel. These checks keep it out of every release path: it exists only when
/// a build is started by hand with -p:VpnRouterTestHook=true.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Layer", "Core")]
public sealed class AndroidTestHookGuardTests
{
    private const string Property = "VpnRouterTestHook";
    private const string Symbol = "VPNROUTER_TESTHOOK";
    private const string OptInDefinition =
        """<DefineConstants Condition="'$(VpnRouterTestHook)' == 'true'">$(DefineConstants);VPNROUTER_TESTHOOK</DefineConstants>""";

    [Theory]
    [InlineData("<DefineConstants>\nVPNROUTER_TESTHOOK\n</DefineConstants>")]
    [InlineData(OptInDefinition + "<DefineConstants>\n$(DefineConstants);\nVPNROUTER_TESTHOOK\n</DefineConstants>")]
    [InlineData("""<DefineConstants Condition="'$(VpnRouterTestHook)' == 'true' or '$(Configuration)' == 'Release'">VPNROUTER_TESTHOOK</DefineConstants>""")]
    [InlineData(OptInDefinition + "<VpnRouterTestHook>true</VpnRouterTestHook>")]
    public void ProjectTestHookGuard_RejectsDefinitionsWithoutExclusiveOptIn(string properties)
    {
        var project = XDocument.Parse($"<Project><PropertyGroup>{properties}</PropertyGroup></Project>");
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertTestHookOptIn(project));
    }

    private static void AssertTestHookOptIn(XDocument project)
    {
        Assert.False(
            project.Descendants().Any(element => element.Name.LocalName.Equals(Property, StringComparison.OrdinalIgnoreCase)),
            "The csproj must not set VpnRouterTestHook itself; it is only a command-line switch.");

        var assignments = project.Descendants()
            .Where(element => element.Name.LocalName.Equals("PropertyGroup", StringComparison.OrdinalIgnoreCase))
            .Elements();
        var definition = Assert.Single(assignments.Where(element =>
            element.Name.LocalName.Equals("DefineConstants", StringComparison.OrdinalIgnoreCase) &&
            Regex.IsMatch(element.Value, $@"(?:^|[;,\s]){Symbol}(?:$|[;,\s])")));

        var condition = (string?)definition.Attribute("Condition") ?? string.Empty;
        Assert.Matches($@"\A\s*'\$\({Property}\)'\s*==\s*'true'\s*\z", condition);
    }
}
