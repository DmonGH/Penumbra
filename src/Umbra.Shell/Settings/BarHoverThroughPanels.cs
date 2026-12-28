using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Umbra.Shell.Settings;

/// <summary>
/// Lets the bar react to the pointer while one of Umbra's own panels is open: a menu, or a list or
/// the colour picker in the settings window.
/// </summary>
/// <remarks>
/// <para>
/// An open WPF menu or dropdown captures the mouse, and the bar shares its UI thread, so nothing on the
/// bar is ever told the pointer arrived: no highlight, no preview. The icons still lit up, because
/// the tier polls the cursor instead, which is what made it look like a missing animation.
/// </para>
/// <para>
/// So the capture is given up while the pointer is on the bar and taken back when it leaves, with
/// the panel open throughout. What the capture was for, closing the panel on a press elsewhere, is
/// done by <see cref="BarPressed"/> and by watching the window lose activation, or for a menu by
/// <see cref="Rendering.ContextMenuDismisser"/>.
/// </para>
/// <para>
/// <b>Anything else that holds the mouse over the bar is named in the log</b>, because the failure
/// is otherwise silent and looks like something else.
/// </para>
/// </remarks>
internal static class BarHoverThroughPanels
{
    // Per UI thread, as the mouse capture itself is. Umbra has one; the tests have many.
    [ThreadStatic] private static Popup? _openPopup;
    [ThreadStatic] private static object? _bar;
    [ThreadStatic] private static Window? _window;
    [ThreadStatic] private static Action? _retake;
    [ThreadStatic] private static Action? _close;
    [ThreadStatic] private static Func<bool>? _stillYielding;
    [ThreadStatic] private static Type? _lastUnknown;

    /// <summary>Whether a panel is open without the mouse, because the pointer is on the bar.</summary>
    internal static bool Yielding => _close is not null;

    /// <summary>Names the click-away popup that is open, or null once it has closed.</summary>
    public static void Track(Popup? popup) => _openPopup = popup;

    /// <summary>Called by every bar on every tick of its pointer watch.</summary>
    /// <param name="bar">Which bar is asking: only the one the pointer was on may end it.</param>
    public static void PointerOnBar(object bar, bool on)
    {
        // It can close by itself meanwhile: a choice made by keyboard, or Escape.
        if (Yielding && !_stillYielding!()) End(null);

        if (on)
        {
            if (Yielding || TryYield()) _bar = bar;
        }
        else if (Yielding && ReferenceEquals(_bar, bar))
        {
            End(_retake);
        }
    }

    /// <summary>A press on the bar closes the panel, as a press outside it always has.</summary>
    public static void BarPressed()
    {
        if (Yielding) End(_close);
    }

    private static bool TryYield()
    {
        // A held button is a drag, and whatever holds the mouse for it must keep it.
        if (Mouse.Captured is not { } holder
            || Mouse.LeftButton == MouseButtonState.Pressed
            || Mouse.RightButton == MouseButtonState.Pressed
            || Mouse.MiddleButton == MouseButtonState.Pressed) return false;

        if (holder is IHoldsTheMouse { IsUp: true } panel)
        {
            // A menu outlives its window's activation by design (the bar is never active), and has
            // its own watch for presses elsewhere.
            Begin(panel is DropDown list ? Window.GetWindow(list) : null, () => panel.IsUp && panel.Yielded, panel.Retake, panel.Close);
            panel.Yield();
            return true;
        }

        // StaysOpen is the popup's own switch for holding the mouse, and safe to flip while open.
        if (_openPopup is { IsOpen: true, StaysOpen: false } popup)
        {
            Begin(popup.PlacementTarget is { } target ? Window.GetWindow(target) : null,
                  () => popup.IsOpen && popup.StaysOpen, () => popup.StaysOpen = false, () => popup.IsOpen = false);
            popup.StaysOpen = true;
            return true;
        }

        if (_lastUnknown != holder.GetType())
        {
            _lastUnknown = holder.GetType();
            Diagnostics.BringUpLog.Write($"hover: {_lastUnknown.FullName} holds the mouse, so the bar cannot react to it");
        }

        return false;
    }

    /// <summary>Stops <paramref name="type"/> closing itself over a capture it gave up on purpose.</summary>
    internal static void KeepOpenWhileYielded(Type type) =>
        EventManager.RegisterClassHandler(type, Mouse.LostMouseCaptureEvent, new MouseEventHandler((sender, e) =>
        {
            if (sender is IHoldsTheMouse { Yielded: true, IsUp: true } && ReferenceEquals(e.OriginalSource, sender))
                e.Handled = true;
        }));

    private static void Begin(Window? window, Func<bool> stillYielding, Action retake, Action close)
    {
        _window = window;
        _stillYielding = stillYielding;
        _retake = retake;
        _close = close;
        if (window is not null) window.Deactivated += OnDeactivated;
    }

    private static void End(Action? last)
    {
        if (_window is not null) _window.Deactivated -= OnDeactivated;
        _window = null;
        _bar = null;
        _stillYielding = null;
        _retake = null;
        _close = null;
        last?.Invoke();
    }

    private static void OnDeactivated(object? sender, EventArgs e) => BarPressed();
}

/// <summary>A panel that holds the mouse while open, and can be told not to for a while.</summary>
internal interface IHoldsTheMouse
{
    /// <summary>Whether the panel is up.</summary>
    bool IsUp { get; }

    /// <summary>Whether it has let go of the mouse while staying open.</summary>
    bool Yielded { get; }

    /// <summary>Lets go of the mouse with the panel still open.</summary>
    void Yield();

    /// <summary>Takes the mouse back, unless the panel has closed since.</summary>
    void Retake();

    /// <summary>Closes the panel.</summary>
    void Close();
}

/// <summary>A <see cref="ComboBox"/> whose list can stay open without holding the mouse.</summary>
/// <remarks>
/// ComboBox closes itself in a class handler the moment it loses the capture. Only a class handler
/// on a derived type runs before that one, hence the subclass, and <see cref="BarMenu"/>'s too.
/// </remarks>
internal sealed class DropDown : ComboBox, IHoldsTheMouse
{
    static DropDown() => BarHoverThroughPanels.KeepOpenWhileYielded(typeof(DropDown));

    /// <summary>Implicit styles match the exact type, so the ComboBox one is asked for by name.</summary>
    public DropDown() => SetResourceReference(StyleProperty, typeof(ComboBox));

    public bool IsUp => IsDropDownOpen;
    public bool Yielded { get; private set; }
    public void Close() => IsDropDownOpen = false;

    public void Yield()
    {
        Yielded = true;
        Mouse.Capture(null);
    }

    public void Retake()
    {
        Yielded = false;
        if (IsUp) Mouse.Capture(this, CaptureMode.SubTree);
    }

    protected override void OnDropDownClosed(EventArgs e)
    {
        Yielded = false;
        base.OnDropDownClosed(e);
    }
}

/// <summary>
/// A <see cref="ContextMenu"/> that can stay open without holding the mouse. Every menu of
/// Umbra's is one: a plain ContextMenu leaves the bar's icons without a highlight while it is up.
/// </summary>
internal sealed class BarMenu : ContextMenu, IHoldsTheMouse
{
    static BarMenu() => BarHoverThroughPanels.KeepOpenWhileYielded(typeof(BarMenu));

    public bool IsUp => IsOpen;
    public bool Yielded { get; private set; }
    public void Close() => IsOpen = false;

    public void Yield()
    {
        Yielded = true;
        Mouse.Capture(null);
    }

    public void Retake()
    {
        Yielded = false;
        if (IsUp) Mouse.Capture(this, CaptureMode.SubTree);
    }

    /// <remarks>
    /// Ending menu mode goes by way of the capture. Closed without it, a menu stays in menu mode,
    /// and never takes the mouse again when it is next opened; the icons' menus are reused.
    /// </remarks>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.Property == IsOpenProperty && e.NewValue is false && Yielded)
        {
            Yielded = false;
            Mouse.Capture(this, CaptureMode.SubTree);
        }

        base.OnPropertyChanged(e);
    }
}
