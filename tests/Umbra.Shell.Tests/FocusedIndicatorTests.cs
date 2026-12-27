using System.Globalization;
using System.Windows.Media;
using Umbra.Core.Color;
using Umbra.Core.Layout;
using Umbra.Core.Tiers;
using Umbra.Shell.Rendering;
using Umbra.Shell.Rendering.Themes;

namespace Umbra.Shell.Tests;

/// <summary>The line under the application whose window is in front, and how it stands out.</summary>
public class FocusedIndicatorTests
{
    private static readonly Color Accent = Color.FromRgb(0x20, 0xC0, 0xD0);

    private static Color Draw(double level, bool active, Color? accent = null) =>
        ((SolidColorBrush)new IndicatorBrushConverter().Convert(
            [level, active, accent ?? Accent], typeof(Brush), null, CultureInfo.InvariantCulture)).Color;

    [Fact]
    public void The_Focused_Line_Is_The_Accent_While_The_Pointer_Is_On_The_Bar()
    {
        Assert.Equal(Accent, Draw(2.0, active: true));
        Assert.NotEqual(Accent, Draw(2.0, active: false));
    }

    /// <summary>Tier 0 draws nothing and Tier 1 the same dim grey, focused or not (§3.1).</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void At_Rest_The_Focused_Line_Is_Like_The_Others(double level) =>
        Assert.Equal(Draw(level, active: false), Draw(level, active: true));

    [Fact]
    public void A_Dormant_Bar_Draws_No_Line() => Assert.Equal(Colors.Black, Draw(0.0, active: true));

    /// <summary>No jump where the grey hands over to the ramp.</summary>
    [Fact]
    public void The_Accent_Arrives_Gradually()
    {
        Color start = Draw(1.0, active: true);
        Color next = Draw(1.01, active: true);

        Assert.True(Math.Abs(next.G - start.G) <= 6, $"{start} -> {next}");
        Assert.NotEqual(Accent, Draw(1.5, active: true));
    }

    /// <summary>The user may pick black. The line must not vanish or fall below its neighbours.</summary>
    [Theory]
    [InlineData(0x00, 0x00, 0x00)]
    [InlineData(0x20, 0x20, 0x60)]
    public void An_Accent_Too_Dark_To_See_Leaves_The_Line_Grey(byte r, byte g, byte b) =>
        Assert.Equal(Draw(2.0, active: false), Draw(2.0, active: true, Color.FromRgb(r, g, b)));

    [Fact]
    public void Every_Theme_Has_An_Accent_That_Shows()
    {
        foreach (ThemePreset theme in UmbraTheme.Presets)
        {
            Rgb drawn = Srgb.CapLuminance(Rgb.FromHex(theme.Colours.BarAccent), TierPalette.Tier2LuminanceCap);
            Assert.True(IndicatorBrushConverter.Shows(Color.FromRgb(drawn.R, drawn.G, drawn.B)), theme.Name);
        }
    }

    /// <summary>P5: the longer line still stays inside its slot at the drift's extremes.</summary>
    [Fact]
    public void The_Longer_Line_Stays_In_Its_Slot()
    {
        double half = new IndicatorWidthConverter().Active / 2.0;
        double drift = new SlotMetrics(SlotMetrics.BasePitch, BarWindow.ActiveIconExtent).PeakOffset;

        Assert.True(half + drift <= SlotMetrics.BasePitch / 2.0);
    }
}
