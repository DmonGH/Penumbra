using Umbra.Core.Color;
using Umbra.Core.Tiers;
using Xunit;

namespace Umbra.Core.Tests;

/// <summary>The resting greys on a bar that shows the desktop: lifted, but never past Tier 2.</summary>
public class SeeThroughPaletteTests
{
    private static double Light(BarElement element, double level, bool seeThrough, double brightness = 1.0) =>
        Srgb.RelativeLuminance(TierPalette.Resolve(element, level, brightness, seeThrough).Monochrome);

    [Theory]
    [InlineData(BarElement.Clock)]
    [InlineData(BarElement.StartGlyph)]
    [InlineData(BarElement.PinnedIcon)]
    [InlineData(BarElement.RunningIcon)]
    [InlineData(BarElement.TrayIcon)]
    public void Resting_Content_Is_Much_Brighter(BarElement element) =>
        Assert.True(Light(element, 0, true) > 4 * Light(element, 0, false));

    /// <summary>The bar must still brighten, never dim, as the pointer comes to it.</summary>
    [Theory]
    [InlineData(BarElement.Clock)]
    [InlineData(BarElement.StartGlyph)]
    [InlineData(BarElement.RunningIndicator)]
    public void It_Never_Dims_As_The_Pointer_Arrives(BarElement element)
    {
        double before = 0;
        for (double level = 0; level <= 2.0; level += 0.05)
        {
            double light = Light(element, level, true);
            Assert.True(light >= before - 1e-3, $"{element} dims at {level:F2}: {before:F3} to {light:F3}");
            before = light;
        }
    }

    [Theory]
    [InlineData(BarElement.PinnedIcon)]
    [InlineData(BarElement.RunningIcon)]
    [InlineData(BarElement.TrayIcon)]
    public void Icons_Stay_Under_The_Tier_2_Cap(BarElement element) =>
        Assert.True(Light(element, 1, true) <= TierPalette.Tier2LuminanceCap + 0.01);

    /// <summary>Unlit is a black mark on a wallpaper, so the running line shows at rest there, and only there.</summary>
    [Fact]
    public void The_Running_Line_Is_Not_Black_Over_A_Desktop()
    {
        Assert.Equal(0.0, Light(BarElement.RunningIndicator, 0, false));
        Assert.True(Light(BarElement.RunningIndicator, 0, true) > 0.1);
        Assert.True(Light(BarElement.RunningIndicator, 0, true, TierPalette.MinRestingBrightness) > 0.005);
    }

    [Fact]
    public void The_Background_Stays_Black() =>
        Assert.Equal(0.0, Light(BarElement.Background, 0, true));
}
