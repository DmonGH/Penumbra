using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Umbra.Core.Color;
using Umbra.Core.Tiers;

namespace Umbra.Shell.Rendering;

/// <summary>
/// The running indicator's brush: grey for every open application, the bar accent for the one
/// whose window is in front.
/// </summary>
/// <remarks>
/// <para>
/// Width alone (<see cref="IndicatorWidthConverter"/>) was not enough: every line was the same
/// grey, and users could not tell at a glance which application they were in.
/// </para>
/// <para>
/// <b>Only between Tier 1 and Tier 2.</b> The indicator is hidden at Tier 0 and a dim grey at
/// Tier 1 (§3.1), and the accent does not change that: it is reached as the bar lights up, so it
/// is drawn only while the pointer is on the bar. The ramp is in linear light, as every other one
/// is (§3.4).
/// </para>
/// <para>
/// Takes the tier level, <c>IsActive</c> and the bar's accent as separate bindings, for the reason
/// <see cref="IndicatorWidthConverter"/> does: a binding to the slot itself never updates.
/// </para>
/// </remarks>
internal sealed class IndicatorBrushConverter : IMultiValueConverter
{
    private readonly TierBrushConverter _grey = new() { Element = BarElement.RunningIndicator };

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        double level = values.Length > 0 && values[0] is double d ? d : 0.0;
        bool active = values.Length > 1 && values[1] is true;

        if (active && level > 1.0 && values.Length > 2 && values[2] is Color accent && Shows(accent))
        {
            Rgb from = ToRgb(Grey(1.0).Color);
            Rgb colour = Srgb.Lerp(from, ToRgb(accent), Math.Min(level, 2.0) - 1.0);

            SolidColorBrush brush = new(Color.FromRgb(colour.R, colour.G, colour.B));
            brush.Freeze();
            return brush;
        }

        return Grey(level);
    }

    /// <summary>
    /// Whether the accent is at least as bright as the other applications' grey.
    /// </summary>
    /// <remarks>
    /// The accent is the user's to choose and black is a legal choice. A line darker than its
    /// neighbours would mark the focused window as the least important one, or draw nothing at
    /// all, so such an accent leaves the line grey and its width still tells it apart.
    /// </remarks>
    internal static bool Shows(Color accent) =>
        Srgb.RelativeLuminance(ToRgb(accent)) >=
        Srgb.RelativeLuminance(TierPalette.Appearance(BarElement.RunningIndicator, Tier.Engaged).Colour);

    private SolidColorBrush Grey(double level) =>
        (SolidColorBrush)_grey.Convert(level, typeof(Brush), null, CultureInfo.InvariantCulture);

    private static Rgb ToRgb(Color c) => new(c.R, c.G, c.B);

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
