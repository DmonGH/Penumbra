using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Umbra.Core.Layout;
using Umbra.Core.Motion;
using Umbra.Shell.Motion;
using Umbra.Shell.Rendering;
using Umbra.Shell.Settings;
using Umbra.Shell.Wear;

namespace Umbra.Shell.Tests;

/// <summary>The bar at every thickness the settings accept: it fits, nothing leaves its slot, and the clock can be read.</summary>
public class BarThicknessTests
{
    public static TheoryData<BarEdge, int> Bars()
    {
        TheoryData<BarEdge, int> all = [];
        foreach (BarEdge edge in Enum.GetValues<BarEdge>())
            foreach (int thickness in (int[])[UmbraSettings.MinBarThickness, 36, 40, 48, 56, UmbraSettings.MaxBarThickness])
                all.Add(edge, thickness);
        return all;
    }

    private static BarMetrics Bar(BarEdge edge, int thickness) =>
        new(edge, Alignment.Start, BarMetrics.ScaleFor(thickness), baseIconExtent: 18.0);

    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    [InlineData(56)]
    public void A_Horizontal_Bar_Is_As_Thick_As_It_Was_Set(int thickness)
    {
        Assert.Equal(thickness, Bar(BarEdge.Bottom, thickness).ReservedExtent, 9);
        Assert.Equal(thickness * 7.0 / 6.0, Bar(BarEdge.Left, thickness).ReservedExtent, 9);
    }

    /// <summary>P5 for the grown icon, its highlight and the running line, over a day of drift.</summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void Nothing_In_The_Row_Leaves_Its_Slot(BarEdge edge, int thickness)
    {
        BarMetrics bar = Bar(edge, thickness);
        BarMetrics drift = BarWindow.IconDriftMetricsFor(bar);
        double icon = BarWindow.ActiveIconExtent * bar.Scale / 2.0;
        double chip = icon + BarWindow.HoverChipMargin * bar.Scale;
        double reach = BarWindow.HoverChipReach(holographic: false, bar.Scale);
        const double line = 20.0 / 2.0;

        for (double t = 0; t < 24 * 3600; t += 3.1)
        {
            MotionOffset offset = MotionDriver.IconOffset(t, drift);
            double along = Math.Abs(offset.Along);

            Assert.True(icon + along <= bar.Slot.Pitch / 2.0);
            Assert.True(line + along <= bar.Slot.Pitch / 2.0, $"line reaches {line + along:F2} of {bar.Slot.Pitch / 2:F2}");
            Assert.True(chip + Math.Min(reach, along) <= bar.Slot.Pitch / 2.0 + 1e-9);
            Assert.True(chip + Math.Min(reach, Math.Abs(offset.Across)) <= bar.ContentBand / 2.0);
        }
    }

    /// <summary>The clock's lines fit across a horizontal bar at the far end of its drift, whichever lines it shows.</summary>
    [Theory]
    [InlineData(32)]
    [InlineData(36)]
    [InlineData(40)]
    [InlineData(48)]
    [InlineData(56)]
    [InlineData(72)]
    public void The_Clock_Fits_Across_A_Horizontal_Bar(int thickness)
    {
        BarMetrics bar = Bar(BarEdge.Bottom, thickness);
        double text = BarWindow.DateFitsUnderTime(bar.Scale)
            ? Text("00:00:00", BarWindow.ClockTimeFontSizeFor(bar.Scale)).Height + Text("Wed 30 Sep", BarWindow.ClockDateFontSizeFor(bar.Scale)).Height
            : Text("00:00:00", BarWindow.ClockTimeFontSizeFor(bar.Scale)).Height;
        double drift = bar.ShortAxisPeakOffset * MotionDriver.ClockShortAxisScale;

        Assert.True(text / 2.0 + drift <= bar.ContentBand / 2.0 + 0.5, $"{text:F1} DIP of text, {drift:F1} of drift in {bar.ContentBand:F1}");
    }

    [Fact]
    public void Only_The_Small_Bar_Drops_The_Date()
    {
        Assert.False(BarWindow.DateFitsUnderTime(BarMetrics.ScaleFor(32)));
        Assert.True(BarWindow.DateFitsUnderTime(BarMetrics.ScaleFor(40)));
        Assert.True(BarWindow.DateFitsUnderTime(1.0));
    }

    /// <summary>The thinnest side bar still has room for the time alone.</summary>
    [Fact]
    public void The_Time_Fits_Across_The_Thinnest_Side_Bar()
    {
        BarMetrics bar = Bar(BarEdge.Left, UmbraSettings.MinBarThickness);
        Assert.True(Text("00:00", BarWindow.ClockTimeFontSizeFor(bar.Scale)).Width <= bar.ContentBand - 4);
    }

    [Theory]
    [InlineData("M/d/yyyy", "M/d")]
    [InlineData("dd.MM.yyyy", "dd.MM")]
    [InlineData("yyyy-MM-dd", "MM-dd")]
    [InlineData("dd/MM/yy", "dd/MM")]
    [InlineData("yyyy. MM. dd.", "MM. dd.")]
    [InlineData("yyyy", "dd/MM")]
    public void The_Year_Comes_Out_Of_The_Users_Own_Date_Format(string pattern, string expected)
    {
        CultureInfo culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.DateTimeFormat.ShortDatePattern = pattern;
        Assert.Equal(expected, ClockText.DayAndMonth(culture));
    }

    /// <summary>Trying a thinner bar must not save over the record of the full-size one.</summary>
    [Fact]
    public void Each_Thickness_Has_Its_Own_Wear_Record()
    {
        List<string> paths = [];
        foreach (BarEdge edge in Enum.GetValues<BarEdge>())
            foreach (int thickness in (int[])[32, 40, 48, 56])
                paths.Add(WearSampler.PathFor(null, primary: true, edge, thickness));

        Assert.Equal(paths.Count, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(WearSampler.DefaultPath, WearSampler.PathFor(null, primary: true, BarEdge.Bottom, UmbraSettings.DefaultBarThickness));
    }

    [Theory]
    [InlineData("40", 40)]
    [InlineData("32", 32)]
    [InlineData("31", 48)]
    [InlineData("500", 48)]
    [InlineData("thin", 48)]
    public void The_File_Accepts_Only_A_Thickness_That_Works(string value, int expected)
    {
        string path = Path.Combine(Path.GetTempPath(), $"umbra-thickness-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(path, $"barThickness = {value}");
            UmbraSettings read = UmbraSettings.Load(path);
            Assert.Equal(expected, read.BarThickness);

            read.Save(path);
            Assert.Equal(expected, UmbraSettings.Load(path).Clone().BarThickness);
        }
        finally { File.Delete(path); }
    }

    private static FormattedText Text(string text, double size) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, Brushes.White, 1.5);
}
