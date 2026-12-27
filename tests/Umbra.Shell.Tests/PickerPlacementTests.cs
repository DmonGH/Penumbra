using System.Windows;
using Umbra.Core.Layout;
using Umbra.Shell.Picker;
using Rect = System.Windows.Rect;

namespace Umbra.Shell.Tests;

/// <summary>
/// Where the window preview opens. Reported as "hovering over an icon on a second monitor shows
/// the preview in the corner of your primary window".
/// </summary>
public class PickerPlacementTests
{
    private static readonly Size Preview = new(234, 172);
    private const double Thickness = 48;
    private const double Pitch = 44;

    /// <summary>A primary monitor at the origin, and others on every side of it.</summary>
    public static TheoryData<double, double, double, double, BarEdge> Bars()
    {
        TheoryData<double, double, double, double, BarEdge> data = [];
        foreach (Rect screen in (Rect[])
                 [
                     new(0, 0, 2560, 1440), new(2560, 0, 1920, 1080), new(-1920, 200, 1920, 1080),
                     new(300, -1080, 1920, 1080), new(0, 1440, 2560, 1440),
                 ])
            foreach (BarEdge edge in Enum.GetValues<BarEdge>())
                data.Add(screen.X, screen.Y, screen.Width, screen.Height, edge);
        return data;
    }

    private static Rect BarOn(Rect screen, BarEdge edge) => edge switch
    {
        BarEdge.Bottom => new Rect(screen.Left, screen.Bottom - Thickness, screen.Width, Thickness),
        BarEdge.Top => new Rect(screen.Left, screen.Top, screen.Width, Thickness),
        BarEdge.Left => new Rect(screen.Left, screen.Top, Thickness, screen.Height),
        _ => new Rect(screen.Right - Thickness, screen.Top, Thickness, screen.Height),
    };

    private static Rect WorkOn(Rect screen, BarEdge edge) => edge switch
    {
        BarEdge.Bottom => new Rect(screen.Left, screen.Top, screen.Width, screen.Height - Thickness),
        BarEdge.Top => new Rect(screen.Left, screen.Top + Thickness, screen.Width, screen.Height - Thickness),
        BarEdge.Left => new Rect(screen.Left + Thickness, screen.Top, screen.Width - Thickness, screen.Height),
        _ => new Rect(screen.Left, screen.Top, screen.Width - Thickness, screen.Height),
    };

    /// <summary>An icon <paramref name="along"/> pixels from the start of the bar.</summary>
    private static Rect IconOn(Rect bar, BarEdge edge, double along) => edge.IsVertical()
        ? new Rect(bar.Left, bar.Top + along, Thickness, Pitch)
        : new Rect(bar.Left + along, bar.Top, Pitch, Thickness);

    /// <summary>The slide starts against the bar: never over it, and never past the preview's place.</summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void It_Slides_Out_From_The_Bars_Edge(double x, double y, double w, double h, BarEdge edge)
    {
        Rect screen = new(x, y, w, h);
        Rect bar = BarOn(screen, edge);
        Point rest = PickerPlacement.Beside(edge, IconOn(bar, edge, 500), bar, Preview, WorkOn(screen, edge));

        Rect start = new(PickerPlacement.TowardsBar(edge, rest, WindowPicker.OpenSlide), Preview);
        double gap = edge switch
        {
            BarEdge.Bottom => bar.Top - start.Bottom,
            BarEdge.Top => start.Top - bar.Bottom,
            BarEdge.Left => start.Left - bar.Right,
            _ => bar.Left - start.Right,
        };

        Assert.Equal(0.0, gap, 6);
        Assert.Equal(rest, PickerPlacement.TowardsBar(edge, rest, 0.0));
    }

    /// <summary>In the middle of the bar: against it, and centred on its icon, on its monitor.</summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void It_Opens_Against_The_Bar_Centred_On_The_Icon(double x, double y, double w, double h, BarEdge edge)
    {
        Rect screen = new(x, y, w, h);
        Rect bar = BarOn(screen, edge);
        Rect icon = IconOn(bar, edge, 500);

        Rect placed = new(PickerPlacement.Beside(edge, icon, bar, Preview, WorkOn(screen, edge)), Preview);

        Assert.True(screen.Contains(placed), $"{placed} is off {screen}");

        double gap = edge switch
        {
            BarEdge.Bottom => bar.Top - placed.Bottom,
            BarEdge.Top => placed.Top - bar.Bottom,
            BarEdge.Left => placed.Left - bar.Right,
            _ => bar.Left - placed.Right,
        };
        Assert.Equal(PickerPlacement.Gap, gap, 6);

        double offCentre = edge.IsVertical()
            ? placed.Top + placed.Height / 2 - (icon.Top + icon.Height / 2)
            : placed.Left + placed.Width / 2 - (icon.Left + icon.Width / 2);
        Assert.Equal(0, offCentre, 6);
    }

    /// <summary>At either end of the bar it slides along it, and stays on the bar's monitor.</summary>
    [Theory]
    [MemberData(nameof(Bars))]
    public void At_The_Ends_It_Stays_On_The_Bars_Monitor(double x, double y, double w, double h, BarEdge edge)
    {
        Rect screen = new(x, y, w, h);
        Rect bar = BarOn(screen, edge);
        Rect work = WorkOn(screen, edge);
        double length = edge.IsVertical() ? h : w;

        foreach (double along in (double[])[0, length - Pitch])
        {
            Rect placed = new(
                PickerPlacement.Beside(edge, IconOn(bar, edge, along), bar, Preview, work), Preview);
            Assert.True(work.Contains(placed), $"icon at {along}: {placed} is outside {work}");
        }
    }

    /// <summary>More windows than the monitor is wide: the first stays reachable.</summary>
    [Fact]
    public void A_Preview_Wider_Than_The_Monitor_Starts_At_Its_Near_Edge()
    {
        Rect screen = new(2560, 0, 1080, 1920);
        Rect bar = BarOn(screen, BarEdge.Bottom);

        Point placed = PickerPlacement.Beside(
            BarEdge.Bottom, IconOn(bar, BarEdge.Bottom, 900), bar, new Size(1700, 172), WorkOn(screen, BarEdge.Bottom));

        Assert.Equal(2560 + PickerPlacement.Margin, placed.X, 6);
    }
}
