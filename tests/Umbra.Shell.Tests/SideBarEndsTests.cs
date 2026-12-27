using System.Reflection;
using System.Windows;
using Umbra.Core.Layout;
using Umbra.Shell.Rendering;

namespace Umbra.Shell.Tests;

/// <summary>
/// Which end of the bar the trailing group and the show-desktop control are at, and that the
/// control never lies over Start.
/// </summary>
/// <remarks>
/// On a side bar the control was in the bottom corner, where Start is, while the clock was at the
/// top. Measured on the 150% laptop: four clicks in five down the Start button showed the desktop.
/// </remarks>
public class SideBarEndsTests
{
    private const double ScreenWidth = 1504;
    private const double ScreenHeight = 1003;

    public static TheoryData<BarEdge, Alignment> Placements()
    {
        TheoryData<BarEdge, Alignment> all = [];
        foreach (BarEdge edge in Enum.GetValues<BarEdge>())
            foreach (Alignment alignment in Enum.GetValues<Alignment>())
                all.Add(edge, alignment);
        return all;
    }

    [Theory]
    [MemberData(nameof(Placements))]
    public void Show_Desktop_Never_Lies_Over_Start(BarEdge edge, Alignment alignment)
    {
        BarMetrics metrics = new(edge, alignment, baseIconExtent: 18.0);
        (double from, double to) desktop = ShowDesktopSpan(metrics);

        // Four icons beside Start, which is slot 0.
        Umbra.Core.Layout.Rect start = metrics.StartHitSlot(5, ScreenWidth, ScreenHeight);
        double startFrom = edge.IsVertical() ? start.Y : start.X;
        double startTo = edge.IsVertical() ? start.Bottom : start.Right;

        Assert.True(desktop.to <= startFrom || desktop.from >= startTo,
            $"show desktop {desktop.from:F0}..{desktop.to:F0} lies over Start {startFrom:F0}..{startTo:F0}");
    }

    [Theory]
    [MemberData(nameof(Placements))]
    public void Show_Desktop_Reaches_A_Screen_Corner(BarEdge edge, Alignment alignment)
    {
        BarMetrics metrics = new(edge, alignment);
        (double from, double to) = ShowDesktopSpan(metrics);

        Assert.True(from == 0.0 || to == metrics.AxisLength(ScreenWidth, ScreenHeight));
    }

    /// <summary>
    /// The row and the trailing group are at opposite ends of a side bar whenever the row is at one.
    /// </summary>
    [Theory]
    [InlineData(Alignment.Start, VerticalAlignment.Bottom, VerticalAlignment.Top)]
    [InlineData(Alignment.Top, VerticalAlignment.Top, VerticalAlignment.Bottom)]
    [InlineData(Alignment.Center, VerticalAlignment.Center, VerticalAlignment.Top)]
    public void The_Row_And_The_Clock_Are_At_Opposite_Ends(Alignment alignment, VerticalAlignment row, VerticalAlignment tray)
    {
        foreach (BarEdge edge in new[] { BarEdge.Left, BarEdge.Right })
        {
            Assert.Equal(row, BarWindow.RowVerticalAlignmentFor(new BarMetrics(edge, alignment)));
            Assert.Equal(tray, BarWindow.TrayVerticalAlignmentFor(new BarMetrics(edge, alignment)));
        }
    }

    /// <summary>At the top of a side bar nothing is held back but the control itself.</summary>
    [Theory]
    [InlineData(BarEdge.Left)]
    [InlineData(BarEdge.Right)]
    public void The_Tray_Sits_Against_Show_Desktop_On_A_Side_Bar(BarEdge edge) =>
        Assert.Equal(BarWindow.ShowDesktopWidth, BarWindow.TrailingReservedFor(new BarMetrics(edge, baseIconExtent: 18.0)));

    /// <summary>
    /// A live edge change tells every bound show-desktop property. Left out of the list, the control
    /// stayed at the old edge's place until the next restart.
    /// </summary>
    [Fact]
    public void A_Live_Edge_Change_Moves_Show_Desktop()
    {
        IEnumerable<string> bound = typeof(BarWindow)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Where(name => name.StartsWith("ShowDesktop", StringComparison.Ordinal));

        Assert.NotEmpty(bound);
        Assert.All(bound, name => Assert.Contains(name, BarWindow.PlacementProperties));
    }

    /// <summary>Where the control is along the bar, from the same figures the window lays it out by.</summary>
    private static (double From, double To) ShowDesktopSpan(BarMetrics metrics)
    {
        double length = metrics.AxisLength(ScreenWidth, ScreenHeight);
        double extent = BarWindow.TrailingReservedFor(metrics);

        // Top is the near end of a side bar; everything else in the group is at the far end.
        return BarWindow.ShowDesktopVerticalAlignmentFor(metrics) == VerticalAlignment.Top
            ? (0.0, extent)
            : (length - extent, length);
    }
}

/// <summary>
/// The tray row making room on a side bar, where the group is pinned at the chevron.
/// </summary>
public class TrayRoomPinnedAtChevronTests
{
    [Theory]
    [InlineData(3, 0, new[] { 1, 1, 1 })]
    [InlineData(3, 1, new[] { 0, 1, 1 })]
    [InlineData(3, 3, new[] { 0, 0, 0 })]
    [InlineData(0, 0, new int[0])]
    public void From_The_Menu_The_Chevron_Holds_Still_And_What_Is_Past_The_Row_Moves_Out(int count, int gap, int[] offsets)
    {
        TrayDrop.RoomLayout room = TrayDrop.Room(count, from: null, gap, pinnedAtChevron: true);

        Assert.Equal(offsets, room.Offsets);
        Assert.Equal(0, room.ChevronOffset);
        Assert.Equal(1, room.PastOffset);
        Assert.Equal(gap, room.GapSlot);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_Gap_Under_The_Pointer_Is_The_One_That_Opens(int slot)
    {
        foreach (double inside in new[] { 0.1, 10, 19.9 })
        {
            int gap = TrayDrop.RoomGapIndex(3, fromBar: false, 100, 20, 100 + slot * 20 + inside, pinnedAtChevron: true);
            Assert.Equal(slot, TrayDrop.Room(3, null, gap, pinnedAtChevron: true).GapSlot);
        }
    }

    /// <summary>From the bar the row keeps its length, so nothing outside it moves whichever end is pinned.</summary>
    [Fact]
    public void From_The_Bar_Nothing_Outside_The_Row_Moves()
    {
        foreach (int? gap in new int?[] { null, 0, 2 })
        {
            TrayDrop.RoomLayout room = TrayDrop.Room(3, from: 1, gap, pinnedAtChevron: true);
            Assert.Equal(0, room.ChevronOffset);
            Assert.Equal(0, room.PastOffset);
        }
    }
}
