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

    /// <summary>Whatever the user picks, black included, the line outshines its neighbours.</summary>
    [Theory]
    [InlineData("#000000")]
    [InlineData("#202060")]
    [InlineData("#077089")]
    [InlineData("#0000FF")]
    [InlineData("#600000")]
    public void A_Dark_Accent_Is_Brightened(string hex)
    {
        double light = Srgb.RelativeLuminance(IndicatorBrushConverter.Visible(Rgb.FromHex(hex)));

        Assert.InRange(light, IndicatorBrushConverter.MinimumLuminance - 0.005, TierPalette.Tier2LuminanceCap);
    }

    /// <summary>Still the user's colour: the channels keep their order.</summary>
    [Fact]
    public void A_Brightened_Accent_Keeps_Its_Hue()
    {
        Rgb teal = IndicatorBrushConverter.Visible(Rgb.FromHex("#077089"));
        Assert.True(teal.B > teal.G && teal.G > teal.R + 100, $"{teal}");

        Rgb blue = IndicatorBrushConverter.Visible(Rgb.FromHex("#0000FF"));
        Assert.True(blue.B > blue.R + 50 && blue.R == blue.G, $"{blue}");
    }

    [Fact]
    public void Every_Themes_Accent_Is_Drawn_As_It_Is()
    {
        foreach (ThemePreset theme in UmbraTheme.Presets)
        {
            Rgb drawn = Srgb.CapLuminance(Rgb.FromHex(theme.Colours.BarAccent), TierPalette.Tier2LuminanceCap);
            Assert.True(drawn == IndicatorBrushConverter.Visible(drawn), theme.Name);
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
