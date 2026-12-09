using System.Globalization;
using Avalonia;
using Avalonia.Controls;

namespace FamilyFinance.Ui.Controls;

/// <summary>
/// Lays its children out in columns, as many as fit at <see cref="MinColumnWidth"/>,
/// wrapping the rest onto further rows. Summary cards sit in one row on a wide window
/// and fold into two (or one) on a phone, without the page knowing which it is on.
/// <para>
/// When every child fits in one row, <see cref="Weights"/> (e.g. "3,2") can make the columns
/// unequal. Cards in the same row share the row's height. With <see cref="FillHeight"/> and a fixed
/// height (a star row of a grid), the rows share it equally, so lists inside the cards scroll instead of growing.
/// </para>
/// </summary>
public sealed class AdaptiveColumns : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<AdaptiveColumns, double>(nameof(MinColumnWidth), 150);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<AdaptiveColumns, double>(nameof(Spacing), 14);

    public static readonly StyledProperty<string?> WeightsProperty =
        AvaloniaProperty.Register<AdaptiveColumns, string?>(nameof(Weights));

    public static readonly StyledProperty<bool> FillHeightProperty =
        AvaloniaProperty.Register<AdaptiveColumns, bool>(nameof(FillHeight));

    private bool _fillsHeight;

    static AdaptiveColumns() =>
        AffectsMeasure<AdaptiveColumns>(MinColumnWidthProperty, SpacingProperty, WeightsProperty, FillHeightProperty);

    /// <summary>Rows share the panel's whole height (when it has one) instead of taking what their cards need.</summary>
    public bool FillHeight
    {
        get => GetValue(FillHeightProperty);
        set => SetValue(FillHeightProperty, value);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Relative column widths used while all children share one row, e.g. "3,2".</summary>
    public string? Weights
    {
        get => GetValue(WeightsProperty);
        set => SetValue(WeightsProperty, value);
    }

    /// <summary>How many columns of at least <paramref name="minWidth"/> fit, never more than there are items.</summary>
    public static int ColumnsFor(double width, int count, double minWidth, double spacing)
    {
        if (count == 0) return 1;
        if (double.IsInfinity(width)) return count;
        var fit = (int)Math.Floor((width + spacing) / (minWidth + spacing));
        return Math.Clamp(fit, 1, count);
    }

    /// <summary>
    /// The width of each column: by <paramref name="weights"/> when they name one positive
    /// weight per column, otherwise equal.
    /// </summary>
    public static double[] ColumnWidths(double width, int columns, double spacing, IReadOnlyList<double> weights)
    {
        var free = Math.Max(0, width - spacing * (columns - 1));
        IReadOnlyList<double> parts = weights.Count == columns && weights.All(w => w > 0)
            ? weights
            : [.. Enumerable.Repeat(1.0, columns)];
        var total = parts.Sum();
        return [.. parts.Select(p => free * p / total)];
    }

    private List<Control> Shown => [.. Children.Where(c => c.IsVisible)];

    private List<double> ParsedWeights =>
        string.IsNullOrWhiteSpace(Weights)
            ? []
            : [.. Weights.Split(',').Select(w => double.TryParse(w.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0)];

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown;
        var columns = ColumnsFor(availableSize.Width, shown.Count, MinColumnWidth, Spacing);
        var rowCount = (shown.Count + columns - 1) / columns;
        _fillsHeight = FillHeight && !double.IsInfinity(availableSize.Height) && rowCount > 0;
        var rowHeight = _fillsHeight ? Share(availableSize.Height, rowCount) : double.PositiveInfinity;

        var widths = double.IsInfinity(availableSize.Width)
            ? [.. Enumerable.Repeat(double.PositiveInfinity, columns)]
            : ColumnWidths(availableSize.Width, columns, Spacing, ParsedWeights);

        for (var i = 0; i < shown.Count; i++)
            shown[i].Measure(new Size(widths[i % columns], rowHeight));

        var width = double.IsInfinity(availableSize.Width)
            ? shown.Sum(c => c.DesiredSize.Width) + Spacing * Math.Max(0, shown.Count - 1)
            : availableSize.Width;
        var height = _fillsHeight ? availableSize.Height : TotalHeight(RowHeights(shown, columns));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown;
        var columns = ColumnsFor(finalSize.Width, shown.Count, MinColumnWidth, Spacing);
        var widths = ColumnWidths(finalSize.Width, columns, Spacing, ParsedWeights);
        var rows = RowHeights(shown, columns);
        if (_fillsHeight)
            rows = [.. Enumerable.Repeat(Share(finalSize.Height, rows.Count), rows.Count)];

        var y = 0.0;
        for (var row = 0; row < rows.Count; row++)
        {
            var x = 0.0;
            for (var column = 0; column < columns; column++)
            {
                var index = row * columns + column;
                if (index >= shown.Count) break;
                shown[index].Arrange(new Rect(x, y, widths[column], rows[row]));
                x += widths[column] + Spacing;
            }
            y += rows[row] + Spacing;
        }
        return finalSize;
    }

    private double Share(double height, int rows) =>
        Math.Max(0, (height - Spacing * (rows - 1)) / rows);

    private static List<double> RowHeights(List<Control> shown, int columns) =>
        [.. shown.Select((c, i) => (Row: i / columns, c.DesiredSize.Height))
                 .GroupBy(x => x.Row)
                 .Select(g => g.Max(x => x.Height))];

    private double TotalHeight(List<double> rows) =>
        rows.Count == 0 ? 0 : rows.Sum() + Spacing * (rows.Count - 1);
}
