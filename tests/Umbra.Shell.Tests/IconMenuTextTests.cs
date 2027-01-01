using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Umbra.Shell.Tests;

/// <summary>
/// The text of a menu item. Jump list entries are page titles and document names, so they can be
/// any length and hold any character.
/// </summary>
/// <remarks>
/// Found on Chrome's menu, 2027-01-01: one long page title made it 1,762 px wide on a 2,256 px
/// screen, and "r/OLED_Gaming" was drawn without its underscore.
/// </remarks>
public class IconMenuTextTests
{
    [Fact]
    public void A_Long_Title_Does_Not_Widen_The_Menu_Without_End() => OnSta(() =>
    {
        double one = Item(new string('m', 60)).DesiredSize.Width;
        double three = Item(new string('m', 180)).DesiredSize.Width;

        Assert.InRange(one, 200, 420);
        Assert.Equal(one, three, 3);
    });

    [Fact]
    public void A_Short_Title_Is_Not_Padded_To_The_Limit() => OnSta(() =>
        Assert.InRange(Item("Unpin from bar").DesiredSize.Width, 60, 250));

    [Fact]
    public void An_Underscore_In_A_Title_Is_Drawn() => OnSta(() =>
    {
        MenuItem item = Item("r/OLED_Gaming");

        // An access key is a different element, which draws the letter after the underscore.
        Assert.Null(Find<AccessText>(item));
        Assert.Contains(All<TextBlock>(item), t => t.Text == "r/OLED_Gaming");
    });

    private static MenuItem Item(string header)
    {
        var theme = new ResourceDictionary
        {
            Source = new Uri("/Umbra;component/Rendering/MenuTheme.xaml", UriKind.Relative),
        };
        var item = new MenuItem { Header = header, FontSize = 14, Style = (Style)theme["DarkMenuItem"] };
        item.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        item.Arrange(new Rect(item.DesiredSize));
        return item;
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject => All<T>(root).FirstOrDefault();

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (T below in All<T>(child)) yield return below;
        }
    }

    private static void OnSta(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
