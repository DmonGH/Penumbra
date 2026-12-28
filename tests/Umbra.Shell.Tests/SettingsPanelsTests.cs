using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Umbra.Core.Layout;
using Umbra.Shell.Settings;

namespace Umbra.Shell.Tests;

/// <summary>
/// The icon row's choices, and the bar's hover while one of the settings window's panels is open.
/// </summary>
public class SettingsPanelsTests
{
    [Theory]
    [InlineData(BarEdge.Bottom, Alignment.Start, "Left", "Left,Centred")]
    [InlineData(BarEdge.Top, Alignment.Center, "Centred", "Left,Centred")]
    [InlineData(BarEdge.Bottom, Alignment.Top, "Left", "Left,Centred")]
    [InlineData(BarEdge.Left, Alignment.Start, "Bottom", "Top,Centred,Bottom")]
    [InlineData(BarEdge.Right, Alignment.Top, "Top", "Top,Centred,Bottom")]
    [InlineData(BarEdge.Left, Alignment.Center, "Centred", "Top,Centred,Bottom")]
    public void The_Icon_Row_Offers_Only_What_The_Edge_Has(BarEdge edge, Alignment stored, string shown, string offered) => OnSta(() =>
    {
        SettingsWindow window = Shown(new UmbraSettings { Edge = edge, Alignment = stored });
        try
        {
            Assert.Equal(offered, string.Join(",", window.AlignmentBox.Items.Cast<object>()));
            Assert.Equal(shown, window.AlignmentBox.SelectedItem?.ToString());
        }
        finally { window.Close(); }
    });

    /// <summary>"Left" on a horizontal bar carries the stored Top, so moving back finds it.</summary>
    [Fact]
    public void A_Side_Bars_Top_Survives_A_Horizontal_Edge() => OnSta(() =>
    {
        SettingsWindow window = Shown(new UmbraSettings { Edge = BarEdge.Bottom, Alignment = Alignment.Top });
        try
        {
            object left = window.AlignmentBox.SelectedItem!;
            Assert.Equal(Alignment.Top, left.GetType().GetProperty("Value")!.GetValue(left));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void A_List_Gives_The_Mouse_Up_On_The_Bar_And_Takes_It_Back_Off_It() => OnSta(() =>
    {
        (Window window, DropDown list) = OpenList();
        object bar = new(), other = new();
        try
        {
            BarHoverThroughPanels.PointerOnBar(bar, true);
            Pump();
            Assert.Null(Mouse.Captured);
            Assert.True(list.IsDropDownOpen, "letting go of the mouse closed the list");

            // A second bar the pointer is not on ticks too.
            BarHoverThroughPanels.PointerOnBar(other, false);
            Assert.Null(Mouse.Captured);

            BarHoverThroughPanels.PointerOnBar(bar, false);
            Assert.Same(list, Mouse.Captured);
            Assert.True(list.IsDropDownOpen);

            // Holding it again, the list closes on losing it, as any ComboBox does.
            Mouse.Capture(null);
            Pump();
            Assert.False(list.IsDropDownOpen);
        }
        finally { BarHoverThroughPanels.BarPressed(); window.Close(); }
    });

    [Fact]
    public void A_Press_On_The_Bar_Closes_The_List() => OnSta(() =>
    {
        (Window window, DropDown list) = OpenList();
        try
        {
            BarHoverThroughPanels.PointerOnBar(this, true);
            BarHoverThroughPanels.BarPressed();
            Assert.False(list.IsDropDownOpen);
            Assert.False(BarHoverThroughPanels.Yielding);
        }
        finally { BarHoverThroughPanels.BarPressed(); window.Close(); }
    });

    [Fact]
    public void A_Menu_Gives_The_Mouse_Up_On_The_Bar_And_Takes_It_Back_Off_It() => OnSta(() =>
    {
        Border target = new() { Width = 50, Height = 20 };
        Window window = OnScreen(target);
        BarMenu menu = new() { PlacementTarget = target };
        menu.Items.Add(new MenuItem { Header = "one" });
        try
        {
            menu.IsOpen = true;
            Pump();
            Assert.Same(menu, Mouse.Captured);

            BarHoverThroughPanels.PointerOnBar(this, true);
            Pump();
            Assert.Null(Mouse.Captured);
            Assert.True(menu.IsOpen, "letting go of the mouse closed the menu");

            BarHoverThroughPanels.PointerOnBar(this, false);
            Pump();
            Assert.Same(menu, Mouse.Captured);
            Assert.True(menu.IsOpen);

            BarHoverThroughPanels.PointerOnBar(this, true);
            BarHoverThroughPanels.BarPressed();
            Pump();
            Assert.False(menu.IsOpen);
            Assert.False(BarHoverThroughPanels.Yielding);
        }
        finally { BarHoverThroughPanels.BarPressed(); menu.IsOpen = false; window.Close(); }
    });

    /// <summary>A menu that closes by itself while the pointer is on the bar leaves nothing behind.</summary>
    [Fact]
    public void A_Menu_Closed_While_Yielding_Can_Be_Opened_Again() => OnSta(() =>
    {
        Border target = new() { Width = 50, Height = 20 };
        Window window = OnScreen(target);
        BarMenu menu = new() { PlacementTarget = target };
        menu.Items.Add(new MenuItem { Header = "one" });
        try
        {
            for (int i = 0; i < 2; i++)
            {
                menu.IsOpen = true;
                Pump();
                Assert.Same(menu, Mouse.Captured);
                BarHoverThroughPanels.PointerOnBar(this, true);
                Assert.Null(Mouse.Captured);
                menu.IsOpen = false;
                Pump();
            }
        }
        finally { BarHoverThroughPanels.BarPressed(); menu.IsOpen = false; window.Close(); }
    });

    [Fact]
    public void A_Late_Closed_From_The_Last_Menu_Leaves_The_Next_One_Watched() => OnSta(() =>
    {
        Border target = new() { Width = 50, Height = 20 };
        Window window = OnScreen(target);
        BarMenu first = new() { PlacementTarget = target }, second = new() { PlacementTarget = target };
        Rendering.ContextMenuDismisser dismisser = new();
        try
        {
            dismisser.Watch(first);
            second.IsOpen = true;
            dismisser.Watch(second);
            dismisser.Closed(first);
            Assert.True(dismisser.IsWatching);

            dismisser.Closed(second);
            Assert.False(dismisser.IsWatching);
        }
        finally { dismisser.Release(); second.IsOpen = false; window.Close(); }
    });

    [Fact]
    public void Every_Text_Box_In_Settings_Has_Umbras_Own_Menu() => OnSta(() =>
    {
        SettingsWindow window = Shown(new UmbraSettings());
        try
        {
            foreach (TextBox box in new[] { window.AwaySeconds, window.BarAccentHex, window.BarTintHex, window.WindowBackgroundHex,
                                            window.WindowTextHex, window.WindowAccentHex, window.AppHoverHex })
                Assert.IsType<BarMenu>(box.ContextMenu);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void The_Colour_Pickers_Popup_Does_The_Same() => OnSta(() =>
    {
        Border target = new() { Width = 50, Height = 20 };
        Window window = OnScreen(target);
        Popup popup = new() { Child = new Border { Width = 50, Height = 50 }, PlacementTarget = target, StaysOpen = false };
        try
        {
            popup.IsOpen = true;
            BarHoverThroughPanels.Track(popup);
            Pump();
            Assert.NotNull(Mouse.Captured);

            BarHoverThroughPanels.PointerOnBar(this, true);
            Pump();
            Assert.Null(Mouse.Captured);
            Assert.True(popup.IsOpen);

            BarHoverThroughPanels.PointerOnBar(this, false);
            Assert.NotNull(Mouse.Captured);
            Assert.True(popup.IsOpen);

            BarHoverThroughPanels.PointerOnBar(this, true);
            BarHoverThroughPanels.BarPressed();
            Assert.False(popup.IsOpen);
        }
        finally { BarHoverThroughPanels.BarPressed(); BarHoverThroughPanels.Track(null); popup.IsOpen = false; window.Close(); }
    });

    private static (Window, DropDown) OpenList()
    {
        DropDown list = new() { Width = 100, Height = 24 };
        list.Items.Add("one");
        list.Items.Add("two");
        Window window = OnScreen(list);
        list.IsDropDownOpen = true;
        Pump();
        Assert.Same(list, Mouse.Captured);
        return (window, list);
    }

    private static Window OnScreen(UIElement content)
    {
        // On screen: a popup whose window is off it never opens.
        Window window = new()
        {
            Content = content, Width = 160, Height = 80, Left = 40, Top = 40,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        Pump();
        return window;
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static SettingsWindow Shown(UmbraSettings settings)
    {
        var window = new SettingsWindow(settings, _ => { }, () => { })
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000,
            ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        return window;
    }

    private static void OnSta(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
