using Umbra.Core.Layout;

namespace Umbra.Shell.Rendering;

/// <summary>
/// How the application row fits between Start and the tray: the spacing of its icons, and where a
/// centred row goes when the middle no longer has room for it.
/// </summary>
/// <remarks>
/// <para>
/// The row had no idea the tray was there. With enough applications open its icons were drawn over
/// the chevron, the indicators and the clock, sooner on a side bar, which is the short way round.
/// </para>
/// <para>
/// In the order things give way: a centred row moves towards Start, then the icons close up, and
/// only when they would touch do they get smaller. The drift is taken from the slot as it always
/// is (§6.2), so an icon in a narrower slot drifts less and still never leaves it (P5).
/// </para>
/// <para>Start, the tray and the clock keep their size and place. Pure, so it can be asserted without a window.</para>
/// </remarks>
/// <param name="Pitch">One icon's share of the bar's length, in DIP.</param>
/// <param name="IconScale">What the icons are drawn at, as a share of their ordinary size.</param>
/// <param name="Shift">How far a centred row and its Start sit from the middle, towards Start's end.</param>
internal readonly record struct RowFit(double Pitch, double IconScale, double Shift)
{
    /// <summary>Room kept between the last icon's slot and the tray, at 100% scaling.</summary>
    internal const double Gap = 8.0;

    /// <summary>The narrowest slot that still takes a full-size icon.</summary>
    internal const double ShrinkBelow = 32.0;

    /// <summary>No narrower than this, whatever is open and however thick the bar: past it an icon is too small to click.</summary>
    internal const double MinPitch = 16.0;

    /// <param name="bar">The bar's edge, alignment and scale.</param>
    /// <param name="count">Icons in the row, Start not counted.</param>
    /// <param name="barLength">The bar's long axis, or infinity before it has been laid out.</param>
    /// <param name="trailing">What the tray, the clock and the show desktop control take of it.</param>
    public static RowFit For(BarMetrics bar, int count, double barLength, double trailing)
    {
        double full = bar.Slot.Pitch;
        if (count <= 0 || double.IsInfinity(barLength)) return new RowFit(full, 1.0, 0.0);

        double held = trailing + Gap * bar.Scale;
        double pitch = Math.Clamp((barLength - bar.RowLeadClearance - held) / count, Math.Min(MinPitch, full), full);

        double shift = bar.Alignment == Alignment.Center
            ? Math.Max(0.0, held - (barLength - full - count * pitch) / 2.0)
            : 0.0;

        // Not past the end of the bar, when even the narrowest slots are too many.
        shift = Math.Min(shift, Math.Max(0.0, (barLength - full - count * pitch) / 2.0));

        return new RowFit(pitch, Math.Min(1.0, pitch / (ShrinkBelow * bar.Scale)), shift);
    }

    /// <summary>The icon at full size in this row.</summary>
    private double Icon(double scale) => BarWindow.ActiveIconExtent * scale * IconScale;

    /// <summary>How much of the row's ordinary drift along the bar an icon in this slot may have.</summary>
    public double DriftRatio(double scale)
    {
        SlotMetrics ordinary = new(SlotMetrics.BasePitch * scale, BarWindow.ActiveIconExtent * scale);
        return new SlotMetrics(Pitch, Icon(scale)).PeakOffset / ordinary.PeakOffset;
    }

    /// <summary>Room between the icon and its hover highlight, per side.</summary>
    public double ChipMargin(double scale) => Math.Min(
        BarWindow.HoverChipMargin * scale, Pitch / 2.0 / BarWindow.HoverPaneGrowth - Icon(scale) / 2.0);

    /// <summary>How far along the bar the highlight may move and still be in the slot.</summary>
    public double ChipReach(bool holographic, double scale) => Math.Max(0.0,
        Pitch / 2.0 - (Icon(scale) / 2.0 + ChipMargin(scale)) * (holographic ? BarWindow.HoverPaneGrowth : 1.0));

    /// <summary>Room to hold clear on the far side of a centred row, to sit it <see cref="Shift"/> off the middle.</summary>
    public double RowTrailClearance => 2.0 * Shift;

    /// <summary>
    /// The same for a centred Start: the row beside it, and the shift. Centring Start in what is left
    /// puts it at the head of the block.
    /// </summary>
    public double StartTrailClearance(BarMetrics bar, int count, double barLength) =>
        bar.Alignment == Alignment.Center
            ? Math.Min(count * Pitch + RowTrailClearance, Math.Max(0.0, barLength - bar.Slot.Pitch))
            : 0.0;
}