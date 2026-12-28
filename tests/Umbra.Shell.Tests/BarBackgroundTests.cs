using System.Globalization;
using System.IO;
using System.Windows.Media;
using Umbra.Core.Tiers;
using Umbra.Shell.Rendering;
using Umbra.Shell.Settings;

namespace Umbra.Shell.Tests;

/// <summary>The bar's background setting: black unless asked, and what each choice puts over the desktop.</summary>
[Collection(RestingBrightnessCollection.Name)]
public class BarBackgroundTests
{
    [Fact]
    public void Black_Is_The_Default() => Assert.Equal(BarBackground.Black, new UmbraSettings().BarBackground);

    /// <summary>A black bar is all black whatever darkness is stored from the last time it was not.</summary>
    [Theory]
    [InlineData(BarBackground.Black, 0, 1.0)]
    [InlineData(BarBackground.Black, 50, 1.0)]
    [InlineData(BarBackground.Transparent, 0, 0.0)]
    [InlineData(BarBackground.Transparent, 50, 0.5)]
    [InlineData(BarBackground.Frosted, 90, 0.9)]
    public void The_Shade_Is_The_Chosen_Share_Of_Black(object background, int darkness, double shade) =>
        Assert.Equal(shade, BarWindow.ShadeFor((BarBackground)background, darkness), 9);

    [Theory]
    [InlineData("barBackground = frosted", BarBackground.Frosted, 50)]
    [InlineData("barBackground = 2", BarBackground.Black, 50)]
    [InlineData("barBackground = Transparent, Frosted", BarBackground.Black, 50)]
    [InlineData("barDarkness = 20", BarBackground.Black, 20)]
    [InlineData("barDarkness = 100", BarBackground.Black, 50)]
    [InlineData("barDarkness = -5", BarBackground.Black, 50)]
    public void The_File_Is_Read_And_Written_Back(string line, object background, int darkness)
    {
        string path = Path.Combine(Path.GetTempPath(), $"umbra-background-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(path, line);
            UmbraSettings.Load(path).Clone().Save(path);

            UmbraSettings read = UmbraSettings.Load(path);
            Assert.Equal((BarBackground)background, read.BarBackground);
            Assert.Equal(darkness, read.BarDarkness);
        }
        finally { File.Delete(path); }
    }

    /// <summary>A brush cached for one kind of bar is the wrong colour on the other.</summary>
    [Fact]
    public void Changing_The_Background_Changes_The_Greys_At_Once()
    {
        TierBrushConverter converter = new() { Element = BarElement.Clock };
        Color Drawn() => ((SolidColorBrush)converter.Convert(0.0, typeof(Brush), null, CultureInfo.InvariantCulture)).Color;

        try
        {
            Color black = Drawn();
            RestingBrightness.SeeThrough = true;
            Assert.True(Drawn().G > 2 * black.G);
            RestingBrightness.SeeThrough = false;
            Assert.Equal(black, Drawn());
        }
        finally { RestingBrightness.SeeThrough = false; }
    }
}
