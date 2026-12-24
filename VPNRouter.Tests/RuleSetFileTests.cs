using System.Text;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class RuleSetFileTests
{
    [Fact]
    public void PublishedGeositeFile_IsValid()
    {
        var bytes = RuleSetSamples.UpstreamGeositeTldRu();

        Assert.Equal(155, bytes.Length);
        Assert.True(RuleSetFile.IsValidBinary(bytes));
    }
}
