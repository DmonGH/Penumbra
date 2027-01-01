using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Update;

/// <summary>
/// A picture of the old bar, held where the bar is while one version leaves and the next arrives.
/// </summary>
/// <remarks>
/// Without it the screen edge is bare for the seconds a bar takes to start. The new version takes
/// the picture while the old bar is still up, puts it over the bar, and only then says it is ready,
/// so there is no moment with neither. All in physical pixels: the picture has to land on the very
/// pixels it was taken from.
/// </remarks>
internal sealed class HandoverCurtain
{
    /// <summary>The flag that carries the bars' places, and says the taskbar is handed over still hidden.</summary>
    public const string Flag = "--take-over";

    private readonly List<Window> _windows = [];

    /// <summary>The bars' places as one argument: <c>x,y,width,height;…</c>.</summary>
    public static string Describe(IEnumerable<Int32Rect> places) => string.Join(';', places.Select(p =>
        string.Create(CultureInfo.InvariantCulture, $"{p.X},{p.Y},{p.Width},{p.Height}")));

    /// <summary>Reads <see cref="Describe"/> back. Anything that is no rectangle is left out.</summary>
    public static IReadOnlyList<Int32Rect> Parse(string text)
    {
        List<Int32Rect> places = [];
        foreach (string place in text.Split(';'))
        {
            string[] parts = place.Split(',');
            int[] n = new int[4];
            if (parts.Length != 4) continue;
            if (!parts.Select((p, i) => int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i])).All(ok => ok)) continue;
            if (n[2] > 0 && n[3] > 0) places.Add(new Int32Rect(n[0], n[1], n[2], n[3]));
        }

        return places;
    }

    /// <summary>Whether these arguments say another version is handing over.</summary>
    public static bool IsTakeOver(string[] args) => Array.IndexOf(args, Flag) >= 0;

    /// <summary>Puts the curtain up, if these arguments ask for one, and returns once it is on screen.</summary>
    public static HandoverCurtain? RaiseFrom(string[] args)
    {
        int at = Array.IndexOf(args, Flag);
        if (at < 0 || at + 1 >= args.Length) return null;

        HandoverCurtain curtain = new();
        foreach (Int32Rect place in Parse(args[at + 1]))
        {
            // Without the picture the bar is missing for a moment, which is no reason not to update.
            try { curtain.Add(place); }
            catch (Exception e) when (e is ExternalException or ArgumentException or InvalidOperationException)
            {
                BringUpLog.Write(e, "update: no curtain");
            }
        }

        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        _ = DwmFlush();
        return curtain;
    }

    private void Add(Int32Rect place)
    {
        Window window = new()
        {
            Title = "Penumbra handover",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = new Image { Source = Picture(place), Stretch = Stretch.Fill },
        };
        RenderOptions.SetBitmapScalingMode(window, BitmapScalingMode.NearestNeighbor);

        IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle) | WsExNoActivate | WsExToolWindow);
        Place(handle, place);
        window.Show();

        // Again, because moving to a screen of another scale resizes the window as it arrives.
        Place(handle, place);
        _windows.Add(window);
    }

    /// <summary>Back over the new bar, which was put on top when it was shown and is still drawing itself.</summary>
    public void KeepOnTop()
    {
        foreach (Window window in _windows)
            SetWindowPos(new WindowInteropHelper(window).Handle, HwndTopmost, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
    }

    /// <summary>Fades out over the new bar.</summary>
    public void Drop()
    {
        foreach (Window window in _windows)
        {
            DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(220));
            fade.Completed += (_, _) => window.Close();
            window.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        _windows.Clear();
    }

    private static void Place(IntPtr window, Int32Rect at) =>
        SetWindowPos(window, HwndTopmost, at.X, at.Y, at.Width, at.Height, SwpNoActivate);

    private static BitmapSource Picture(Int32Rect place)
    {
        using System.Drawing.Bitmap bitmap = new(place.Width, place.Height);
        using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(place.X, place.Y, 0, 0, bitmap.Size);

        IntPtr handle = bitmap.GetHbitmap();
        try
        {
            BitmapSource picture = Imaging.CreateBitmapSourceFromHBitmap(
                handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            picture.Freeze();
            return picture;
        }
        finally { DeleteObject(handle); }
    }

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoActivate = 0x0010;
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000, WsExToolWindow = 0x00000080;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
