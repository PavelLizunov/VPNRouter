using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using VPNRouter.Tests.Fakes;
using VPNRouter.Tools.UiProbe;

namespace VPNRouter.Tests;

// The engine behind the UI exploration MCP server (VPNRouter.Tools/UiProbe): every surface renders, and clicking through it
// (navigation only on Windows, see Sweeper.Refuse) raises no exception. The D-3 crash (render-pass invalidation on the
// Applications tab) is the kind of defect this is meant to catch before an owner does.
[Collection(SafeModeStateCollection.Name)]
public class UiProbeHeadlessTests
{
    public static TheoryData<string> SurfaceNames()
    {
        var data = new TheoryData<string>();
        foreach (var surface in Surfaces.All) data.Add(surface.Name);
        return data;
    }

    [AvaloniaTheory]
    [MemberData(nameof(SurfaceNames))]
    public void EverySurface_Renders(string surface)
    {
        var result = Probe.Render(new ProbeOptions { Surface = surface, Height = 1200 });
        Assert.True(result.Png.Length > 1000, $"{surface}: image is suspiciously small");
    }
}
