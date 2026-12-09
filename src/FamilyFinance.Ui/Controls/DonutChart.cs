using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FamilyFinance.Ui.Controls;

/// <summary>A slice: value and hex colour.</summary>
public interface IDonutSlice
{
    double Value { get; }

    string Color { get; }

    bool IsHighlighted { get; }
}

/// <summary>
/// Lightweight donut chart. Slices are separated by a thin gap so neighbouring colours never touch,
/// which helps when two colours are hard to tell apart. A highlighted slice is drawn slightly thicker.
/// </summary>
public sealed class DonutChart : Control
{
    public static readonly StyledProperty<IEnumerable?> SlicesProperty =
        AvaloniaProperty.Register<DonutChart, IEnumerable?>(nameof(Slices));

    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<DonutChart, double>(nameof(Thickness), 34);

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<DonutChart, IBrush?>(nameof(TrackBrush));

    static DonutChart()
    {
        AffectsRender<DonutChart>(SlicesProperty, ThicknessProperty, TrackBrushProperty);
    }

    private readonly ChartReveal _reveal;

    public DonutChart() => _reveal = new ChartReveal(this);

    public IEnumerable? Slices
    {
        get => GetValue(SlicesProperty);
        set => SetValue(SlicesProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == SlicesProperty)
        {
            _reveal.Watch(change.NewValue as IEnumerable);
        }
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = (size - Thickness) / 2 - 4;
        if (radius <= 0)
        {
            return;
        }

        if (TrackBrush is not null)
        {
            context.DrawEllipse(null, new Pen(TrackBrush, Thickness), center, radius, radius);
        }

        var slices = Slices?.OfType<IDonutSlice>().Where(s => s.Value > 0).ToList() ?? [];
        var total = slices.Sum(s => s.Value);
        if (total <= 0)
        {
            return;
        }

        const double gapDegrees = 1.2;
        var start = -90.0;
        foreach (var slice in slices)
        {
            var sweep = slice.Value / total * 360.0 * _reveal.Progress;
            var drawSweep = slices.Count > 1 ? Math.Max(sweep - gapDegrees, 0.3) : 359.99;
            var pen = new Pen(new SolidColorBrush(Color.Parse(slice.Color)), slice.IsHighlighted ? Thickness + 10 : Thickness, lineCap: PenLineCap.Flat);
            context.DrawGeometry(null, pen, Arc(center, radius, start, drawSweep));
            start += sweep;
        }
    }

    private static StreamGeometry Arc(Point center, double radius, double startDegrees, double sweepDegrees)
    {
        static Point On(Point c, double r, double degrees)
        {
            var rad = degrees * Math.PI / 180.0;
            return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
        }

        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        ctx.BeginFigure(On(center, radius, startDegrees), isFilled: false);
        ctx.ArcTo(On(center, radius, startDegrees + sweepDegrees), new Size(radius, radius), 0, sweepDegrees > 180, SweepDirection.Clockwise);
        ctx.EndFigure(false);
        return geometry;
    }
}
