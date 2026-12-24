using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;
public class CustomRulesImportExportTests
{
    [Theory]
    [InlineData("""[{"action":"block","type":"geosite","value":"one,"}]""")]
    [InlineData("""[{"type":"geosite","value":"one"}]""")]
    [InlineData("block,geosite,good\ndirect,geoip,bad.name")]
    [InlineData("block,geosite,good\nblock,port,443,,sometimes")]
    [InlineData("block,geosite,good\nblock,geosite,\"unfinished")]
    public void MalformedRowsCannotBePartiallyImported(string input)
    {
        var result = CustomRulesImportExport.ImportFromText(input);
        Assert.Empty(result.Rules);
        Assert.NotEmpty(result.Warnings);
    }
}
