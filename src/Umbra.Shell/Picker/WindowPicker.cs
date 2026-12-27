using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.WindowsTasks;
using Umbra.Core.Layout;
using Umbra.Core.Tiers;
using Umbra.Shell.Diagnostics;
using Umbra.Shell.Tasks;
using WpfRect = System.Windows.Rect;

namespace Umbra.Shell.Picker;

/// <summary>
/// The window picker: one live thumbnail per window of an application, each closeable on its own.
/// </summary>
/// <remarks>
/// <para>
/// This is what an application with several windows does on click, replacing the cycle-to-next
/// behaviour that came before it. Cycling gave no way to reach a specific window except by clicking
/// repeatedly and watching what came up, and no way to close one without first focusing it.
/// </para>
/// <para>
/// <b>It never takes focus.</b> The window carries <c>WS_EX_NOACTIVATE</c>, as the bar does, for
/// the same reason: activating would make the picker the foreground window, which would blank the
/// running indicator and lose track of which window the user was actually looking at before they
/// opened it. Clicks still arrive; only activation is refused.
/// </para>
/// <para>
/// Because it never activates, it also never gets a deactivated event to close on. It therefore
/// watches the cursor while it is open, and begins fading the moment the pointer is away from both
/// itself and the bar — the same moment the bar starts dimming, and over the same
/// <see cref="FadeOut"/>, so the two leave together. That timer runs only while the picker is up,
/// so it does not add to the permanent wake-up budget §6.6 is careful about.
/// </para>
/// </remarks>
internal sealed partial class WindowPicker : Window
{
    /// <summary>
    /// How long the picker takes to fade once the pointer has left it and the bar.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One tier step, which is what the bar's dim actually looks like.</b> The first attempt
    /// used two — the full Tier 2 to Tier 0 fall — on the reasoning that the picker should last
    /// exactly as long as the bar takes to go dark. It still read as lagging behind, and the
    /// reason is that the two steps are not equally visible: the bar loses its colour in the
    /// first, which is the moment the eye reads as "it went away", and merely gets darker in the
    /// second.
    /// </para>
    /// <para>
    /// <b>Ease-out rather than the tier's ease-in</b>, for the same reason. Matching the curve
    /// mathematically meant a preview that held at full brightness and then dropped, which is what
    /// "unnatural" was describing; leaving immediately and slowing as it goes reads as prompt.
    /// </para>
    /// <para>
    /// Still taken from <see cref="TierController.ReleaseSeconds"/> rather than written down, so
    /// retuning the tier system carries the picker with it.
    /// </para>
    /// </remarks>
    private static readonly TimeSpan FadeOut =
        TimeSpan.FromSeconds(TierController.ReleaseSeconds);

    /// <summary>How long it takes to come back if the pointer returns mid-fade.</summary>
    /// <remarks>
    /// The bar's attack, for the same reason, and quick: a picker that crawls back to full opacity
    /// reads as lag on a pointer that never really left.
    /// </remarks>
    private static readonly TimeSpan FadeIn = TimeSpan.FromSeconds(TierController.AttackSeconds);

    /// <summary>How long the preview takes to appear.</summary>
    private static readonly TimeSpan OpenTime = TimeSpan.FromMilliseconds(130);

    /// <summary>
    /// How far the preview travels while it appears, in DIP: from touching the bar to its place.
    /// </summary>
    internal const double OpenSlide = PickerPlacement.Gap;

    /// <summary>The whole window's opacity, thumbnails included. See <see cref="WindowFade"/>.</summary>
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register(
        "Shown", typeof(double), typeof(WindowPicker),
        new PropertyMetadata(1.0, (d, e) => ((WindowPicker)d)._fade?.Set((double)e.NewValue)));

    /// <summary>How much of <see cref="OpenSlide"/> is left to travel, 1 to 0.</summary>
    private static readonly DependencyProperty SlideProperty = DependencyProperty.Register(
        "Slide", typeof(double), typeof(WindowPicker),
        new PropertyMetadata(0.0, (d, _) => ((WindowPicker)d).PlaceOnScreen()));

    private const double ColumnWidth = 200.0;
    private const double ThumbnailHeight = 116.0;
    private const double HeaderHeight = 22.0;
    private const double ColumnGap = 8.0;
    private const double OuterPadding = 12.0;

    /// <summary>Beyond this the picker would be wider than most screens and stops being a picker.</summary>
    private const int MaxColumns = 8;

    /// <summary>Border plus padding the hover frame adds around each column, both sides.</summary>
    private const double FrameChrome = 8.0;

    /// <summary>How long the press is shown before the picker acts, in milliseconds.</summary>
    private const int PressHoldMilliseconds = 110;

    private readonly List<Column> _columns = [];
    private readonly TaskbarSlot _slot;
    private readonly WpfRect _barScreenDip;

    /// <summary>
    /// The icon this preview belongs to.
    /// </summary>
    /// <remarks>
    /// <b>Not the whole bar.</b> The dismissal test used to count anywhere on the bar as still
    /// inside, so sliding off the icon and along the row left the preview up showing an
    /// application the pointer had left — reported exactly that way. A preview belongs to one
    /// icon, and leaving that icon is leaving it.
    /// </remarks>
    private readonly WpfRect _anchorScreenDip;
    private readonly double _dpiScale;
    private readonly WpfRect _workDip;
    private readonly BarEdge _edge;
    private readonly DispatcherTimer _watch;

    private DateTime _awaySince = DateTime.MaxValue;
    private IntPtr _handle;

    // Where the pointer has been lately, sampled by the watch, so a trip across the neighbouring
    // icons towards a thumbnail is not read as leaving. See ApproachTracker.
    private readonly ApproachTracker _approach = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    /// <param name="slot">The application whose windows are shown.</param>
    /// <param name="anchorScreenDip">Its icon: physical pixels over <paramref name="dpiScale"/>.</param>
    /// <param name="barScreenDip">The bar, in the same units.</param>
    /// <param name="workDip">The work area of the bar's own monitor, in the same units.</param>
    /// <param name="edge">The edge the bar is on.</param>
    /// <param name="dpiScale">The scale of the bar's monitor, which the picker opens on.</param>
    /// <param name="animate">
    /// Whether it fades and slides in. Not when it replaces another application's preview: moving
    /// along the row would then blink the panel at every icon.
    /// </param>
    public WindowPicker(TaskbarSlot slot, WpfRect anchorScreenDip, WpfRect barScreenDip,
                        WpfRect workDip, BarEdge edge, double dpiScale, bool animate)
    {
        _animate = animate && SystemParameters.ClientAreaAnimation;
        _slot = slot;
        _barScreenDip = barScreenDip;
        _anchorScreenDip = anchorScreenDip;
        _dpiScale = dpiScale <= 0 ? 1.0 : dpiScale;
        _workDip = workDip;
        _edge = edge;

        InitializeComponent();
        Build();

        // An estimate, so the window is created near where it belongs. PlaceOnScreen decides.
        Point at = Corner();
        Left = at.X;
        Top = at.Y;
        SourceInitialized += (_, _) =>
        {
            // Before the window is shown, so it never appears for a frame at full strength.
            if (_animate)
            {
                SetValue(ShownProperty, 0.0);
                SetValue(SlideProperty, 1.0);
            }

            if (PresentationSource.FromVisual(this) is HwndSource source)
                _fade = new WindowFade(source, (double)GetValue(ShownProperty));

            PlaceOnScreen();
        };

        _watch = new DispatcherTimer(DispatcherPriority.Background)
        {
            // 30 Hz rather than 10. At 100 ms the picker could sit lit for a tenth of a second
            // after the bar had begun to dim, which is visible against the fade. It runs
            // only while the picker is up, so it still costs nothing in steady state (§6.6).
            Interval = TimeSpan.FromMilliseconds(32),
        };
        _watch.Tick += OnWatchTick;

        Loaded += OnLoaded;
    }

    /// <summary>Raised when a window is chosen, so the bar can drop its reference.</summary>
    public event Action? Dismissed;

    /// <summary>The application this picker belongs to, so a second click on it can toggle.</summary>
    public string SlotKey => _slot.Key;

    /// <summary>
    /// Whether the pointer is on the picker, by the same reckoning the dismissal watch uses.
    /// </summary>
    /// <remarks>
    /// Shared with the tier system, which needs it for a different reason: reaching for a
    /// thumbnail takes the pointer off the bar, and without this the icons underneath grey out
    /// while the user is looking at them. Deliberately the same margin as the dismissal test, so
    /// the picker cannot be lit and dismissing at the same time.
    /// </remarks>
    public bool PointerIsInside()
    {
        if (!GetCursorPos(out NativePoint native)) return false;

        Point cursor = new(native.X / _dpiScale, native.Y / _dpiScale);

        return Inflate(Bounds, 12).Contains(cursor);
    }

    /// <summary>
    /// Whether the pointer is on its way into the picker — inside the safe triangle from where it
    /// was a moment ago to the picker's far edges, and getting closer.
    /// </summary>
    /// <remarks>
    /// Asked by the bar when the pointer crosses another icon with this picker up: while this is
    /// true the crossing is the diagonal shortcut to a thumbnail, not a request for that icon's
    /// preview. See <see cref="ApproachTracker"/>.
    /// </remarks>
    public bool PointerIsApproaching()
    {
        if (!GetCursorPos(out NativePoint native)) return false;

        Point cursor = new(native.X / _dpiScale, native.Y / _dpiScale);
        TimeSpan now = _clock.Elapsed;

        bool approaching = _approach.IsApproaching(Bounds, cursor, now);
        _approach.Add(cursor, now);

        return approaching;
    }

    /// <summary>Builds one column per window: a header strip, then a box for the thumbnail.</summary>
    /// <remarks>
    /// The header is above the thumbnail rather than over it because DWM composites the thumbnail
    /// on top of everything this window draws — a close button inside that rectangle would be
    /// invisible while remaining perfectly clickable, which is the worst of both.
    /// </remarks>
    private void Build()
    {
        Columns.Children.Clear();
        _columns.Clear();

        foreach (ApplicationWindow window in _slot.Windows.Take(MaxColumns))
        {
            var host = new Border
            {
                Width = ColumnWidth,
                Height = ThumbnailHeight,
                Background = Brushes.Black,
                Cursor = Cursors.Hand,
            };

            // The hover frame sits in the padding around the thumbnail, which is the only part of
            // the column DWM does not draw over. A background fill would be almost entirely hidden
            // behind the composited picture, so the feedback is a border and a brighter title.
            var frame = new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Transparent,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3),
                Background = Brushes.Transparent,
            };

            // The fallback for a minimised window, which DWM has no live surface for. Replaced by
            // the thumbnail when there is one.
            host.Child = new Image
            {
                Source = _slot.Icon,
                Width = 32,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.55,
            };

            var title = new TextBlock
            {
                Text = window.Title ?? _slot.Title,
                Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 4, 0),
            };

            var close = new Button
            {
                Content = "✕",
                Style = (Style)FindResource("PickerCloseButton"),
                ToolTip = "Close this window",
            };

            var header = new Grid { Height = HeaderHeight };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(title, 0);
            Grid.SetColumn(close, 1);
            header.Children.Add(title);
            header.Children.Add(close);

            var inner = new StackPanel();
            inner.Children.Add(header);
            inner.Children.Add(host);
            frame.Child = inner;

            var column = new StackPanel { Width = ColumnWidth + FrameChrome };
            column.Children.Add(frame);

            var entry = new Column(window, host, column) { Frame = frame, Title = title };

            frame.MouseEnter += (_, _) => SetHover(entry, true);
            frame.MouseLeave += (_, _) => { SetHover(entry, false); SetPressed(entry, false); };

            host.MouseLeftButtonDown += (_, e) => { e.Handled = true; SetPressed(entry, true); };
            host.MouseLeftButtonUp += (_, e) => { e.Handled = true; Choose(entry); };
            close.Click += (_, e) => { e.Handled = true; CloseWindow(entry); };

            _columns.Add(entry);
            Columns.Children.Add(column);
        }

        Relayout();
        Height = OuterPadding * 2 + HeaderHeight + ThumbnailHeight + FrameChrome + 2;
    }

    /// <summary>
    /// Resizes the window to its current column count and re-places the surviving thumbnails.
    /// </summary>
    /// <remarks>
    /// The gap belongs <i>between</i> columns, never after the last one — a trailing margin makes
    /// the panel one gap wider than the width computed here and crops the final column against the
    /// window edge. Because columns are also removed at runtime, the margins have to be reassigned
    /// every time rather than decided once while building.
    /// </remarks>
    private void Relayout()
    {
        for (int i = 0; i < _columns.Count; i++)
        {
            bool last = i == _columns.Count - 1;
            _columns[i].Panel.Margin = new Thickness(0, 0, last ? 0 : ColumnGap, 0);
        }

        int count = _columns.Count;
        Width = OuterPadding * 2 + count * (ColumnWidth + FrameChrome)
              + Math.Max(0, count - 1) * ColumnGap + 2;

        // Layout has to settle before a thumbnail can be placed against its new position, so this
        // waits a beat rather than measuring the arrangement it is in the middle of replacing.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            foreach (Column column in _columns)
                if (column.Thumbnail is { } thumbnail) Place(column, thumbnail);
        });
    }

    /// <summary>Where the picker belongs, in the bar's units.</summary>
    private Point Corner() =>
        PickerPlacement.Beside(_edge, _anchorScreenDip, _barScreenDip, new Size(Width, Height), _workDip);

    /// <summary>
    /// Puts the window where it belongs, in physical pixels.
    /// </summary>
    /// <remarks>
    /// <b>Not through <c>Left</c> and <c>Top</c>.</b> WPF converts those by the scale the window
    /// has at the time, and until it has been moved that can be the primary monitor's. On a second
    /// monitor at another scale the same numbers then name a different place. Physical pixels name
    /// one place.
    /// </remarks>
    private void PlaceOnScreen()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        Point at = PickerPlacement.TowardsBar(_edge, Corner(), OpenSlide * (double)GetValue(SlideProperty));
        SetWindowPos(handle, IntPtr.Zero,
                     (int)Math.Round(at.X * _dpiScale), (int)Math.Round(at.Y * _dpiScale), 0, 0,
                     SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>
    /// The window as it is on screen, in the units the cursor is compared in: physical pixels over
    /// the bar's scale. <c>Left</c> and <c>Top</c> are not those units on a second monitor at
    /// another scale; see <see cref="PlaceOnScreen"/>.
    /// </summary>
    private WpfRect Bounds
    {
        get
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out NativeRect r))
                return new WpfRect(Corner(), new Size(Width, Height));

            return new WpfRect(
                r.Left / _dpiScale, r.Top / _dpiScale,
                Math.Max(0, r.Right - r.Left) / _dpiScale, Math.Max(0, r.Bottom - r.Top) / _dpiScale);
        }
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;

        // Again now it is shown: a window that crossed to a monitor at another scale on the way
        // has been resized by the change of scale, which moves it.
        PlaceOnScreen();

        BringUpLog.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"picker window: {Bounds.Left:F1},{Bounds.Top:F1} {Bounds.Width:F0}x{Bounds.Height:F0} DIP | " +
            $"work area {_workDip} | " +
            $"{_columns.Count} columns | dpi {_dpiScale:F2}"));

        // Never take focus, and never appear in Alt+Tab. Same reasoning as the bar's own styles.
        int styles = GetWindowLong(_handle, GwlExStyle);
        SetWindowLong(_handle, GwlExStyle, styles | WsExNoActivate | WsExToolWindow);

        // Deferred to after the layout pass. TransformToAncestor and ActualWidth are both read
        // when placing a thumbnail, and at Loaded the arrange pass has not necessarily produced
        // final values -- which would put every thumbnail at the origin, overlapping, at the wrong
        // size. It would look like a DWM problem and be a timing one.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            RegisterThumbnails();
            _watch.Start();

            // Only now, with the live pictures in place: started any earlier, the first frames
            // show the placeholder icons and then switch.
            Appear();
        });
    }

    /// <summary>Fades and slides the preview in, from the bar to its place.</summary>
    private void Appear()
    {
        if (!_animate) return;

        // The pointer may already have left, in which case the fade out owns the opacity.
        if (!_fading) Fade(1.0, OpenTime);

        BeginAnimation(SlideProperty, new DoubleAnimation(0.0, OpenTime)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>Animates the whole window's opacity from wherever it is.</summary>
    private void Fade(double to, TimeSpan time, Action? then = null)
    {
        DoubleAnimation fade = new()
        {
            To = to,
            Duration = time,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };

        if (then is not null) fade.Completed += (_, _) => then();

        BeginAnimation(ShownProperty, fade);
    }

    private readonly bool _animate;
    private WindowFade? _fade;

    /// <summary>
    /// Registers each thumbnail and places it in its host's rectangle, converted to physical pixels.
    /// </summary>
    private void RegisterThumbnails()
    {
        foreach (Column column in _columns)
        {
            column.Thumbnail?.Dispose();
            column.Thumbnail = null;

            // Minimised windows are registered too. DWM usually still holds the last composed
            // frame for one, so it previews its actual contents rather than its icon -- which is
            // what the Windows taskbar shows and what makes a preview worth having. Skipping them
            // on IsMinimized meant every minimised window previewed as a grey app icon.
            DwmThumbnail? thumbnail = DwmThumbnail.Register(_handle, column.Window.Handle);
            if (thumbnail is null || !thumbnail.HasContent)
            {
                thumbnail?.Dispose();
                continue;
            }

            column.Thumbnail = thumbnail;
            Place(column, thumbnail);

            BringUpLog.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"  thumbnail: source {thumbnail.SourceSize.Width}x{thumbnail.SourceSize.Height} px " +
                $"| '{column.Window.Title}'"));
        }
    }

    private void Place(Column column, DwmThumbnail thumbnail)
    {
        // Where the host box sits inside this window, in DIP.
        GeneralTransform transform = column.Host.TransformToAncestor(this);
        Point origin = transform.Transform(new Point(0, 0));

        (double x, double y, double w, double h) =
            thumbnail.Fit(column.Host.ActualWidth, column.Host.ActualHeight);

        // DWM wants physical pixels relative to the client area (DwmThumbnail, constraint 2).
        int left = (int)Math.Round((origin.X + x) * _dpiScale);
        int top = (int)Math.Round((origin.Y + y) * _dpiScale);
        int right = left + (int)Math.Round(w * _dpiScale);
        int bottom = top + (int)Math.Round(h * _dpiScale);

        thumbnail.Place(left, top, right, bottom);

        // The placeholder icon would show through wherever the thumbnail does not reach.
        if (column.Host.Child is Image image) image.Visibility = Visibility.Collapsed;
    }

    /// <summary>Lights the frame and title of the column under the pointer.</summary>
    private static void SetHover(Column column, bool hovered)
    {
        if (column.Frame is { } frame)
        {
            frame.BorderBrush = hovered
                ? new SolidColorBrush(Color.FromRgb(0x4D, 0x4D, 0x4D))
                : Brushes.Transparent;
        }

        if (column.Title is { } title)
        {
            title.Foreground = new SolidColorBrush(hovered
                ? Color.FromRgb(0xB3, 0xB3, 0xB3)
                : Color.FromRgb(0x66, 0x66, 0x66));
        }
    }

    /// <summary>
    /// Press feedback: the thumbnail dips in opacity while the button is held.
    /// </summary>
    /// <remarks>
    /// Scaling the element would do nothing — DWM draws the thumbnail into a rectangle of its own,
    /// over our content, so a <c>RenderTransform</c> moves an invisible box. Opacity is a property
    /// DWM understands, so that is what the press animates.
    /// </remarks>
    private static void SetPressed(Column column, bool pressed)
    {
        column.Thumbnail?.SetOpacity(pressed ? (byte)150 : (byte)255);

        if (column.Frame is { } frame)
        {
            frame.BorderBrush = new SolidColorBrush(pressed
                ? Color.FromRgb(0x80, 0x80, 0x80)
                : Color.FromRgb(0x4D, 0x4D, 0x4D));
        }
    }

    /// <summary>
    /// Activates the chosen window, after letting the press register visually.
    /// </summary>
    /// <remarks>
    /// The picker would otherwise vanish on the same frame as the click, so the feedback would
    /// never be seen. <see cref="PressHoldMilliseconds"/> is short enough to read as immediate and
    /// long enough to be a response rather than a flicker.
    /// </remarks>
    private void Choose(Column column)
    {
        SetPressed(column, true);

        DispatcherTimer settle = new(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(PressHoldMilliseconds),
        };

        settle.Tick += (_, _) =>
        {
            settle.Stop();
            column.Window.BringToFront();

            // Past the foreground lock, for the same reason the row's own click path needs it:
            // the picker never activates either, so ManagedShell's SetForegroundWindow is refused
            // whenever anything else owns the foreground and the chosen window stays behind it.
            if (column.Window.Handle != IntPtr.Zero)
                Shell.WindowOrder.ForceForeground(column.Window.Handle);

            Dismiss();
        };

        settle.Start();
    }

    private void CloseWindow(Column column)
    {
        // Through WindowSafety rather than ApplicationWindow.Close, so a shell window in an
        // explorer.exe group is refused rather than closed. See WindowSafety's remarks.
        if (!Umbra.Shell.Tasks.WindowSafety.TryClose(column.Window)) return;

        column.Thumbnail?.Dispose();
        column.Thumbnail = null;
        Columns.Children.Remove(column.Panel);
        _columns.Remove(column);

        // One window left is not a picker any more — the bar handles that case directly.
        if (_columns.Count <= 1)
        {
            Dismiss();
            return;
        }

        Relayout();
    }

    /// <summary>Closes once the pointer has been away from both the picker and the bar long enough.</summary>
    private void OnWatchTick(object? sender, EventArgs e)
    {
        // A window can be closed from anywhere -- its own close button, a keyboard shortcut, a
        // crash -- and its thumbnail would sit there showing the last frame DWM had. Prune first,
        // so the picker never offers a window that is not there.
        if (PruneClosedWindows()) return;

        if (!GetCursorPos(out NativePoint native))
        {
            BringUpLog.Write("picker watch: GetCursorPos failed");
            return;
        }

        var cursor = new Point(native.X / _dpiScale, native.Y / _dpiScale);
        WpfRect self = Bounds;

        // A margin around each, so a pointer skimming an edge on the way in does not dismiss the
        // picker and the short trip from the icon up to it is not a dismissal either. The icon's
        // own rectangle, not the bar's: the rest of the row belongs to other applications, and
        // what is under the pointer there is their preview or none.
        // And while the pointer is on its way here — the diagonal trip from the icon to a thumbnail
        // off to one side crosses the gap between the two rectangles, and starting to fade the
        // panel the user is reaching for reads as it closing on them.
        TimeSpan now = _clock.Elapsed;
        bool approaching = _approach.IsApproaching(self, cursor, now);
        _approach.Add(cursor, now);

        bool inside = Inflate(self, 12).Contains(cursor)
                      || Inflate(_anchorScreenDip, 12).Contains(cursor)
                      || approaching;

        if (inside)
        {
            CancelFade();
            _awaySince = DateTime.MaxValue;
            return;
        }

        // The moment the pointer is away from both, not after a wait: the bar starts dimming on
        // the same condition, and anything held back here is the preview outliving it.
        if (_awaySince != DateTime.MaxValue) return;

        _awaySince = DateTime.UtcNow;
        BeginFade();
    }

    /// <summary>Drops columns whose window has gone. Returns true when the picker closed.</summary>
    private bool PruneClosedWindows()
    {
        Column[] dead = [.. _columns.Where(c => !IsWindow(c.Window.Handle))];
        if (dead.Length == 0) return false;

        foreach (Column column in dead)
        {
            column.Thumbnail?.Dispose();
            column.Thumbnail = null;
            Columns.Children.Remove(column.Panel);
            _columns.Remove(column);
        }

        if (_columns.Count <= 1)
        {
            Dismiss();
            return true;
        }

        Relayout();
        return false;
    }

    private static WpfRect Inflate(WpfRect rect, double by) =>
        new(rect.Left - by, rect.Top - by, rect.Width + by * 2, rect.Height + by * 2);

    /// <summary>Closes the picker, releasing every thumbnail.</summary>
    /// <summary>
    /// Fades the picker out and closes it when it has gone.
    /// </summary>
    /// <remarks>
    /// <para>
    /// See <see cref="FadeOut"/> for why this is not <see cref="TierEasing.Release"/>'s own
    /// ease-in: matching the curve exactly produced a preview that hung at full brightness before
    /// dropping.
    /// </para>
    /// <para>
    /// <b>Closed from the animation's completion rather than from a second timer.</b> One clock
    /// owns the disappearance, so there is no arrangement where the window is disposed while still
    /// visible, or lingers invisibly holding its DWM thumbnail registrations.
    /// </para>
    /// </remarks>
    private void BeginFade()
    {
        if (_fading) return;

        _fading = true;

        Fade(0.0, FadeOut, then: () =>
        {
            if (_fading) Dismiss();
        });
    }

    /// <summary>Brings it back if the pointer returned before it had gone.</summary>
    /// <remarks>
    /// A second animation rather than an assignment: a running animation holds
    /// the property, so setting it directly while one is in flight does nothing visible. Handing
    /// the fade a new target is what stops it, and the flag is what stops its <c>Completed</c>
    /// handler closing a picker that is on its way back.
    /// </remarks>
    private void CancelFade()
    {
        if (!_fading) return;

        _fading = false;

        Fade(1.0, FadeIn);
    }

    private bool _fading;

    public void Dismiss([System.Runtime.CompilerServices.CallerMemberName] string caller = "")
    {
        // Once only. A fade that began before the bar replaced this picker still completes after
        // it has closed, and a second Dismiss raised Dismissed again — which the bar took as its
        // *current* picker going away, forgot the live one, and opened another beside it. Seen
        // as two previews on screen at once.
        if (_dismissed) return;
        _dismissed = true;
        _fading = false;

        BringUpLog.Write($"picker dismiss: {_slot.Key} | by {caller}");
        _watch.Stop();
        _watch.Tick -= OnWatchTick;

        foreach (Column column in _columns)
        {
            column.Thumbnail?.Dispose();
            column.Thumbnail = null;
        }

        Dismissed?.Invoke();

        try
        {
            Close();
        }
        catch (InvalidOperationException ex)
        {
            BringUpLog.Write(ex, "window picker close failed");
        }
    }

    private bool _dismissed;

    protected override void OnClosed(EventArgs e)
    {

        // Belt and braces: an unregistered thumbnail outlives the window and leaks a DWM handle.
        foreach (Column column in _columns) column.Thumbnail?.Dispose();
        _columns.Clear();

        base.OnClosed(e);
    }

    private sealed class Column(ApplicationWindow window, Border host, StackPanel panel)
    {
        public ApplicationWindow Window { get; } = window;
        public Border Host { get; } = host;
        public StackPanel Panel { get; } = panel;
        public DwmThumbnail? Thumbnail { get; set; }

        /// <summary>The hover frame around this column.</summary>
        public Border? Frame { get; init; }

        /// <summary>The title, brightened on hover.</summary>
        public TextBlock? Title { get; init; }
    }

    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
