using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FamilyFinance.Ui.Controls;

/// <summary>
/// Horizontal 100 % bar made of <see cref="IDonutSlice"/> segments, with a gap between neighbours
/// (same rule as the donut: colours never touch). <see cref="Total"/> lets several bars share one scale.
/// </summary>
public sealed class SegmentBar : Control
{
    private const double Gap = 2;

    public static readonly StyledProperty<IEnumerable?> SegmentsProperty =
        AvaloniaProperty.Register<SegmentBar, IEnumerable?>(nameof(Segments));

    public static readonly StyledProperty<double> TotalProperty =
        AvaloniaProperty.Register<SegmentBar, double>(nameof(Total));

    static SegmentBar()
    {
        AffectsRender<SegmentBar>(SegmentsProperty, TotalProperty);
    }

    private readonly ChartReveal _reveal;

    public SegmentBar() => _reveal = new ChartReveal(this);

    public IEnumerable? Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>Value that fills the full width; 0 means "the sum of the segments".</summary>
    public double Total
    {
        get => GetValue(TotalProperty);
        set => SetValue(TotalProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == SegmentsProperty)
        {
            _reveal.Watch(change.NewValue as IEnumerable);
        }
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var segments = Segments?.OfType<IDonutSlice>().Where(s => s.Value > 0).ToList() ?? [];
        var sum = segments.Sum(s => s.Value);
        var scale = Total > 0 ? Total : sum;
        if (scale <= 0)
        {
            return;
        }

        var height = Bounds.Height;
        var usable = Bounds.Width - (Gap * Math.Max(0, segments.Count - 1));
        var x = 0.0;
        var end = Bounds.Width * _reveal.Progress;
        foreach (var segment in segments)
        {
            var width = Math.Min(Math.Max(1, usable * segment.Value / scale), end - x);
            if (width <= 0)
            {
                break;
            }

            var brush = new SolidColorBrush(Color.Parse(segment.Color), segment.IsHighlighted ? 1 : 0.9);
            context.DrawRectangle(brush, null, new RoundedRect(new Rect(x, 0, width, height), Math.Min(4, height / 2)));
            x += width + Gap;
        }
    }
}
