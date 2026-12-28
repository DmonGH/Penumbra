using System.IO;
using Umbra.Core.Layout;
using Umbra.Shell.Rendering;

namespace Umbra.Shell.Tests;

/// <summary>A row with more icons than there is room for closes up instead of running over the tray.</summary>
/// <remarks>Lengths are the 150% laptop's in DIP: 1504 across, 1003 down, and the tray and clock as it draws them.</remarks>
public class RowFitTests
{
    private const double Across = 1504.0, Down = 1002.7;

    public static TheoryData<BarEdge, Alignment, int> Bars()
    {
        TheoryData<BarEdge, Alignment, int> bars = [];
        foreach (BarEdge edge in Enum.GetValues<BarEdge>())
            foreach (Alignment alignment in new[] { Alignment.Start, Alignment.Center, Alignment.Top })
                foreach (int thickness in new[] { 32, 40, 48, 56, 72 }) bars.Add(edge, alignment, thickness);
        return bars;
    }

    private static (BarMetrics Bar, double Length, double Trailing) At(BarEdge edge, Alignment alignment, int thickness)
    {
        double scale = BarMetrics.ScaleFor(thickness);
        return (new BarMetrics(edge, alignment, scale), edge.IsVertical() ? Down : Across, (edge.IsVertical() ? 230 : 260) * scale);
    }

    /// <summary>How far from Start's end of the bar Start begins and the row ends, laid out as the window lays them out.</summary>
    private static (double Start, double RowBegins, double RowEnds) Laid(BarMetrics bar, RowFit fit, int count, double length)
    {
        double pitch = bar.Slot.Pitch, row = count * fit.Pitch;
        if (bar.Alignment != Alignment.Center) return (bar.RowInset, bar.RowLeadClearance, bar.RowLeadClearance + row);

        double start = (length - fit.StartTrailClearance(bar, count, length) - pitch) / 2.0;
        double begins = bar.RowLeadClearance + (length - bar.RowLeadClearance - fit.RowTrailClearance - row) / 2.0;
        return (start, begins, begins + row);
    }

    [Theory]
    [MemberData(nameof(Bars))]
    public void The_Row_Never_Reaches_The_Tray(BarEdge edge, Alignment alignment, int thickness)
    {
        (BarMetrics bar, double length, double trailing) = At(edge, alignment, thickness);

        for (int count = 0; count <= 40; count++)
        {
            RowFit fit = RowFit.For(bar, count, length, trailing);
            Assert.True(count > 28 || thickness > 56 || fit.Pitch > RowFit.MinPitch, $"{count} icons are already too many");
            if (fit.Pitch <= RowFit.MinPitch) break;

            (double start, double begins, double ends) = Laid(bar, fit, count, length);
            Assert.True(ends <= length - trailing + 1e-6, $"{count} icons end {ends - (length - trailing):F1} into the tray");
            Assert.True(start >= -1e-6, $"{count} icons push Start off the bar");
            Assert.Equal(start + bar.Slot.Pitch, begins, 6);
        }
    }

    /// <summary>The bug: sixteen icons and more on a side bar, drawn over the clock.</summary>
    [Fact]
    public void The_Reported_Row_Closes_Up()
    {
        (BarMetrics bar, double length, double trailing) = At(BarEdge.Left, Alignment.Start, 56);
        Assert.True(bar.RowLeadClearance + 18 * bar.Slot.Pitch > length - trailing);

        RowFit fit = RowFit.For(bar, 18, length, trailing);
        Assert.True(fit.Pitch < bar.Slot.Pitch);
        Assert.Equal(1.0, fit.IconScale);
    }

    /// <summary>With room to spare nothing at all has changed.</summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void A_Row_With_Room_Is_Left_Alone(BarEdge edge, Alignment alignment, int thickness)
    {
        (BarMetrics bar, double length, double trailing) = At(edge, alignment, thickness);
        RowFit fit = RowFit.For(bar, 2, length, trailing);

        Assert.Equal(new RowFit(bar.Slot.Pitch, 1.0, 0.0), fit);
        Assert.Equal(1.0, fit.DriftRatio(bar.Scale), 9);
        Assert.Equal(BarWindow.HoverChipMargin * bar.Scale, fit.ChipMargin(bar.Scale), 9);
        Assert.Equal(BarWindow.HoverChipReach(false, bar.Scale), fit.ChipReach(false, bar.Scale), 9);
        Assert.Equal(BarWindow.HoverChipReach(true, bar.Scale), fit.ChipReach(true, bar.Scale), 9);
        Assert.Equal(bar.StartTrailClearance(2, length), fit.StartTrailClearance(bar, 2, length), 9);
    }

    /// <summary>A centred row gives up the middle before it gives up its spacing.</summary>
    [Fact]
    public void A_Centred_Row_Moves_Before_It_Closes_Up()
    {
        (BarMetrics bar, double length, double trailing) = At(BarEdge.Right, Alignment.Center, 48);
        RowFit fit = RowFit.For(bar, 14, length, trailing);

        Assert.True(fit.Shift > 0.0);
        Assert.Equal(bar.Slot.Pitch, fit.Pitch);
    }

    /// <summary>P5, however narrow the slot: the icon and its highlight stay inside it at the drift's extremes.</summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void Nothing_Leaves_A_Narrow_Slot(BarEdge edge, Alignment alignment, int thickness)
    {
        (BarMetrics bar, double length, double trailing) = At(edge, alignment, thickness);
        double drift = new SlotMetrics(bar.Slot.Pitch, BarWindow.ActiveIconExtent * bar.Scale).PeakOffset;

        for (int count = 1; count <= 60; count++)
        {
            RowFit fit = RowFit.For(bar, count, length, trailing);
            double icon = BarWindow.ActiveIconExtent * bar.Scale * fit.IconScale;
            double margin = fit.ChipMargin(bar.Scale);

            Assert.True(icon / 2.0 + drift * fit.DriftRatio(bar.Scale) <= fit.Pitch / 2.0 + 1e-9, $"{count} icons");
            Assert.True(margin > 0.0, $"{count} icons leave the highlight no room");
            foreach (bool pane in new[] { false, true })
                Assert.True((icon / 2.0 + margin) * (pane ? BarWindow.HoverPaneGrowth : 1.0) + fit.ChipReach(pane, bar.Scale)
                            <= fit.Pitch / 2.0 + 1e-9, $"{count} icons, pane {pane}");
        }
    }

    /// <summary>Before the first layout the bar has no length, and that must not read as a full row.</summary>
    [Fact]
    public void An_Unmeasured_Bar_Has_Ordinary_Spacing() => Assert.Equal(
        new RowFit(SlotMetrics.BasePitch, 1.0, 0.0),
        RowFit.For(new BarMetrics(BarEdge.Left), 40, double.PositiveInfinity, 200));

    /// <summary>The template must draw from the row's own size and drift; Start's would leave a narrow slot.</summary>
    [Fact]
    public void The_Row_Is_Drawn_From_Its_Own_Figures()
    {
        string at = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(at, "Umbra.slnx"))) at = Path.GetDirectoryName(at)!;
        string xaml = File.ReadAllText(Path.Combine(at, "src", "Umbra.Shell", "BarWindow.xaml"));

        int from = xaml.IndexOf("x:Name=\"WindowList\"", StringComparison.Ordinal);
        string row = xaml[from..xaml.IndexOf("</ItemsControl>", from, StringComparison.Ordinal)];

        Assert.Contains("RowIconExtent", row);
        Assert.Contains("RowOffset.X", row);
        Assert.DoesNotContain("{Binding IconExtent", row);
        Assert.DoesNotContain("{Binding ContentOffset", row);
    }
}