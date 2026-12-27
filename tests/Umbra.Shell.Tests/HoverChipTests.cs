using System.IO;
using Umbra.Core.Layout;
using Umbra.Core.Tiers;
using Umbra.Shell;

namespace Umbra.Shell.Tests;

/// <summary>
/// The highlight drawn behind an icon the pointer is over: room around the icon, and never over
/// the neighbouring slot.
/// </summary>
/// <remarks>
/// It is wider than the thing P5 already guarantees fits, so it follows the icon's drift only part
/// of the way. Getting that wrong shows only at the drift's turnarounds: rarely, briefly, and never
/// while anyone is looking for it.
/// </remarks>
public class HoverChipTests
{
    private const double Pitch = SlotMetrics.BasePitch;
    private const double Full = BarWindow.ActiveIconExtent;

    /// <summary>How far the icon really drifts, at every size it is drawn at.</summary>
    private static double Drift => new SlotMetrics(Pitch, Full).PeakOffset;

    private static double Follow(double offset, bool holographic) => Math.Clamp(
        offset, -BarWindow.HoverChipReach(holographic, 1.0), BarWindow.HoverChipReach(holographic, 1.0));

    private static double HalfHighlight(double icon, bool holographic) =>
        (icon / 2.0 + BarWindow.HoverChipMargin) * (holographic ? BarWindow.HoverPaneGrowth : 1.0);

    /// <summary>P5, for every icon size, every point on the ramp and the whole drift.</summary>
    [Theory]
    [InlineData(24.0, false)]
    [InlineData(18.0, false)]
    [InlineData(12.0, false)]
    [InlineData(24.0, true)]
    [InlineData(18.0, true)]
    [InlineData(12.0, true)]
    public void The_Highlight_Stays_In_Its_Slot(double dormant, bool holographic)
    {
        for (double level = 0.0; level <= 2.0; level += 0.05)
        {
            double blend = TierPalette.Resolve(BarElement.RunningIcon, level).ChromaBlend;
            double half = HalfHighlight(IconSizeRamp.Extent(dormant, Full, blend), holographic);

            for (double offset = -Drift; offset <= Drift; offset += 0.05)
                Assert.True(half + Math.Abs(Follow(offset, holographic)) <= Pitch / 2.0 + 1e-9,
                    $"dormant {dormant}, tier {level:F2}, drift {offset:F2}");
        }
    }

    /// <summary>
    /// The complaint was a highlight with no padding. It has 5 px, and at the drift's far end,
    /// where the slot leaves least room, still more than the 2 px it used to have everywhere.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void There_Is_Always_Room_Around_The_Icon(bool holographic)
    {
        Assert.True(HalfHighlight(Full, holographic) - Full / 2.0 >= 5.0);

        double narrowest = HalfHighlight(Full, holographic) + Follow(Drift, holographic) - (Full / 2.0 + Drift);
        Assert.True(narrowest >= 2.5, $"{narrowest:F2} px");
    }

    /// <summary>The limit is what keeps it in: following the icon all the way would not fit.</summary>
    [Fact]
    public void Following_The_Icon_All_The_Way_Would_Leave_The_Slot() =>
        Assert.True(HalfHighlight(Full, holographic: false) + Drift > Pitch / 2.0);

    /// <summary>The pane's growth is written in its style; the arithmetic here must use the same.</summary>
    [Fact]
    public void The_Panes_Growth_Is_The_One_In_Its_Style()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Umbra.slnx"))) root = Path.GetDirectoryName(root)!;
        string xaml = File.ReadAllText(Path.Combine(root, "src", "Umbra.Shell", "BarWindow.xaml"));

        string growth = BarWindow.HoverPaneGrowth.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"To=\"{growth}\"", xaml);
    }
}
