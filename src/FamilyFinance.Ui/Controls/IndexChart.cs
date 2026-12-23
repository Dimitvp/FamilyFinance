using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FamilyFinance.Ui.Controls;

public interface IIndexPoint
{
    string Label { get; }

    double Value { get; }
}

/// <summary>Line chart of an index around a baseline (100): dashed baseline, line, dots and the value above each dot.</summary>
public sealed class IndexChart : Control
{
    public static readonly StyledProperty<IEnumerable?> PointsProperty = AvaloniaProperty.Register<IndexChart, IEnumerable?>(nameof(Points));
    public static readonly StyledProperty<double> BaselineProperty = AvaloniaProperty.Register<IndexChart, double>(nameof(Baseline), 100d);
    public static readonly StyledProperty<IBrush?> LineBrushProperty = AvaloniaProperty.Register<IndexChart, IBrush?>(nameof(LineBrush), Brushes.SteelBlue);
    public static readonly StyledProperty<IBrush?> LabelBrushProperty = AvaloniaProperty.Register<IndexChart, IBrush?>(nameof(LabelBrush), Brushes.Gray);

    static IndexChart()
    {
        AffectsRender<IndexChart>(PointsProperty, BaselineProperty, LineBrushProperty, LabelBrushProperty);
    }

    private readonly ChartReveal _reveal;

    public IndexChart() => _reveal = new ChartReveal(this);

    public IEnumerable? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public double Baseline
    {
        get => GetValue(BaselineProperty);
        set => SetValue(BaselineProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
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
        var points = Points?.OfType<IIndexPoint>().ToList() ?? [];
        if (points.Count == 0)
        {
            return;
        }

        const double top = 22, bottom = 22, side = 18;
        var width = Bounds.Width - (2 * side);
        var height = Bounds.Height - top - bottom;
        var min = Math.Min(points.Min(p => p.Value), Baseline);
        var max = Math.Max(points.Max(p => p.Value), Baseline);
        var pad = Math.Max((max - min) * 0.15, 1);
        min -= pad;
        max += pad;
        double X(int i) => side + (points.Count == 1 ? width / 2 : width * i / (points.Count - 1));
        double Y(double v) => top + (height * (max - v) / (max - min));

        var labelBrush = LabelBrush ?? Brushes.Gray;
        var typeface = new Typeface(FontFamily.Default);
        context.DrawLine(new Pen(labelBrush, 1, new DashStyle([4, 4], 0)), new Point(side, Y(Baseline)), new Point(side + width, Y(Baseline)));

        var line = new Pen(LineBrush ?? Brushes.SteelBlue, 2.5);
        var reach = Bounds.Width * _reveal.Progress; // the full width at the end, so the last value is not cut off
        using (context.PushClip(new Rect(0, 0, reach, Bounds.Height)))
        {
            for (var i = 1; i < points.Count; i++)
            {
                context.DrawLine(line, new Point(X(i - 1), Y(points[i - 1].Value)), new Point(X(i), Y(points[i].Value)));
            }

            for (var i = 0; i < points.Count; i++)
            {
                var center = new Point(X(i), Y(points[i].Value));
                context.DrawEllipse(LineBrush, null, center, 4, 4);
                Text(context, points[i].Value.ToString("0.0", CultureInfo.CurrentCulture), center.X, center.Y - 18, labelBrush, typeface, 11);
            }
        }

        for (var i = 0; i < points.Count; i++)
        {
            Text(context, points[i].Label, X(i), Bounds.Height - 16, labelBrush, typeface, 11);
        }
    }

    private static void Text(DrawingContext context, string text, double centerX, double y, IBrush brush, Typeface typeface, double size)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush);
        context.DrawText(formatted, new Point(centerX - (formatted.Width / 2), y));
    }
}
