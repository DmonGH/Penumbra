using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Umbra.Shell.Settings;

/// <summary>
/// Lets the bar react to the pointer while a list or the colour picker is open in the settings
/// window.
/// </summary>
/// <remarks>
/// <para>
/// An open WPF dropdown captures the mouse, and the bar shares its UI thread, so nothing on the
/// bar is ever told the pointer arrived: no highlight, no preview. The icons still lit up, because
/// the tier polls the cursor instead, which is what made it look like a missing animation.
/// </para>
/// <para>
/// So the capture is given up while the pointer is on the bar and taken back when it leaves, with
/// the panel open throughout. What the capture was for, closing the panel on a press elsewhere, is
/// done by <see cref="BarPressed"/> and by watching the window lose activation.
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

    /// <summary>Whether a panel is open without the mouse, because the pointer is on the bar.</summary>
    internal static bool Yielding => _close is not null;

    /// <summary>Names the click-away popup that is open, or null once it has closed.</summary>
    public static void Track(Popup? popup) => _openPopup = popup;

    /// <summary>Called by every bar on every tick of its pointer watch.</summary>
    /// <param name="bar">Which bar is asking: only the one the pointer was on may end it.</param>
    public static void PointerOnBar(object bar, bool on)
    {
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

        if (holder is DropDown { IsDropDownOpen: true } list)
        {
            Begin(Window.GetWindow(list), list.Retake, () => list.IsDropDownOpen = false);
            list.Yield();
            return true;
        }

        // StaysOpen is the popup's own switch for holding the mouse, and safe to flip while open.
        if (_openPopup is { IsOpen: true, StaysOpen: false } popup)
        {
            Begin(popup.PlacementTarget is { } target ? Window.GetWindow(target) : null,
                  () => popup.StaysOpen = false, () => popup.IsOpen = false);
            popup.StaysOpen = true;
            return true;
        }

        return false;
    }

    private static void Begin(Window? window, Action retake, Action close)
    {
        _window = window;
        _retake = retake;
        _close = close;
        if (window is not null) window.Deactivated += OnDeactivated;
    }

    private static void End(Action? last)
    {
        if (_window is not null) _window.Deactivated -= OnDeactivated;
        _window = null;
        _bar = null;
        _retake = null;
        _close = null;
        last?.Invoke();
    }

    private static void OnDeactivated(object? sender, EventArgs e) => BarPressed();
}

/// <summary>A <see cref="ComboBox"/> whose list can stay open without holding the mouse.</summary>
/// <remarks>
/// ComboBox closes itself in a class handler the moment it loses the capture. Only a class handler
/// on a derived type runs before that one, hence the subclass.
/// </remarks>
internal sealed class DropDown : ComboBox
{
    private bool _yielded;

    static DropDown() =>
        EventManager.RegisterClassHandler(typeof(DropDown), Mouse.LostMouseCaptureEvent,
            new MouseEventHandler((sender, e) =>
            {
                if (sender is DropDown { _yielded: true, IsDropDownOpen: true } && ReferenceEquals(e.OriginalSource, sender))
                    e.Handled = true;
            }));

    /// <summary>Implicit styles match the exact type, so the ComboBox one is asked for by name.</summary>
    public DropDown() => SetResourceReference(StyleProperty, typeof(ComboBox));

    /// <summary>Lets go of the mouse with the list still open.</summary>
    internal void Yield()
    {
        _yielded = true;
        Mouse.Capture(null);
    }

    /// <summary>Takes the mouse back, unless the list has closed since.</summary>
    internal void Retake()
    {
        _yielded = false;
        if (IsDropDownOpen) Mouse.Capture(this, CaptureMode.SubTree);
    }

    protected override void OnDropDownClosed(EventArgs e)
    {
        _yielded = false;
        base.OnDropDownClosed(e);
    }
}
