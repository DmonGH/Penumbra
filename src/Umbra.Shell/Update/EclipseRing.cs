using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Umbra.Shell.Update;

/// <summary>What is drawn inside the ring.</summary>
internal enum RingMark
{
    None,
    Check,
    Alert,
}

/// <summary>
/// Umbra's mark, an eclipse, whose ring is also the progress ring of an update.
/// </summary>
/// <remarks>
/// The proportions are the logo's (<c>Assets/logo.svg</c>): a black disc with its ring on the rim,
/// stroked a little heavier than 7% of the radius because that is under two pixels at this size.
/// </remarks>
internal sealed class EclipseRing : FrameworkElement
{
    private const double Stroke = 2.5;

    /// <summary>How much of the ring is lit, from the top, clockwise.</summary>
    public static readonly DependencyProperty ProgressProperty = Register(nameof(Progress), 1.0);

    /// <summary>Where the lit part begins, in turns.</summary>
    public static readonly DependencyProperty TurnProperty = Register(nameof(Turn), 0.0);

    public static readonly DependencyProperty LitProperty = Register<Brush?>(nameof(Lit), null);
    public static readonly DependencyProperty TrackProperty = Register<Brush?>(nameof(Track), null);
    public static readonly DependencyProperty MarkProperty = Register(nameof(Mark), RingMark.None);

    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public double Turn { get => (double)GetValue(TurnProperty); set => SetValue(TurnProperty, value); }
    public Brush? Lit { get => (Brush?)GetValue(LitProperty); set => SetValue(LitProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public RingMark Mark { get => (RingMark)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

    /// <summary>Moves the lit part to <paramref name="to"/> without a jump.</summary>
    public void Glide(double to, double milliseconds)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(ProgressProperty, null);
            Progress = to;
            return;
        }

        BeginAnimation(ProgressProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>Goes round while there is nothing to measure.</summary>
    public void Spin(bool on) => BeginAnimation(TurnProperty, on && SystemParameters.ClientAreaAnimation
        ? new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever }
        : null);

    protected override void OnRender(DrawingContext drawing)
    {
        double radius = (Math.Min(ActualWidth, ActualHeight) - Stroke) / 2;
        if (radius <= 0) return;

        Point centre = new(ActualWidth / 2, ActualHeight / 2);
        drawing.DrawEllipse(Brushes.Black, new Pen(Track, Stroke), centre, radius, radius);

        Pen lit = new(Lit, Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        double progress = Math.Clamp(Progress, 0, 1);

        if (progress >= 0.999) drawing.DrawEllipse(null, lit, centre, radius, radius);
        else if (progress > 0.001) drawing.DrawGeometry(null, lit, Arc(centre, radius, Turn, progress));

        if (Mark == RingMark.Check)
        {
            drawing.DrawGeometry(null, lit, Lines(centre, radius, (-0.36, 0.04), (-0.08, 0.31), (0.40, -0.26)));
        }
        else if (Mark == RingMark.Alert)
        {
            drawing.DrawGeometry(null, lit, Lines(centre, radius, (0, -0.42), (0, 0.10)));
            drawing.DrawEllipse(Lit, null, new Point(centre.X, centre.Y + radius * 0.42), Stroke * 0.62, Stroke * 0.62);
        }
    }

    private static StreamGeometry Arc(Point centre, double radius, double turn, double length)
    {
        Point At(double turns)
        {
            double angle = (turns - 0.25) * 2 * Math.PI;
            return new Point(centre.X + radius * Math.Cos(angle), centre.Y + radius * Math.Sin(angle));
        }

        StreamGeometry arc = new();
        using (StreamGeometryContext path = arc.Open())
        {
            path.BeginFigure(At(turn), isFilled: false, isClosed: false);
            path.ArcTo(At(turn + length), new Size(radius, radius), 0, length > 0.5, SweepDirection.Clockwise, true, false);
        }

        arc.Freeze();
        return arc;
    }

    private static StreamGeometry Lines(Point centre, double radius, params (double X, double Y)[] points)
    {
        StreamGeometry lines = new();
        using (StreamGeometryContext path = lines.Open())
        {
            for (int i = 0; i < points.Length; i++)
            {
                Point at = new(centre.X + points[i].X * radius, centre.Y + points[i].Y * radius);
                if (i == 0) path.BeginFigure(at, false, false);
                else path.LineTo(at, true, true);
            }
        }

        lines.Freeze();
        return lines;
    }

    private static DependencyProperty Register<T>(string name, T initial) => DependencyProperty.Register(
        name, typeof(T), typeof(EclipseRing),
        new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender));
}
