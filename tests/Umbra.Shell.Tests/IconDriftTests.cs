using Umbra.Core.Layout;
using Umbra.Core.Motion;
using Umbra.Shell.Motion;
using Umbra.Shell.Settings;

namespace Umbra.Shell.Tests;

/// <summary>
/// Where the icons drift. Reported as "icons when small sometimes get stuck aligned to the top of
/// the bar" and "they zoom from the right sometimes".
/// </summary>
public class IconDriftTests
{
    public static TheoryData<BarEdge, double, double> Bars()
    {
        TheoryData<BarEdge, double, double> data = [];
        foreach (BarEdge edge in Enum.GetValues<BarEdge>())
            foreach (double dormant in (double[])[12, 16, 18, 24])
                foreach (double scale in (double[])[1.0, 1.5])
                    data.Add(edge, dormant, scale);
        return data;
    }

    private static BarMetrics Bar(BarEdge edge, double dormant, double scale) =>
        new(edge, Alignment.Start, scale, baseIconExtent: dormant);

    /// <summary>The offset over a day, as the bar computes it for a given resting size.</summary>
    private static IEnumerable<MotionOffset> Day(BarMetrics bar)
    {
        BarMetrics drift = BarWindow.IconDriftMetricsFor(bar);
        for (double t = 0; t < 24 * 3600; t += 3.1) yield return MotionDriver.IconOffset(t, drift);
    }

    /// <summary>
    /// The zoom: an icon grows about its own centre only if its offset does not depend on its
    /// size, so every resting size must give the very same offsets as the full one.
    /// </summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void The_Offset_Does_Not_Depend_On_The_Icon_Size(BarEdge edge, double dormant, double scale)
    {
        Assert.Equal(
            Day(Bar(edge, BarWindow.ActiveIconExtent, scale)),
            Day(Bar(edge, dormant, scale)));
    }

    /// <summary>The stuck icons: never more than 4 px from the middle of the bar, on any edge.</summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void An_Icon_Stays_Near_The_Middle_Of_The_Bar(BarEdge edge, double dormant, double scale)
    {
        double worst = Day(Bar(edge, dormant, scale)).Max(o => Math.Abs(o.Across)) / scale;

        Assert.InRange(worst, 1.0, 4.0);
    }

    /// <summary>P5: at full size, with its hover chip, it never leaves its slot.</summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void The_Grown_Icon_And_Its_Chip_Stay_In_The_Slot(BarEdge edge, double dormant, double scale)
    {
        BarMetrics bar = Bar(edge, dormant, scale);
        double icon = BarWindow.ActiveIconExtent * scale / 2.0;
        double chip = icon + BarWindow.HoverChipMargin * scale;
        double reach = BarWindow.HoverChipReach(holographic: false, scale);

        foreach (MotionOffset offset in Day(bar))
        {
            Assert.True(icon + Math.Abs(offset.Along) <= bar.Slot.Pitch / 2.0);
            Assert.True(chip + Math.Min(reach, Math.Abs(offset.Along)) <= bar.Slot.Pitch / 2.0 + 1e-9);
            Assert.True(chip + Math.Min(reach, Math.Abs(offset.Across)) <= bar.ContentBand / 2.0);
        }
    }

    /// <summary>It still drifts: along the bar by most of what the gutter allows.</summary>
    [Fact]
    public void It_Still_Drifts_Along_The_Bar()
    {
        double worst = Day(Bar(BarEdge.Bottom, 16, 1.0)).Max(o => Math.Abs(o.Along));
        Assert.InRange(worst, 5.5, 6.5);
    }

    [Theory]
    [InlineData(24, "24 px · full size")]
    [InlineData(18, "18 px · 44% less light")]
    [InlineData(16, "16 px · 56% less light")]
    [InlineData(12, "12 px · 75% less light")]
    public void The_Setting_Says_What_A_Smaller_Icon_Buys(double size, string expected) =>
        Assert.Equal(expected, SettingsWindow.DescribeIconSize(size));
}
