using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Umbra.Core.Color;
using Umbra.Core.Layout;
using Umbra.Shell.Diagnostics;
using Umbra.Shell.Rendering.Themes;
using Rect = System.Windows.Rect;

namespace Umbra.Shell.Update;

/// <summary>
/// The update notice beside the bar: there is a new version, how far it has got, and how it ended.
/// </summary>
/// <remarks>
/// <para>
/// One window through all of it, following <see cref="UpdateService"/>, so pressing "Update now"
/// turns the notice into its own progress instead of opening something else.
/// </para>
/// <para>
/// It never takes the keyboard (<c>WS_EX_NOACTIVATE</c>, as the bar and <c>SettingsHint</c>), goes
/// away by itself unless something is under way or the pointer is on it, and steps aside for a
/// fullscreen application.
/// </para>
/// </remarks>
internal sealed partial class UpdateCard : Window
{
    /// <summary>How long an unanswered notice stays.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(20);

    /// <summary>How long the word that it worked stays.</summary>
    public static readonly TimeSpan DoneLifetime = TimeSpan.FromSeconds(8);

    /// <summary>Space to the bar and to the end of the screen, in DIP.</summary>
    public const double Gap = 12.0;

    private readonly UpdateService _updates;
    private readonly bool _done;
    private readonly DispatcherTimer _timer = new();

    private BarEdge _edge;
    private bool _leaving;
    private UpdateStage? _shown;
    private Action? _main;
    private Action? _other;

    /// <param name="updates">What to follow.</param>
    /// <param name="done">True to say that the version running is the new one.</param>
    public UpdateCard(UpdateService updates, bool done = false)
    {
        _updates = updates;
        _done = done;

        ThemeResources.EnsureFor(this);
        InitializeComponent();

        MainButton.Click += (_, _) => _main?.Invoke();
        OtherButton.Click += (_, _) => _other?.Invoke();
        NotesLinkText.Click += (_, _) => OpenNotes();

        _timer.Tick += (_, _) => { if (!IsMouseOver) Leave(); };
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => { if (_timer.Interval > TimeSpan.Zero) _timer.Start(); };

        SourceInitialized += (_, _) =>
        {
            IntPtr window = new WindowInteropHelper(this).Handle;
            SetWindowLong(window, GwlExStyle, GetWindowLong(window, GwlExStyle) | WsExNoActivate | WsExToolWindow);
        };

        updates.Changed += Refresh;
        Closed += (_, _) =>
        {
            updates.Changed -= Refresh;
            _timer.Stop();
            Ring.Spin(false);
        };
    }

    /// <summary>Shows the card at the tray's end of the bar.</summary>
    /// <param name="bar">The bar, in DIP on its screen.</param>
    /// <param name="edge">The edge it is on.</param>
    /// <param name="trayAtStart">True on a side bar whose tray is at the top.</param>
    public void ShowBeside(Rect bar, BarEdge edge, bool trayAtStart)
    {
        _edge = edge;
        Panel.VerticalAlignment = edge == BarEdge.Top || (edge is BarEdge.Left or BarEdge.Right && trayAtStart)
            ? VerticalAlignment.Top
            : VerticalAlignment.Bottom;

        Refresh();
        Point corner = Placement(bar, edge, trayAtStart, new Size(Width - 2 * Gap, Height - 2 * Gap));
        (Left, Top) = (corner.X - Gap, corner.Y - Gap); // The panel's margin, which is Gap too.

        Show();
        Arrive();
    }

    /// <summary>
    /// The card's top-left corner: off the bar's inner side, at the end the clock and tray are at,
    /// which is where Windows' own notifications are looked for.
    /// </summary>
    internal static Point Placement(Rect bar, BarEdge edge, bool trayAtStart, Size card)
    {
        double along = trayAtStart ? bar.Top + Gap : bar.Bottom - Gap - card.Height;
        return edge switch
        {
            BarEdge.Top => new Point(bar.Right - Gap - card.Width, bar.Bottom + Gap),
            BarEdge.Left => new Point(bar.Right + Gap, along),
            BarEdge.Right => new Point(bar.Left - Gap - card.Width, along),
            _ => new Point(bar.Right - Gap - card.Width, bar.Top - Gap - card.Height),
        };
    }

    /// <summary>Goes at once, without the fade: something fullscreen has come up under it.</summary>
    public void StepAside() => Close();

    private void Refresh()
    {
        if (_leaving) return;

        UpdateStage stage = _updates.Stage;
        bool fresh = _shown != stage;
        _shown = stage;

        if (_done)
        {
            if (fresh) ShowDone();
            return;
        }

        switch (stage)
        {
            case UpdateStage.Downloading:
                if (fresh)
                {
                    Say($"Downloading Penumbra {_updates.Release?.Version}", string.Empty, null, null, "Cancel", _updates.Cancel);
                    Stay(null);
                    Ring.BeginAnimation(EclipseRing.ProgressProperty, null);
                    Ring.Progress = 0;
                }

                Body.Text = Amount(_updates.Progress, _updates.Release?.Size ?? 0);
                if (_updates.Progress > 0) Ring.Glide(_updates.Progress, 250);
                break;

            case UpdateStage.Starting when fresh:
                Say($"Starting Penumbra {_updates.Release?.Version}", "The bar is about to restart.", null, null, null, null);
                Stay(null);
                Ring.Glide(0.28, 300);
                Ring.Spin(true);
                break;

            case UpdateStage.Failed when fresh:
                Say("Penumbra wasn't updated", _updates.Problem, "Try again", () => _ = _updates.RetryAsync(), "Close", Leave);
                Stay(Lifetime);
                Ring.Spin(false);
                Ring.SetResourceReference(EclipseRing.LitProperty, ThemeResources.Warning);
                Ring.Mark = RingMark.Alert;
                Ring.Glide(1, 300);
                break;

            case UpdateStage.Available when fresh:
                ShowAvailable();
                break;

            case UpdateStage.UpToDate or UpdateStage.Unreachable when fresh:
                Leave();
                break;
        }
    }

    private void ShowAvailable()
    {
        string heading = $"Penumbra {_updates.Release?.Version} is out";
        if (_updates.CanInstall)
        {
            Say(heading, $"You have {_updates.Current}. Updating takes a moment and keeps all your settings.",
                "Update now", () => _ = _updates.InstallAsync(), "Later", Leave);
        }
        else
        {
            Say(heading, $"You have {_updates.Current}. This copy can't update itself, so get it from the download page.",
                "Open the page", () => { OpenNotes(); Leave(); }, "Later", Leave);
            NotesLink.Visibility = Visibility.Collapsed;
        }

        Stay(Lifetime);
        Ring.Spin(false);
        Ring.SetResourceReference(EclipseRing.LitProperty, ThemeResources.Accent);
        Ring.Mark = RingMark.None;
        Ring.Progress = 0;
        Ring.Glide(1, 900);
    }

    private void ShowDone()
    {
        Say("Penumbra is up to date", $"You're now on {_updates.Current}.", null, null, null, null);
        NotesLink.Visibility = Visibility.Visible;
        Actions.Visibility = Visibility.Visible;
        Stay(DoneLifetime);
        Ring.Progress = 0;
        Ring.Mark = RingMark.Check;
        Ring.Glide(1, 700);
    }

    private void Say(string heading, string body, string? main, Action? onMain, string? other, Action? onOther)
    {
        Heading.Text = heading;
        Body.Text = body;

        (_main, _other) = (onMain, onOther);
        MainButton.Content = main;
        MainButton.Visibility = main is null ? Visibility.Collapsed : Visibility.Visible;
        MainButton.Foreground = TextOn((MainButton.Background as SolidColorBrush)?.Color ?? Colors.White);
        OtherButton.Content = other;
        OtherButton.Visibility = other is null ? Visibility.Collapsed : Visibility.Visible;
        NotesLink.Visibility = main is not null && _updates.Stage == UpdateStage.Available ? Visibility.Visible : Visibility.Collapsed;
        Actions.Visibility = main is null && other is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Black or white, whichever can be read on an accent the user may have picked themselves.</summary>
    internal static Brush TextOn(Color background) =>
        Srgb.RelativeLuminance(new Rgb(background.R, background.G, background.B)) > 0.18 ? Brushes.Black : Brushes.White;

    internal static string Amount(double progress, long size) => string.Create(
        CultureInfo.CurrentCulture, $"{progress * size / 1048576:0} of {size / 1048576.0:0} MB");

    private void OpenNotes() => OpenPage(_done
        ? $"{ReleaseFeed.Repository}/releases/tag/v{_updates.Current}"
        : _updates.Release?.PageUrl ?? $"{ReleaseFeed.Repository}/releases");

    /// <summary>Opens a page of ours in the user's browser.</summary>
    public static void OpenPage(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            BringUpLog.Write(e, $"update: could not open {url}");
        }
    }

    private void Stay(TimeSpan? lifetime)
    {
        _timer.Stop();
        _timer.Interval = lifetime ?? TimeSpan.Zero;
        if (lifetime is not null && !IsMouseOver) _timer.Start();
    }

    private void Arrive()
    {
        if (!SystemParameters.ClientAreaAnimation) return;

        // Out of the bar, a short way.
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        (DependencyProperty axis, double from) = _edge switch
        {
            BarEdge.Top => (TranslateTransform.YProperty, -Gap),
            BarEdge.Left => (TranslateTransform.XProperty, -Gap),
            BarEdge.Right => (TranslateTransform.XProperty, Gap),
            _ => (TranslateTransform.YProperty, Gap),
        };
        Slide.BeginAnimation(axis, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        Panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    /// <summary>Fades out and closes.</summary>
    public void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        _timer.Stop();

        if (!SystemParameters.ClientAreaAnimation || !IsVisible)
        {
            Close();
            return;
        }

        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) => Close();
        Panel.BeginAnimation(OpacityProperty, fade);
    }

    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
