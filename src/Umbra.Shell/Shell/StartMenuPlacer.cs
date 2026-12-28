using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Umbra.Core.Layout;
using Umbra.Shell.Diagnostics;
using Condition = System.Windows.Automation.Condition;
using Rect = System.Windows.Rect;

namespace Umbra.Shell.Shell;

/// <summary>
/// Moves the Start menu beside the bar when the bar is not where Windows expects a taskbar.
/// </summary>
/// <remarks>
/// <para>
/// <b>Design-spec §7.0 says this needs code injected into the menu's process. It does not.</b>
/// Measured 2026-12-28 on build 26300: Start is a transparent window the size of the work area with
/// the menu drawn in a corner of it, and that window accepts an ordinary <c>SetWindowPos</c> from
/// another process of the same user. It keeps the place across closing and opening. The search
/// results that replace the menu as the user types are a second window, moved the same way.
/// </para>
/// <para>
/// <b>It has to be put back.</b> Windows works Start's place out afresh only when the height of the
/// work area changes, so after a side bar had gone the menu went on opening on that side, over
/// nothing. <see cref="GoHome"/> undoes it, and it runs in the crash guard, which outlives the bar
/// however the bar ends. A marker file says there is something to undo.
/// </para>
/// <para>
/// <b>The search results do not keep the place they are given.</b> Windows puts them back at the
/// bottom the first time the user types after the bar has moved, so they are watched for as long as
/// Start is open.
/// </para>
/// <para>
/// The menu's own outline is not a window, so it is read through UI Automation, which is what a
/// screen reader does and can take as long as the other process likes. All of it runs off the UI
/// thread, and the moves are posted, not sent: the menu's process may be asleep.
/// </para>
/// <para>
/// Where any of it fails the menu is left where Windows put it, which is what every version before
/// this did.
/// </para>
/// </remarks>
internal sealed class StartMenuPlacer
{
    private const string StartHost = "StartMenuExperienceHost";
    private const string SearchHost = "SearchHost";

    /// <summary>From the top of the menu to the search box in it, and from the content of the phone panel to its edge, in DIP.</summary>
    private const double SearchBoxInset = 17.0, CompanionInset = 16.0;

    private int _running;

    /// <summary>Where the menu is drawn inside its window, once seen, so that it can be moved without waiting to look.</summary>
    private PixelRect? _panelInWindow;
    private (int Width, int Height) _windowSize;

    /// <summary>Set while the menu is somewhere Windows did not put it.</summary>
    internal static string DefaultMarkerPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Umbra", "start-menu-moved");

    /// <summary>
    /// Whether there is anything for this bar to do: it is not where Windows opens Start, or Start is
    /// still where an earlier place of the bar's put it.
    /// </summary>
    internal static bool HasWork(BarMetrics bar, bool alreadyMoved) => alreadyMoved || !StartMenuPlacement.IsWindowsOwn(bar);

    /// <summary>Whether the menu was last left beside the bar rather than on top of it.</summary>
    public bool IsBesideBar { get; private set; }

    /// <summary>Start has just opened: see that it is beside the bar. Returns at once.</summary>
    public void OnOpened(IntPtr barWindow, BarMetrics bar, double dpi, Func<bool> stillOpen)
    {
        if (!HasWork(bar, System.IO.File.Exists(DefaultMarkerPath))) return;
        if (Interlocked.Exchange(ref _running, 1) == 1) return;

        Task.Run(() =>
        {
            try { Place(barWindow, bar, dpi, stillOpen); }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException
                                        or TimeoutException or System.ComponentModel.Win32Exception)
            {
                IsBesideBar = false;
                BringUpLog.Write($"start menu: left where Windows put it, {e.GetType().Name}: {e.Message}");
            }
            finally { Volatile.Write(ref _running, 0); }
        });
    }

    /// <summary>The bar moved: until the menu is next placed, it may be anywhere.</summary>
    public void OnBarMoved() => IsBesideBar = false;

    private void Place(IntPtr barWindow, BarMetrics bar, double dpi, Func<bool> stillOpen)
    {
        IntPtr start = Find(StartHost);
        if (start == IntPtr.Zero) return;

        // Another screen's bar looks after a menu opened there.
        IntPtr monitor = MonitorFromWindow(barWindow, MonitorDefaultToNearest);
        if (MonitorFromWindow(start, MonitorDefaultToNearest) != monitor) return;

        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        PixelRect work = info.Work;
        int gap = (int)Math.Round(StartMenuPlacement.Gap * dpi);
        MarkMoved();

        IntPtr search = Find(SearchHost);
        KeepSearchBeside(search, bar, work);

        // Straight to where it went last time, before it has finished opening; then look properly.
        if (_panelInWindow is { } known && GetWindowRect(start, out PixelRect now)
            && (now.Width, now.Height) == _windowSize)
        {
            (int dx, int dy) = StartMenuPlacement.Move(bar, work, known.Moved(now.Left, now.Top), gap, now.Left);
            Shift(start, now, dx, dy);
        }

        if (Settled(start, dpi, stillOpen) is not { } panel || !GetWindowRect(start, out PixelRect window)) return;

        _panelInWindow = panel.Moved(-window.Left, -window.Top);
        _windowSize = (window.Width, window.Height);

        (int x, int y) = StartMenuPlacement.Move(bar, work, panel, gap, window.Left);
        bool moved = Shift(start, window, x, y);
        IsBesideBar = moved;

        if (x != 0 || y != 0)
            BringUpLog.Write($"start menu: at {panel.Left},{panel.Top},{panel.Right},{panel.Bottom}, " +
                             $"moved by {x},{y} beside the {bar.Edge} bar, ok={moved}");

        // Until it closes, or until something is plainly fighting us over it.
        for (int moves = 0; moves < 20 && stillOpen(); Thread.Sleep(30))
            if (KeepSearchBeside(search, bar, work)) moves++;
    }

    /// <summary>Puts the search results where the menu is. True when they had to be moved.</summary>
    private static bool KeepSearchBeside(IntPtr search, BarMetrics bar, PixelRect work)
    {
        if (search == IntPtr.Zero || !GetWindowRect(search, out PixelRect results) || results.Width <= 1) return false;

        // Their shadow is part of their window, and is the gap.
        (int dx, int dy) = StartMenuPlacement.Move(bar, work, results, 0);
        if (Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2) return false;

        return Shift(search, results, dx, dy);
    }

    /// <summary>
    /// Puts the menu back where Windows has it with its own taskbar, once the bar has gone. For the
    /// crash guard; does nothing unless a bar had moved it.
    /// </summary>
    /// <remarks>
    /// Its window fills the work area, so its place is the work area's own corner. The wait is for
    /// Explorer to have its taskbar's strip back, without which that corner is the wrong one.
    /// </remarks>
    public static void GoHome(TimeSpan settle, string? markerPath = null)
    {
        markerPath ??= DefaultMarkerPath;
        if (!System.IO.File.Exists(markerPath)) return;

        Thread.Sleep(settle);

        // A bar started in the meantime has its own idea of where the menu goes, and the marker is its.
        using (SingleInstance? held = SingleInstance.Claim(null, TimeSpan.Zero))
            if (held is null) return;

        IntPtr start = Find(StartHost);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (start != IntPtr.Zero && GetWindowRect(start, out PixelRect at)
            && GetMonitorInfo(MonitorFromWindow(start, MonitorDefaultToNearest), ref info))
        {
            (int dx, int dy) = (info.Work.Left - at.Left, info.Work.Bottom - at.Bottom);
            bool moved = Shift(start, at, dx, dy);
            BringUpLog.Write($"start menu: put back by {dx},{dy}, ok={moved}");
            SendSearchHome(info);
        }

        try { System.IO.File.Delete(markerPath); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, "start menu: could not clear its marker");
        }
    }

    /// <summary>
    /// The search results are a window of their own, and need the same. Left beside a top bar they
    /// stayed there, over Windows' own taskbar, because taking that bar away does not change the
    /// height of the work area.
    /// </summary>
    private static void SendSearchHome(MonitorInfo screen)
    {
        IntPtr search = Find(SearchHost);
        if (search == IntPtr.Zero || !GetWindowRect(search, out PixelRect results)) return;

        (int dx, int dy) = StartMenuPlacement.SearchHome(
            screen.Monitor, screen.Work, results, ExplorerTaskbarState.ReadAlignment());
        if (dx == 0 && dy == 0) return;

        bool moved = Shift(search, results, dx, dy);
        BringUpLog.Write($"start menu: search put back by {dx},{dy}, ok={moved}");
    }

    /// <summary>Written before the first move, so a bar that dies in the middle of one is still tidied up after.</summary>
    private static void MarkMoved()
    {
        if (System.IO.File.Exists(DefaultMarkerPath)) return;

        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(DefaultMarkerPath)!);
            System.IO.File.WriteAllText(DefaultMarkerPath, "");
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, "start menu: could not write its marker");
        }
    }

    /// <summary>The menu's outline once it has stopped moving, or null if it closed or cannot be read.</summary>
    private static PixelRect? Settled(IntPtr start, double dpi, Func<bool> stillOpen)
    {
        PixelRect? last = null;
        for (int i = 0; i < 20; i++)
        {
            Thread.Sleep(60);
            if (!stillOpen()) return null;

            PixelRect? seen = Outline(start, dpi);
            if (seen is not null && seen == last) return seen;
            last = seen;
        }

        return null;
    }

    /// <summary>The menu as drawn, from what is in it.</summary>
    private static PixelRect? Outline(IntPtr start, double dpi)
    {
        if (!GetWindowRect(start, out PixelRect window)) return null;

        Rect content = Rect.Empty;
        double menuRight = double.NaN, searchTop = double.NaN;

        foreach (AutomationElement child in AutomationElement.FromHandle(start).FindAll(TreeScope.Children, Condition.TrueCondition))
        {
            Rect at = child.Current.BoundingRectangle;
            if (at.IsEmpty || at.Width < 1 || at.Height < 1 || child.Current.IsOffscreen) continue;

            // Not something as big as the window itself: that is a backdrop, not the menu.
            if (at.Width >= window.Width - 1) continue;

            content.Union(at);
            string id = child.Current.AutomationId;
            if (id == "SearchBoxToggleButton") searchTop = at.Top;
            if (id == "TopLevelRoot") menuRight = at.Right;
        }

        if (content.IsEmpty) return null;

        double top = double.IsNaN(searchTop) ? content.Top : searchTop - SearchBoxInset * dpi;

        // Content past the menu's own right edge is the phone panel beside it.
        double right = content.Right > menuRight + 1 ? content.Right + CompanionInset * dpi : content.Right;

        // The menu stands on the bottom of its window, a gap above it.
        double bottom = window.Bottom - StartMenuPlacement.Gap * dpi;
        return new PixelRect((int)Math.Round(content.Left), (int)Math.Round(top), (int)Math.Round(right), (int)Math.Round(bottom));
    }

    /// <summary>Moves a window, if it is worth moving. Posted, so a sleeping process cannot hold us up.</summary>
    private static bool Shift(IntPtr window, PixelRect at, int dx, int dy)
    {
        if (Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2) return true;

        return SetWindowPos(window, IntPtr.Zero, at.Left + dx, at.Top + dy, 0, 0,
                            SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpAsync);
    }

    /// <summary>The surface a shell process draws on: the largest of its core windows.</summary>
    private static IntPtr Find(string process)
    {
        HashSet<int> ids = [];
        foreach (Process host in Process.GetProcessesByName(process))
        {
            ids.Add(host.Id);
            host.Dispose();
        }

        IntPtr best = IntPtr.Zero;
        long area = 1;
        if (ids.Count == 0) return best;

        for (IntPtr window = IntPtr.Zero;
             (window = FindWindowEx(IntPtr.Zero, window, "Windows.UI.Core.CoreWindow", null)) != IntPtr.Zero;)
        {
            GetWindowThreadProcessId(window, out int id);
            if (!ids.Contains(id) || !GetWindowRect(window, out PixelRect at)) continue;
            if ((long)at.Width * at.Height <= area) continue;

            area = (long)at.Width * at.Height;
            best = window;
        }

        return best;
    }

    private const uint SwpNoSize = 0x1, SwpNoZOrder = 0x4, SwpNoActivate = 0x10, SwpAsync = 0x4000;
    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public PixelRect Monitor; public PixelRect Work; public uint Flags; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out PixelRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
