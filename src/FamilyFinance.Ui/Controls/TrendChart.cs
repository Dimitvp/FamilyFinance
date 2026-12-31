using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.Controls;

public interface ITrendPoint
{
    string Label { get; }

    double Income { get; }

    double Expense { get; }
}

/// <summary>
/// Paired bars (income / expense) per month: a scale in the base currency on the left, the amount above each bar and
/// the month underneath.
/// </summary>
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

    public static readonly StyledProperty<IBrush?> AmountBrushProperty =
        AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(AmountBrush), Brushes.Gray);

    private const double MonthRow = 22;
    private const double AxisGap = 8;
    private const double AmountGap = 3;
    private const double MonthGap = 4;
    private const double AxisFontSize = 11;
    private const double AmountFontSize = 12;
    private const double MonthFontSize = 12;

    private static readonly Typeface Typeface = new(FontFamily.Default);

    static TrendChart()
    {
        AffectsRender<TrendChart>(PointsProperty, IncomeBrushProperty, ExpenseBrushProperty, LabelBrushProperty, AmountBrushProperty);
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

    /// <summary>The colour of the amounts above the bars.</summary>
    public IBrush? AmountBrush
    {
        get => GetValue(AmountBrushProperty);
        set => SetValue(AmountBrushProperty, value);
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

        var scale = AxisScale.For(points.Max(p => Math.Max(p.Income, p.Expense)));
        var ticks = scale.Ticks.Select(v => (Value: v, Label: Text(Formats.WholeMoney(v), AxisFontSize, LabelBrush))).ToList();
        var left = ticks.Max(t => t.Label.Width) + AxisGap;
        var monthWidth = (Bounds.Width - left) / points.Count;

        var widestAmount = points.SelectMany(p => new[] { p.Income, p.Expense }).Max(v => Text(Formats.Whole(v), AmountFontSize, AmountBrush).Width);
        var layout = TrendBarLayout.For(monthWidth, widestAmount);
        // Upright amounts must be no taller than half a month's place, or neighbours would touch.
        var amountFontSize = layout.UprightAmounts ? Math.Clamp(monthWidth / 2 / 1.25, 8, AxisFontSize) : AmountFontSize;

        // A whole year on a phone: smaller names of the months, so they do not run into each other.
        var widestMonth = points.Max(p => Text(p.Label, MonthFontSize, LabelBrush).Width);
        var monthFontSize = MonthFontSize * Math.Clamp((monthWidth - MonthGap) / widestMonth, 0.6, 1);

        var baseline = Bounds.Height - MonthRow;
        var top = (layout.UprightAmounts ? widestAmount : AmountFontSize * 1.25) + (2 * AmountGap);
        double HeightOf(double value) => value / scale.Top * (baseline - top);

        var grid = new Pen(LabelBrush, 0.5, new DashStyle([2, 4], 0));
        foreach (var (value, label) in ticks)
        {
            var y = baseline - HeightOf(value);
            context.DrawLine(grid, new Point(left, y), new Point(Bounds.Width, y));
            context.DrawText(label, new Point(left - AxisGap - label.Width, y - (label.Height / 2)));
        }

        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            var center = left + (i * monthWidth) + (monthWidth / 2);
            var grow = _reveal.ProgressOf(i, points.Count);
            var toBar = (layout.BarWidth + TrendBarLayout.Gap) / 2;
            DrawBar(context, IncomeBrush, center - toBar, p.Income);
            DrawBar(context, ExpenseBrush, center + toBar, p.Expense);

            var month = Text(p.Label, monthFontSize, LabelBrush);
            context.DrawText(month, new Point(center - (month.Width / 2), baseline + 4));

            void DrawBar(DrawingContext target, IBrush? brush, double barCenter, double value)
            {
                var height = HeightOf(value) * grow;
                if (height <= 0 || brush is null)
                {
                    return;
                }

                target.DrawRectangle(brush, null, new RoundedRect(new Rect(barCenter - (layout.BarWidth / 2), baseline - height, layout.BarWidth, height), 4, 4, 0, 0));
                DrawAmount(target, Text(Formats.Whole(value), amountFontSize, AmountBrush), new Point(barCenter, baseline - height - AmountGap), layout.UprightAmounts);
            }
        }
    }

    /// <summary>The amount centred above its bar; upright it reads from the bar up.</summary>
    private static void DrawAmount(DrawingContext context, FormattedText amount, Point aboveBar, bool upright)
    {
        var turn = upright ? Matrix.CreateRotation(-Math.PI / 2) : Matrix.Identity;
        var start = upright ? new Point(0, -amount.Height / 2) : new Point(-amount.Width / 2, -amount.Height);
        using (context.PushTransform(turn * Matrix.CreateTranslation(aboveBar.X, aboveBar.Y)))
        {
            context.DrawText(amount, start);
        }
    }

    private static FormattedText Text(string text, double size, IBrush? brush) =>
        new(text, Formats.Bulgarian, FlowDirection.LeftToRight, Typeface, size, brush);
}
