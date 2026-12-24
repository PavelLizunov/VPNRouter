using VPNRouter.Core.Models;
using VPNRouter.Core.Services;

namespace VPNRouter.Tests;
public class CustomRulesV2_30_ParserTests
{
    [Fact]
    public void Serialize_Roundtrip_PreservesAll()
    {
        var input = new List<VPNRouter.Core.Models.CustomRule>
        {
            new() { Action = "direct", Type = "ip_cidr", Value = "10.0.0.0/8", Comment = "LAN", Enabled = true },
            new() { Action = "proxy", Type = "domain_suffix", Value = ".corp", Enabled = true },
            new() { Action = "block", Type = "geosite", Value = "ads", Enabled = false },
        };
        var text = VPNRouter.Core.Services.CustomRulesParser.SerializeToText(input);
        var roundTrip = VPNRouter.Core.Services.CustomRulesParser.ParseFromText(text);
        Assert.Empty(roundTrip.Errors);
        Assert.Equal(3, roundTrip.Rules.Count);
        Assert.Equal("direct", roundTrip.Rules[0].Action);
        Assert.Equal("LAN", roundTrip.Rules[0].Comment);
        Assert.Equal("proxy", roundTrip.Rules[1].Action);
        Assert.Equal("block", roundTrip.Rules[2].Action);
        Assert.False(roundTrip.Rules[2].Enabled);
    }
}
