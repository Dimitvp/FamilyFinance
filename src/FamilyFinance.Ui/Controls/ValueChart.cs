using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FamilyFinance.Ui.Controls;

public interface IValuePoint
{
    DateOnly Day { get; }

    /// <summary>The moment, for a chart within a day or a week; null for one point per day.</summary>
    DateTimeOffset? At { get; }

    double Value { get; }

    double Invested { get; }
}

/// <summary>
/// Portfolio value over time: a solid line for the value and a dashed one for the money put in,
/// so the gap between them is the gain. Labels show the range, the first and last day and the last value.
/// </summary>
public sealed class ValueChart : Control
{
    public static readonly StyledProperty<IEnumerable?> PointsProperty = AvaloniaProperty.Register<ValueChart, IEnumerable?>(nameof(Points));
    public static readonly StyledProperty<IBrush?> ValueBrushProperty = AvaloniaProperty.Register<ValueChart, IBrush?>(nameof(ValueBrush), Brushes.SteelBlue);
    public static readonly StyledProperty<IBrush?> InvestedBrushProperty = AvaloniaProperty.Register<ValueChart, IBrush?>(nameof(InvestedBrush), Brushes.Gray);
    public static readonly StyledProperty<IBrush?> LabelBrushProperty = AvaloniaProperty.Register<ValueChart, IBrush?>(nameof(LabelBrush), Brushes.Gray);

    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");

    static ValueChart()
    {
        AffectsRender<ValueChart>(PointsProperty, ValueBrushProperty, InvestedBrushProperty, LabelBrushProperty);
    }

    private readonly ChartReveal _reveal;

    public ValueChart() => _reveal = new ChartReveal(this);

    public IEnumerable? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IBrush? ValueBrush
    {
        get => GetValue(ValueBrushProperty);
        set => SetValue(ValueBrushProperty, value);
    }

    public IBrush? InvestedBrush
    {
        get => GetValue(InvestedBrushProperty);
        set => SetValue(InvestedBrushProperty, value);
    }

    public IBrush? LabelBrush
    {
        get => GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == PointsProperty)
        {
            _reveal.Watch(change.NewValue as IEnumerable);
        }
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var points = Points?.OfType<IValuePoint>().ToList() ?? [];
        if (points.Count < 2)
        {
            return;
        }

        const double left = 64, right = 80, top = 12, bottom = 24;
        var width = Bounds.Width - left - right;
        var height = Bounds.Height - top - bottom;
        var min = points.Min(p => Math.Min(p.Value, p.Invested));
        var max = points.Max(p => Math.Max(p.Value, p.Invested));
        var pad = Math.Max((max - min) * 0.08, 1);
        min -= pad;
        max += pad;
        // Within a day or a week the points are evenly spaced (nights and weekends would only be flat stretches);
        // otherwise by date, so a gap of days shows as one.
        var intraday = points[0].At is not null;
        var first = points[0].Day.DayNumber;
        var span = intraday ? Math.Max(points.Count - 1, 1) : Math.Max(points[^1].Day.DayNumber - first, 1);
        var position = points.Select((p, i) => intraday ? i : p.Day.DayNumber - first).ToList();
        double X(int index) => left + (width * position[index] / span);
        double Y(double v) => top + (height * (max - v) / (max - min));

        var labels = LabelBrush ?? Brushes.Gray;
        var typeface = new Typeface(FontFamily.Default);
        var grid = new Pen(labels, 0.5, new DashStyle([2, 4], 0));
        foreach (var v in new[] { max - pad, min + pad })
        {
            context.DrawLine(grid, new Point(left, Y(v)), new Point(left + width, Y(v)));
            Text(context, Money(v), left - 6, Y(v) - 8, labels, typeface, alignRight: true);
        }

        using (context.PushClip(new Rect(0, 0, left + (width * _reveal.Progress) + 3, Bounds.Height)))
        {
            Line(context, points, p => p.Invested, new Pen(InvestedBrush ?? Brushes.Gray, 1.5, new DashStyle([5, 4], 0)), X, Y);
            Line(context, points, p => p.Value, new Pen(ValueBrush ?? Brushes.SteelBlue, 2.5), X, Y);
        }

        var last = points[^1];
        using (context.PushOpacity(Math.Clamp((_reveal.Progress - 0.85) / 0.15, 0, 1)))
        {
            context.DrawEllipse(ValueBrush, null, new Point(X(points.Count - 1), Y(last.Value)), 4, 4);
            Text(context, Money(last.Value), X(points.Count - 1) + 8, Y(last.Value) - 8, ValueBrush ?? labels, typeface, alignRight: false);
        }
        Text(context, Label(points[0], points), left, Bounds.Height - 18, labels, typeface, alignRight: false);
        Text(context, Label(last, points), left + width, Bounds.Height - 18, labels, typeface, alignRight: true);
    }

    /// <summary>The date; within one day the time, within a week the date and time.</summary>
    private static string Label(IValuePoint point, List<IValuePoint> points) => point.At is not { } at
        ? point.Day.ToString("dd.MM.yy", Bulgarian)
        : at.ToLocalTime().ToString(points[0].Day == points[^1].Day ? "HH:mm" : "dd.MM HH:mm", Bulgarian);

    private static void Line(DrawingContext context, List<IValuePoint> points, Func<IValuePoint, double> value, Pen pen, Func<int, double> x, Func<double, double> y)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(x(0), y(value(points[0]))), isFilled: false);
            for (var i = 1; i < points.Count; i++)
            {
                g.LineTo(new Point(x(i), y(value(points[i]))));
            }

            g.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, pen, geometry);
    }

    private static string Money(double v) => v.ToString("#,0", Bulgarian) + " " + Visuals.Formats.BaseSymbol;

    private static void Text(DrawingContext context, string text, double x, double y, IBrush brush, Typeface typeface, bool alignRight)
    {
        var formatted = new FormattedText(text, Bulgarian, FlowDirection.LeftToRight, typeface, 11, brush);
        context.DrawText(formatted, new Point(alignRight ? x - formatted.Width : x, y));
    }
}
