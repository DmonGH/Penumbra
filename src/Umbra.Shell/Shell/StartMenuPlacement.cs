using Umbra.Core.Layout;

namespace Umbra.Shell.Shell;

/// <summary>A rectangle in physical pixels.</summary>
internal readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public PixelRect Moved(int dx, int dy) => new(Left + dx, Top + dy, Right + dx, Bottom + dy);
}

/// <summary>
/// Where the Start menu belongs for a bar: beside its Start button, whichever edge that is on.
/// </summary>
/// <remarks>
/// Pure, so every edge can be asserted without a Start menu. Everything is a move, never a resize:
/// the menu's process sleeps while it is closed, and a window resized under it is drawn with its
/// old layout, cut off at the bottom.
/// </remarks>
internal static class StartMenuPlacement
{
    /// <summary>The gap Windows leaves between the menu and the taskbar, in DIP.</summary>
    internal const double Gap = 12.0;

    /// <summary>
    /// Whether the bar is where Windows already opens Start: at the bottom, as thick as its own taskbar.
    /// </summary>
    public static bool IsWindowsOwn(BarMetrics bar) => bar.Edge == BarEdge.Bottom && bar.Scale == 1.0;

    /// <summary>
    /// How far the search results are from where Windows has them with its own taskbar at the bottom:
    /// on the taskbar, at the left or in the middle as <c>TaskbarAl</c> says, absent meaning the middle.
    /// </summary>
    /// <remarks>
    /// Their window is not the size of the work area, as Start's is, so its place has to be worked
    /// out. Windows' own taskbar can be on another edge since 26H2; nobody has measured the place
    /// there, so nothing is moved.
    /// </remarks>
    public static (int Dx, int Dy) SearchHome(PixelRect screen, PixelRect work, PixelRect results, int? taskbarAl)
    {
        if (results.Width <= 1) return (0, 0);
        if ((work.Left, work.Top, work.Right) != (screen.Left, screen.Top, screen.Right)) return (0, 0);

        return Move(new BarMetrics(BarEdge.Bottom, App.AlignmentFromWindows(taskbarAl)), work, results, 0);
    }

    /// <summary>
    /// How far to move something from where it is to where it belongs.
    /// </summary>
    /// <param name="bar">The bar's edge and row.</param>
    /// <param name="work">What the bar leaves of its screen.</param>
    /// <param name="panel">What the user sees of the menu, now.</param>
    /// <param name="gap">Room to leave between it and the edges, in pixels.</param>
    /// <param name="windowLeft">
    /// The left of the window the panel is drawn in, when that is bigger than the panel. Windows
    /// lines the panel up with the row inside it (TaskbarAl), so along a top or bottom bar it is
    /// the window that has to be in its place, not the panel.
    /// </param>
    public static (int Dx, int Dy) Move(BarMetrics bar, PixelRect work, PixelRect panel, int gap, int? windowLeft = null)
    {
        // Always a whole answer, never "leave it": a menu last moved for a side bar is still there.
        int dx = bar.Edge switch
        {
            BarEdge.Left => work.Left + gap - panel.Left,
            BarEdge.Right => work.Right - gap - panel.Right,
            _ when windowLeft is int left => work.Left - left,
            _ when bar.Alignment == Alignment.Center => work.Left + (work.Width - panel.Width) / 2 - panel.Left,
            _ => work.Left + gap - panel.Left,
        };

        int top = bar.Edge == BarEdge.Top || bar.RowAtTop ? work.Top + gap
            : bar.Edge.IsVertical() && bar.Alignment == Alignment.Center ? work.Top + (work.Height - panel.Height) / 2
            : work.Bottom - gap - panel.Height;

        // A menu taller than the room keeps its search box and its first row on screen.
        return (dx, Math.Max(top, work.Top) - panel.Top);
    }
}
