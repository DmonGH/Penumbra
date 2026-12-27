using Umbra.Shell.Shell;

namespace Umbra.Shell.Tests;

/// <summary>
/// The bar over a fullscreen application: Win shows it and Win again hides it, unless the bar was
/// pressed, in which case only a press elsewhere hides it.
/// </summary>
public class FullScreenSurfacingTests
{
    private readonly FullScreenSurfacing _surfacing = new();

    private SurfacingChange Tick(bool startOpen, bool pressedElsewhere = false) =>
        _surfacing.Tick(startOpen, pressedElsewhere);

    [Fact]
    public void Win_Raises_The_Bar_And_Win_Again_Lowers_It()
    {
        Assert.Equal(SurfacingChange.Raise, Tick(startOpen: true));
        Assert.Equal(SurfacingChange.None, Tick(startOpen: true));
        Assert.Equal(SurfacingChange.Lower, Tick(startOpen: false));
    }

    // The report: a right-click on an icon closes Start so the menu is not drawn under it, and
    // following Start alone took the bar and the menu away on the next tick.
    [Fact]
    public void A_Press_On_The_Bar_Keeps_It_Up_After_Start_Closes()
    {
        Tick(startOpen: true);
        _surfacing.BarPressed();

        Assert.Equal(SurfacingChange.None, Tick(startOpen: false));
        Assert.Equal(SurfacingChange.None, Tick(startOpen: false));
        Assert.True(_surfacing.Raised);
    }

    [Fact]
    public void A_Held_Bar_Goes_On_The_First_Press_Elsewhere()
    {
        Tick(startOpen: true);
        _surfacing.BarPressed();
        Tick(startOpen: false);

        Assert.Equal(SurfacingChange.Lower, Tick(startOpen: false, pressedElsewhere: true));
        Assert.False(_surfacing.Raised);
    }

    // Owner's call: once the bar has been used, Win opening and closing Start again leaves it up.
    [Fact]
    public void Win_Twice_Does_Not_Lower_A_Held_Bar()
    {
        Tick(startOpen: true);
        _surfacing.BarPressed();
        Tick(startOpen: false);

        Assert.Equal(SurfacingChange.None, Tick(startOpen: true));
        Assert.Equal(SurfacingChange.None, Tick(startOpen: false));
        Assert.True(_surfacing.Raised);
    }

    [Fact]
    public void A_Press_Elsewhere_While_Start_Is_Open_Lowers_The_Bar_When_Start_Closes()
    {
        Tick(startOpen: true);
        _surfacing.BarPressed();

        Assert.Equal(SurfacingChange.None, Tick(startOpen: true, pressedElsewhere: true));
        Assert.Equal(SurfacingChange.Lower, Tick(startOpen: false));
    }

    [Fact]
    public void A_Press_While_The_Bar_Has_Given_Way_Holds_Nothing()
    {
        _surfacing.BarPressed();

        Assert.Equal(SurfacingChange.Raise, Tick(startOpen: true));
        Assert.Equal(SurfacingChange.Lower, Tick(startOpen: false));
    }

    [Fact]
    public void A_Hold_Does_Not_Outlive_The_Bar_Going_Down()
    {
        Tick(startOpen: true);
        _surfacing.BarPressed();
        Tick(startOpen: false, pressedElsewhere: true);

        Tick(startOpen: true);
        Assert.Equal(SurfacingChange.Lower, Tick(startOpen: false));
    }

    /// <summary>A tick on a left bar, which Start opens on top of.</summary>
    private SurfacingChange Left(double seconds, bool startOpen, bool pressedElsewhere = false, bool pointerOnBar = false) =>
        _surfacing.Tick(startOpen, pressedElsewhere, startCoversBar: true, pointerOnBar, TimeSpan.FromSeconds(seconds));

    // The report: Start opens over a left bar, so the bar was up only while it could not be seen.
    [Fact]
    public void Start_Closing_Uncovers_A_Left_Bar_For_A_While()
    {
        Assert.Equal(SurfacingChange.Raise, Left(0, startOpen: true));
        Assert.Equal(SurfacingChange.None, Left(1, startOpen: false));
        Assert.Equal(SurfacingChange.None, Left(4.9, startOpen: false));
        Assert.Equal(SurfacingChange.Lower, Left(5, startOpen: false));
        Assert.Equal(SurfacingChange.None, Left(9, startOpen: false));
    }

    [Fact]
    public void An_Uncovered_Bar_Stays_While_The_Pointer_Is_On_It()
    {
        Left(0, startOpen: true);
        Left(1, startOpen: false);

        for (double t = 2; t < 30; t++)
            Assert.Equal(SurfacingChange.None, Left(t, startOpen: false, pointerOnBar: true));

        Assert.Equal(SurfacingChange.None, Left(32, startOpen: false));
        Assert.Equal(SurfacingChange.Lower, Left(33, startOpen: false));
    }

    [Fact]
    public void A_Press_On_The_Game_Sends_An_Uncovered_Bar_Away_At_Once()
    {
        Left(0, startOpen: true);
        Left(1, startOpen: false);

        Assert.Equal(SurfacingChange.Lower, Left(1.1, startOpen: false, pressedElsewhere: true));
    }

    // Clicking the game, or an application in Start, closes Start too. That is not asking for the bar.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Start_Closed_By_A_Press_Elsewhere_Uncovers_Nothing(bool pressSeenBeforeStartCloses)
    {
        Left(0, startOpen: true);
        if (pressSeenBeforeStartCloses)
        {
            Assert.Equal(SurfacingChange.None, Left(1, startOpen: true, pressedElsewhere: true));
            Assert.Equal(SurfacingChange.Lower, Left(1.1, startOpen: false));
        }
        else
        {
            Assert.Equal(SurfacingChange.Lower, Left(1, startOpen: false, pressedElsewhere: true));
        }
    }

    [Fact]
    public void Win_Twice_More_Sends_An_Uncovered_Bar_Away()
    {
        Left(0, startOpen: true);
        Left(1, startOpen: false);

        Assert.Equal(SurfacingChange.None, Left(2, startOpen: true));
        Assert.Equal(SurfacingChange.Lower, Left(3, startOpen: false));

        // And the next time starts afresh.
        Assert.Equal(SurfacingChange.Raise, Left(10, startOpen: true));
        Assert.Equal(SurfacingChange.None, Left(11, startOpen: false));
    }

    [Fact]
    public void Pressing_An_Uncovered_Bar_Holds_It()
    {
        Left(0, startOpen: true);
        Left(1, startOpen: false);
        _surfacing.BarPressed();

        Assert.Equal(SurfacingChange.None, Left(60, startOpen: false));
        Assert.Equal(SurfacingChange.Lower, Left(61, startOpen: false, pressedElsewhere: true));
    }

    [Fact]
    public void Reset_Drops_An_Uncovered_Bar()
    {
        Left(0, startOpen: true);
        Left(1, startOpen: false);
        _surfacing.Reset();

        Assert.Equal(SurfacingChange.None, Left(1.1, startOpen: false));
        Assert.False(_surfacing.Raised);
    }

    [Fact]
    public void Reset_Drops_The_Hold()
    {
        Tick(startOpen: true);
        _surfacing.BarPressed();
        _surfacing.Reset();

        Assert.False(_surfacing.Raised);
        Assert.Equal(SurfacingChange.Raise, Tick(startOpen: true));
        Assert.Equal(SurfacingChange.Lower, Tick(startOpen: false));
    }
}
