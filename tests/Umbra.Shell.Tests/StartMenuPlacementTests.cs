using Umbra.Core.Layout;
using Umbra.Shell.Shell;

namespace Umbra.Shell.Tests;

/// <summary>Where the Start menu is moved to for each edge the bar can be on.</summary>
/// <remarks>The rectangles are the ones measured on the 150% laptop: a 1504 px high screen, the menu as Windows opens it.</remarks>
public class StartMenuPlacementTests
{
    private const int Gap = 18;
    private static readonly PixelRect Menu = new(19, 326, 981, 1414);

    private static PixelRect Placed(BarEdge edge, Alignment alignment, PixelRect work, PixelRect? from = null)
    {
        PixelRect panel = from ?? Menu;
        (int dx, int dy) = StartMenuPlacement.Move(new BarMetrics(edge, alignment), work, panel, Gap);
        return panel.Moved(dx, dy);
    }

    [Fact]
    public void Under_A_Top_Bar_It_Hangs_From_The_Bar()
    {
        PixelRect at = Placed(BarEdge.Top, Alignment.Start, new(0, 72, 2256, 1504));
        Assert.Equal(72 + Gap, at.Top);
        Assert.Equal(Gap, at.Left);
    }

    /// <summary>A centred row's menu is already centred by Windows, so it only moves up.</summary>
    [Fact]
    public void Under_A_Centred_Top_Bar_It_Stays_Centred()
    {
        PixelRect centred = Menu.Moved((2256 - Menu.Width) / 2 - Menu.Left, 0);
        Assert.Equal(centred.Left, Placed(BarEdge.Top, Alignment.Center, new(0, 72, 2256, 1504), centred).Left);
    }

    /// <summary>
    /// The search results keep where they were last put, so after a right bar they have to be brought
    /// back along the top as well as up to it.
    /// </summary>
    [Theory]
    [InlineData(Alignment.Start, 0)]
    [InlineData(Alignment.Center, 528)]
    public void Search_Results_Left_Behind_By_A_Side_Bar_Come_Back(Alignment alignment, int left)
    {
        PixelRect results = new(972, 379, 2172, 1504);
        (int dx, int dy) = StartMenuPlacement.Move(
            new BarMetrics(BarEdge.Top, alignment), new(0, 72, 2256, 1504), results, 0);
        Assert.Equal((left, 72), (results.Left + dx, results.Top + dy));
    }

    /// <summary>The menu is lined up inside its window by Windows, so there it is the window that goes home.</summary>
    [Fact]
    public void Along_The_Top_The_Menus_Window_Goes_Home()
    {
        PixelRect centred = new(1300, 326, 2262, 1414);
        (int dx, _) = StartMenuPlacement.Move(
            new BarMetrics(BarEdge.Top, Alignment.Center), new(0, 72, 2256, 1504), centred, Gap, windowLeft: 653);
        Assert.Equal(-653, dx);
    }

    /// <summary>The report: on a left bar the menu lay over the bar.</summary>
    [Theory]
    [InlineData(Alignment.Start)]
    [InlineData(Alignment.Top)]
    [InlineData(Alignment.Center)]
    public void Beside_A_Left_Bar_It_Clears_The_Bar(Alignment alignment) =>
        Assert.Equal(84 + Gap, Placed(BarEdge.Left, alignment, new(84, 0, 2256, 1504)).Left);

    [Theory]
    [InlineData(Alignment.Start)]
    [InlineData(Alignment.Top)]
    public void Beside_A_Right_Bar_It_Is_Against_The_Bar(Alignment alignment) =>
        Assert.Equal(2172 - Gap, Placed(BarEdge.Right, alignment, new(0, 0, 2172, 1504)).Right);

    /// <summary>On a side bar it is at the end Start is at.</summary>
    [Fact]
    public void On_A_Side_Bar_It_Follows_The_Start_Button()
    {
        PixelRect work = new(84, 0, 2256, 1504);
        Assert.Equal(1504 - Gap, Placed(BarEdge.Left, Alignment.Start, work).Bottom);
        Assert.Equal(Gap, Placed(BarEdge.Left, Alignment.Top, work).Top);

        PixelRect middle = Placed(BarEdge.Left, Alignment.Center, work);
        Assert.Equal(1504, middle.Top + middle.Bottom);
    }

    /// <summary>Already there means no move: the menu must not creep each time it opens.</summary>
    [Fact]
    public void A_Menu_In_Its_Place_Is_Left_Alone()
    {
        foreach (BarEdge edge in Enum.GetValues<BarEdge>())
            foreach (Alignment alignment in Enum.GetValues<Alignment>())
            {
                PixelRect work = new(84, 72, 2172, 1432);
                PixelRect there = Placed(edge, alignment, work);
                Assert.Equal((0, 0), StartMenuPlacement.Move(new BarMetrics(edge, alignment), work, there, Gap));
            }
    }

    /// <summary>On a short screen the search box stays reachable, whichever end the menu is at.</summary>
    [Fact]
    public void A_Menu_Taller_Than_The_Screen_Keeps_Its_Top() =>
        Assert.Equal(0, Placed(BarEdge.Left, Alignment.Start, new(84, 0, 2256, 900)).Top);

    /// <summary>
    /// Back at the bottom after a side bar, the menu is still at the side: a bar where Windows opens
    /// Start has nothing to do only if nothing was moved.
    /// </summary>
    [Fact]
    public void A_Bottom_Bar_Brings_Back_A_Menu_That_Was_Moved()
    {
        BarMetrics bottom = new(BarEdge.Bottom);
        Assert.False(StartMenuPlacer.HasWork(bottom, alreadyMoved: false));
        Assert.True(StartMenuPlacer.HasWork(bottom, alreadyMoved: true));
        Assert.True(StartMenuPlacer.HasWork(new BarMetrics(BarEdge.Left), alreadyMoved: false));
    }

    [Fact]
    public void Only_Windows_Own_Place_Is_Left_To_Windows()
    {
        Assert.True(StartMenuPlacement.IsWindowsOwn(new BarMetrics(BarEdge.Bottom)));
        Assert.False(StartMenuPlacement.IsWindowsOwn(new BarMetrics(BarEdge.Top)));
        Assert.False(StartMenuPlacement.IsWindowsOwn(new BarMetrics(BarEdge.Bottom, scale: BarMetrics.ScaleFor(56))));
    }
}
