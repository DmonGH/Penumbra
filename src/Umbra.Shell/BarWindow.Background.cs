using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Umbra.Shell.Rendering;
using Umbra.Shell.Settings;

namespace Umbra.Shell;

/// <summary>
/// What is behind the bar's content. Black unless the user asked for something else.
/// </summary>
internal partial class BarWindow
{
    private BarBackground _background = BarBackground.Black;
    private double _shade = 1.0;

    /// <summary>Applies the background and how far it is darkened. Live, and called before the first paint.</summary>
    public void ApplyBackground(UmbraSettings settings)
    {
        bool changed = settings.BarBackground != _background;
        _background = settings.BarBackground;
        _shade = ShadeFor(settings.BarBackground, settings.BarDarkness);

        if (changed) SetBackdrop();
        if (!_away.IsAway) ShadeTo(_shade, null);
    }

    /// <summary>The black drawn over the backdrop: all of it on a black bar, the chosen share otherwise.</summary>
    internal static double ShadeFor(BarBackground background, int darkness) =>
        background == BarBackground.Black ? 1.0 : Math.Clamp(darkness, 0, 100) / 100.0;

    /// <summary>Puts the chosen backdrop behind the window, once it has a handle.</summary>
    private void SetBackdrop()
    {
        if (PresentationSource.FromVisual(this) is not HwndSource source) return;

        Background = _background == BarBackground.Black ? Brushes.Black : Brushes.Transparent;
        BarBackdrop.Apply(source, _background);
    }

    /// <summary>
    /// Moves the shade, at once or over <paramref name="time"/>. Going away takes it to black with the
    /// content: a wallpaper left showing would defeat the blackout.
    /// </summary>
    private void ShadeTo(double shade, TimeSpan? time)
    {
        if (time is { } duration)
        {
            BarShade.BeginAnimation(OpacityProperty, new DoubleAnimation(shade, duration));
            return;
        }

        BarShade.BeginAnimation(OpacityProperty, null);
        BarShade.Opacity = shade;
    }
}
