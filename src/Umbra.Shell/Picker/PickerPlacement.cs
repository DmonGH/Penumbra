using System.Windows;
using Umbra.Core.Layout;
using Rect = System.Windows.Rect;

namespace Umbra.Shell.Picker;

/// <summary>
/// Where the window preview goes: beside the bar, centred on its icon, and kept on the bar's own
/// monitor.
/// </summary>
/// <remarks>
/// <para>
/// <b>The bar's own monitor is the whole point.</b> The preview used to be kept inside
/// <see cref="SystemParameters.WorkArea"/>, which is always the primary monitor's. A bar on any
/// other monitor asked for a place beside its icon and was handed the nearest corner of the
/// primary one, which is how it was reported.
/// </para>
/// <para>
/// Every rectangle is in the same units, whichever they are. The caller works in physical pixels
/// over the bar's own scale, so a monitor to the left of or above the primary has negative
/// coordinates here, and that is ordinary.
/// </para>
/// </remarks>
internal static class PickerPlacement
{
    /// <summary>Clearance between the preview and the bar.</summary>
    internal const double Gap = 8.0;

    /// <summary>Clearance kept from the edges of the work area.</summary>
    internal const double Margin = 4.0;

    /// <summary>The preview's top-left corner.</summary>
    /// <param name="edge">The edge the bar is on.</param>
    /// <param name="anchor">The icon the preview belongs to.</param>
    /// <param name="bar">The bar.</param>
    /// <param name="size">The preview.</param>
    /// <param name="work">The work area of the monitor the bar is on.</param>
    public static Point Beside(BarEdge edge, Rect anchor, Rect bar, Size size, Rect work)
    {
        double left, top;

        if (edge.IsVertical())
        {
            left = edge == BarEdge.Left ? bar.Right + Gap : bar.Left - size.Width - Gap;
            top = anchor.Top + anchor.Height / 2 - size.Height / 2;
        }
        else
        {
            left = anchor.Left + anchor.Width / 2 - size.Width / 2;
            top = edge == BarEdge.Top ? bar.Bottom + Gap : bar.Top - size.Height - Gap;
        }

        return new Point(
            Keep(left, size.Width, work.Left, work.Right),
            Keep(top, size.Height, work.Top, work.Bottom));
    }

    /// <summary>A place <paramref name="by"/> nearer the bar, for the preview to slide out from.</summary>
    public static Point TowardsBar(BarEdge edge, Point at, double by) => edge switch
    {
        BarEdge.Left => new Point(at.X - by, at.Y),
        BarEdge.Right => new Point(at.X + by, at.Y),
        BarEdge.Top => new Point(at.X, at.Y - by),
        _ => new Point(at.X, at.Y + by),
    };

    /// <summary>Holds a span inside the work area; one too long for it starts at its near edge.</summary>
    private static double Keep(double at, double length, double from, double to) =>
        Math.Clamp(at, from + Margin, Math.Max(from + Margin, to - length - Margin));
}
