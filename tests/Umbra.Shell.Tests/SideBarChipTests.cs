using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Umbra.Core.Layout;

namespace Umbra.Shell.Tests;

/// <summary>The hover panes behind the trailing controls, which were thin strips on a side bar.</summary>
public class SideBarChipTests
{
    private const double HoverScale = 1.06;

    /// <summary>A pane is as deep across a side bar as a bottom bar's is tall, and never thinner than the glyph.</summary>
    [Theory]
    [InlineData(BarEdge.Bottom)]
    [InlineData(BarEdge.Left)]
    [InlineData(BarEdge.Right)]
    public void A_Slots_Pane_Is_The_Same_Shape_On_Every_Edge(BarEdge edge)
    {
        BarMetrics metrics = new(edge);
        Thickness margin = BarWindow.SlotChipMargin(edge.IsVertical(), metrics.ContentBand, 2);

        double slotWidth = edge.IsVertical() ? metrics.ContentBand : BarWindow.TrayPitchExtent;
        double slotHeight = edge.IsVertical() ? BarWindow.TrayPitchExtent : metrics.ContentBand;
        double width = slotWidth - margin.Left - margin.Right;
        double height = slotHeight - margin.Top - margin.Bottom;

        Assert.Equal(36.0, edge.IsVertical() ? width : height, 9);
        Assert.Equal(22.0, edge.IsVertical() ? height : width, 9);
        Assert.True(Math.Min(width, height) > BarWindow.TrayGlyphExtent);
    }

    /// <summary>The clock's pane covers both lines, and grown on hover it still fits the bar.</summary>
    [Fact]
    public void The_Side_Clocks_Pane_Covers_Both_Lines_And_Fits_The_Bar()
    {
        double lines = Text("00:00:00", 14).Height + Text("10/22/2026", 10).Height;
        Assert.True(BarWindow.SideClockHeightFor(1.0) - 4 >= lines, $"{lines:F1} DIP of text");

        double width = BarMetrics.BaseVerticalContentBand - 2 * BarWindow.SideClockChipInset;
        Assert.True(width * HoverScale <= BarMetrics.BaseVerticalContentBand);
        Assert.True(width >= Text("00:00:00", 14).Width);
    }

    /// <summary>The language pane is a key, not a letterbox: neither side much longer than the other.</summary>
    [Fact]
    public void The_Side_Language_Pane_Is_Roughly_Square()
    {
        double width = Text("NOB", 12).Width + 14;
        Assert.InRange(width / BarWindow.SideLanguageHeight, 0.75, 1.35);
    }

    private static FormattedText Text(string text, double size) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, Brushes.White, 1.5);
}
