using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FamilyFinance.Ui.Controls;

public interface ITrendPoint
{
    string Label { get; }

    double Income { get; }

    double Expense { get; }
}

/// <summary>Paired bars (income / expense) per month with month labels underneath.</summary>
public sealed class TrendChart : Control
{
    public static readonly StyledProperty<IEnumerable?> PointsProperty =
        AvaloniaProperty.Register<TrendChart, IEnumerable?>(nameof(Points));

    public static readonly StyledProperty<IBrush?> IncomeBrushProperty =
        AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(IncomeBrush), Brushes.SteelBlue);

    public static readonly StyledProperty<IBrush?> ExpenseBrushProperty =
        AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(ExpenseBrush), Brushes.Orange);

    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(LabelBrush), Brushes.Gray);

    static TrendChart()
    {
        AffectsRender<TrendChart>(PointsProperty, IncomeBrushProperty, ExpenseBrushProperty, LabelBrushProperty);
    }

    private readonly ChartReveal _reveal;

    public TrendChart() => _reveal = new ChartReveal(this);

    public IEnumerable? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IBrush? IncomeBrush
    {
        get => GetValue(IncomeBrushProperty);
        set => SetValue(IncomeBrushProperty, value);
    }

    public IBrush? ExpenseBrush
    {
        get => GetValue(ExpenseBrushProperty);
        set => SetValue(ExpenseBrushProperty, value);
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
        var points = Points?.OfType<ITrendPoint>().ToList() ?? [];
        if (points.Count == 0)
        {
            return;
        }

        const double labelHeight = 22;
        var chartHeight = Bounds.Height - labelHeight;
        var max = Math.Max(points.Max(p => Math.Max(p.Income, p.Expense)), 1);
        var slot = Bounds.Width / points.Count;
        var barWidth = Math.Min(22, slot / 3.2);
        var typeface = new Typeface(FontFamily.Default);

        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            var x = i * slot + slot / 2;
            var grow = _reveal.ProgressOf(i, points.Count);
            DrawBar(context, IncomeBrush, x - barWidth - 2, barWidth, p.Income / max * (chartHeight - 4) * grow, chartHeight);
            DrawBar(context, ExpenseBrush, x + 2, barWidth, p.Expense / max * (chartHeight - 4) * grow, chartHeight);

            var text = new FormattedText(p.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 12, LabelBrush);
            context.DrawText(text, new Point(x - text.Width / 2, chartHeight + 4));
        }
    }

    private static void DrawBar(DrawingContext context, IBrush? brush, double x, double width, double height, double baseline)
    {
        if (height <= 0 || brush is null)
        {
            return;
        }

        context.DrawRectangle(brush, null, new RoundedRect(new Rect(x, baseline - height, width, height), 4, 4, 0, 0));
    }
}
