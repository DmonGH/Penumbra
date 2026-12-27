using Umbra.Shell.Shell;

namespace Umbra.Shell.Tests;

/// <summary>A click on Start while its menu is open closes the menu, once.</summary>
public class StartPressTests
{
    private readonly StartPress _press = new();

    [Fact]
    public void A_Click_With_The_Menu_Closed_Opens_It()
    {
        _press.Pressed(onStart: true, closedTheMenu: false);
        Assert.True(_press.Released());
    }

    /// <summary>The bug: the press closed the menu and the release's toggle opened it again.</summary>
    [Fact]
    public void A_Click_Whose_Press_Closed_The_Menu_Does_Not_Open_It_Again()
    {
        _press.Pressed(onStart: true, closedTheMenu: true);
        Assert.False(_press.Released());
    }

    [Fact]
    public void The_Click_After_That_Opens_It()
    {
        _press.Pressed(onStart: true, closedTheMenu: true);
        _press.Released();

        _press.Pressed(onStart: true, closedTheMenu: false);
        Assert.True(_press.Released());
    }

    /// <summary>One press answers for one release, even when the next press is never seen.</summary>
    [Fact]
    public void A_Release_Without_A_Press_Of_Its_Own_Is_Acted_On()
    {
        _press.Pressed(onStart: true, closedTheMenu: true);
        _press.Released();
        Assert.True(_press.Released());
    }

    /// <summary>Pressed on Start, slid off and let go: the next click must not be swallowed.</summary>
    [Fact]
    public void A_Press_That_Slid_Off_Is_Forgotten_By_The_Next_One()
    {
        _press.Pressed(onStart: true, closedTheMenu: true);
        _press.Pressed(onStart: true, closedTheMenu: false);
        Assert.True(_press.Released());
    }

    /// <summary>Pressed elsewhere on the bar, which closes the menu too, then released over Start.</summary>
    [Fact]
    public void A_Press_Elsewhere_On_The_Bar_Does_Not_Count_As_Starts()
    {
        _press.Pressed(onStart: false, closedTheMenu: true);
        Assert.True(_press.Released());
    }
}
