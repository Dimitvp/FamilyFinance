using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace FamilyFinance.Ui.Controls;

/// <summary>A slice that brings its own share text ("17 %"), so the pie shows the same figure as the list beside it.</summary>
public interface ISliceShare
{
    string Share { get; }
}

/// <summary>
/// A pie seen slightly from above: the top is an ellipse and the front edge shows the pie's thickness. A slice under
/// the mouse (or selected in the list) rises and moves out a little, animated. <see cref="HoveredSlice"/> tells the
/// page which slice that is, and <see cref="TipPosition"/> where to put the popup next to it.
/// </summary>
public sealed class PieChart3D : Control
{
    public static readonly StyledProperty<IEnumerable?> SlicesProperty =
        AvaloniaProperty.Register<PieChart3D, IEnumerable?>(nameof(Slices));

    public static readonly StyledProperty<object?> HoveredSliceProperty =
        AvaloniaProperty.Register<PieChart3D, object?>(nameof(HoveredSlice), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<double> DepthProperty =
        AvaloniaProperty.Register<PieChart3D, double>(nameof(Depth), 26);

    /// <summary>How flat the top looks: 1 = seen from straight above, smaller = more tilted.</summary>
    public static readonly StyledProperty<double> TiltProperty =
        AvaloniaProperty.Register<PieChart3D, double>(nameof(Tilt), 0.62);

    /// <summary>Width of the popup, so a popup for a slice on the left is placed to the left of it.</summary>
    public static readonly StyledProperty<double> TipWidthProperty =
        AvaloniaProperty.Register<PieChart3D, double>(nameof(TipWidth), 190);

    public static readonly DirectProperty<PieChart3D, Point> TipPositionProperty =
        AvaloniaProperty.RegisterDirect<PieChart3D, Point>(nameof(TipPosition), c => c.TipPosition);

    private const double LiftOut = 16;
    private const double LiftUp = 8;
    private const double GapDegrees = 0.8;
    private const double TipHeight = 74;
    private const double LabelAt = 0.62;

    private static readonly IBrush DarkText = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#101318")); // immutable: no UI thread needed when the class first loads
    private static readonly IBrush LightText = Brushes.White;

    private readonly Dictionary<IDonutSlice, double> _lift = [];
    private readonly DispatcherTimer _timer;
    private INotifyCollectionChanged? _collection;
    private List<IDonutSlice> _watched = [];
    private double _grow = 1;
    private Point _tip;

    static PieChart3D()
    {
        AffectsRender<PieChart3D>(SlicesProperty, DepthProperty, TiltProperty, HoveredSliceProperty);
    }

    public PieChart3D()
    {
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Step());
        ClipToBounds = false;
    }

    public IEnumerable? Slices
    {
        get => GetValue(SlicesProperty);
        set => SetValue(SlicesProperty, value);
    }

    public object? HoveredSlice
    {
        get => GetValue(HoveredSliceProperty);
        set => SetValue(HoveredSliceProperty, value);
    }

    public double Depth
    {
        get => GetValue(DepthProperty);
        set => SetValue(DepthProperty, value);
    }

    public double Tilt
    {
        get => GetValue(TiltProperty);
        set => SetValue(TiltProperty, value);
    }

    public double TipWidth
    {
        get => GetValue(TipWidthProperty);
        set => SetValue(TipWidthProperty, value);
    }

    /// <summary>Top-left corner for the popup, just outside the hovered slice, in this control's coordinates.</summary>
    public Point TipPosition
    {
        get => _tip;
        private set => SetAndRaise(TipPositionProperty, ref _tip, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SlicesProperty)
        {
            Watch(change.NewValue as IEnumerable);
            StartGrow();
        }
        else if (change.Property == HoveredSliceProperty)
        {
            Animate();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        var hit = HitTest(e.GetPosition(this));
        if (!ReferenceEquals(hit, HoveredSlice))
        {
            HoveredSlice = hit;
        }

        Cursor = hit is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HoveredSlice = null;
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // The whole area catches the mouse, not only the painted slices: otherwise a lifted slice leaves an empty spot
        // under the cursor, the chart "loses" the mouse, the slice drops back, is hovered again - and it shakes.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var layout = Layout();
        if (layout is null)
        {
            return;
        }

        var (center, rx, ry, slices) = layout.Value;
        var depth = Depth;

        foreach (var s in PaintOrder(slices.Select(s => (s.Mid, _lift.GetValueOrDefault(s.Slice) > 0.01)).ToList()).Select(i => slices[i]))
        {
            var lift = _lift.GetValueOrDefault(s.Slice);
            var c = new Point(center.X + Math.Cos(s.Mid) * LiftOut * lift, center.Y + Math.Sin(s.Mid) * LiftOut * lift * Tilt - LiftUp * lift);
            var color = Color.Parse(s.Slice.Color);
            var side = new SolidColorBrush(Shade(color, 0.62));
            var cut = new SolidColorBrush(Shade(color, 0.5));

            // The cut faces show only when the slice is lifted out of the pie, and only the ones turned to the viewer.
            if (lift > 0.01)
            {
                if (StartWallFacesViewer(s.Start))
                {
                    DrawWall(context, cut, c, rx, ry, depth, s.Start);
                }

                if (EndWallFacesViewer(s.End))
                {
                    DrawWall(context, cut, c, rx, ry, depth, s.End);
                }
            }

            // The outer edge, only where it faces the viewer (the lower half of the ellipse).
            var from = Math.Max(s.Start, 0);
            var to = Math.Min(s.End, Math.PI);
            if (to > from)
            {
                context.DrawGeometry(side, null, Rim(c, rx, ry, depth, from, to));
            }

            var top = new SolidColorBrush(lift > 0.01 ? Shade(color, 1 + (0.12 * lift)) : color);
            context.DrawGeometry(top, new Pen(new SolidColorBrush(Shade(color, 0.8)), 0.6), Wedge(c, rx, ry, s.Start, s.End));
        }

        // The share on every slice big enough to hold it; the small ones have it only in the list. Not while the fan opens.
        if (_grow >= 0.999)
        {
            var total = slices.Sum(s => s.Slice.Value);
            foreach (var s in slices)
            {
                DrawShare(context, s, center, rx, ry, total);
            }
        }
    }

    private void DrawShare(DrawingContext context, SliceAngles s, Point center, double rx, double ry, double total)
    {
        var text = s.Slice is ISliceShare own ? own.Share : $"{Math.Round(s.Slice.Value / total * 100):0} %";
        var color = Color.Parse(s.Slice.Color);
        var label = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 13, IsLight(color) ? DarkText : LightText);
        if (!ShareFits(s.End - s.Start, LabelAt * Math.Min(rx, ry * 1.6), label.Width, label.Height))
        {
            return;
        }

        var lift = _lift.GetValueOrDefault(s.Slice);
        var at = s.End - s.Start > (2 * Math.PI) - 0.01 ? 0 : LabelAt; // the whole pie: in the middle
        var x = center.X + (Math.Cos(s.Mid) * ((rx * at) + (LiftOut * lift)));
        var y = center.Y + (Math.Sin(s.Mid) * ((ry * at) + (LiftOut * lift * Tilt))) - (LiftUp * lift);
        context.DrawText(label, new Point(x - (label.Width / 2), y - (label.Height / 2)));
    }

    /// <summary>
    /// Whether a label fits on a slice: the slice's width where the label sits must be wider than the text, with room
    /// to spare, and a sliver narrower than the text's height never gets one.
    /// </summary>
    /// <param name="sweep">The slice's angle, in radians.</param>
    /// <param name="radius">How far from the centre the label sits.</param>
    public static bool ShareFits(double sweep, double radius, double textWidth, double textHeight)
    {
        var width = 2 * radius * Math.Sin(Math.Min(sweep, Math.PI) / 2);
        return width >= textWidth + 10 && width >= textHeight * 1.6;
    }

    private static bool IsLight(Color c) => ((0.299 * c.R) + (0.587 * c.G) + (0.114 * c.B)) > 150;

    /// <summary>
    /// Back slices first, so the ones in front cover them. A lifted slice at the front moves toward the viewer and is
    /// painted last, above its neighbours. A lifted slice at the back moves away, so it keeps its place: painted last,
    /// its cut faces were drawn over the rest of the pie, and the slice looked torn out of it.
    /// </summary>
    /// <param name="slices">Each slice's middle angle and whether it is lifted.</param>
    /// <returns>The slices' positions, in the order to paint them.</returns>
    public static IReadOnlyList<int> PaintOrder(IReadOnlyList<(double Mid, bool Lifted)> slices)
    {
        ArgumentNullException.ThrowIfNull(slices);
        return [.. Enumerable.Range(0, slices.Count)
            .OrderBy(i => slices[i].Lifted && Math.Sin(slices[i].Mid) > 0)
            .ThenBy(i => Math.Sin(slices[i].Mid))];
    }

    /// <summary>The face at a slice's start (going clockwise) looks toward its own outside at angle − 90°: seen when that points down the screen.</summary>
    public static bool StartWallFacesViewer(double angle) => Math.Cos(angle) < 0;

    /// <summary>The face at a slice's end looks toward angle + 90°.</summary>
    public static bool EndWallFacesViewer(double angle) => Math.Cos(angle) > 0;

    /// <summary>
    /// What is under the mouse. Slices are tested where they sit in the pie, not where a lifted one has moved to, so a
    /// slice that lifts out from under the mouse does not drop back and lift again (flicker). The slice already under
    /// the mouse also keeps it while the mouse is on its lifted position.
    /// </summary>
    private IDonutSlice? HitTest(Point p)
    {
        var layout = Layout();
        if (layout is null)
        {
            return null;
        }

        var (center, rx, ry, slices) = layout.Value;
        if (slices.FirstOrDefault(s => ReferenceEquals(s.Slice, HoveredSlice)) is { } current
            && (Contains(current, p, center, rx, ry, _lift.GetValueOrDefault(current.Slice)) || Contains(current, p, center, rx, ry, 0)))
        {
            return current.Slice;
        }

        return slices.FirstOrDefault(s => Contains(s, p, center, rx, ry, 0))?.Slice;
    }

    /// <summary>Whether the point is on the slice's top or its front edge, with the slice lifted by <paramref name="lift"/>.</summary>
    private bool Contains(SliceAngles s, Point p, Point center, double rx, double ry, double lift)
    {
        var cx = center.X + (Math.Cos(s.Mid) * LiftOut * lift);
        var cy = center.Y + (Math.Sin(s.Mid) * LiftOut * lift * Tilt) - (LiftUp * lift);
        var dx = (p.X - cx) / rx;
        var dy = (p.Y - cy) / ry;
        var below = (p.Y - cy - Depth) / ry;
        var inTop = (dx * dx) + (dy * dy) <= 1;
        var inSide = !inTop && Math.Abs(dx) <= 1 && dy > 0 && (dx * dx) + (below * below) <= 1;
        if (!inTop && !inSide)
        {
            return false;
        }

        var angle = Normalize(Math.Atan2(inTop ? dy : Math.Sqrt(Math.Max(0, 1 - (dx * dx))), dx));
        return Within(angle, s.Start, s.End);
    }

    private (Point Center, double Rx, double Ry, List<SliceAngles> Slices)? Layout()
    {
        var slices = Slices?.OfType<IDonutSlice>().Where(s => s.Value > 0).ToList() ?? [];
        var total = slices.Sum(s => s.Value);
        var rx = (Math.Min(Bounds.Width, (Bounds.Height - Depth) / Tilt) / 2) - LiftOut - 6;
        if (total <= 0 || rx <= 10)
        {
            return null;
        }

        var ry = rx * Tilt;
        var center = new Point(Bounds.Width / 2, ((Bounds.Height - Depth) / 2) + (LiftUp / 2));
        var gap = slices.Count > 1 ? GapDegrees * Math.PI / 180 : 0;
        var start = -Math.PI / 2;
        var result = new List<SliceAngles>();
        foreach (var slice in slices)
        {
            var sweep = slice.Value / total * 2 * Math.PI * _grow;
            var a0 = start + (gap / 2);
            var a1 = start + Math.Max(sweep - (gap / 2), a0 - start + 0.002);
            result.Add(new SliceAngles(slice, Normalize(a0), Normalize(a0) + (a1 - a0), Normalize(a0) + ((a1 - a0) / 2)));
            start += sweep;
        }

        UpdateTip(center, rx, ry, result);
        return (center, rx, ry, result);
    }

    private void UpdateTip(Point center, double rx, double ry, List<SliceAngles> slices)
    {
        if (HoveredSlice is not IDonutSlice hovered || slices.FirstOrDefault(s => ReferenceEquals(s.Slice, hovered)) is not { } s)
        {
            return;
        }

        // Outside the pie, past the slice's own edge: above it for a slice at the back, below for one at the front,
        // so the popup never covers the slice it describes.
        var lift = _lift.GetValueOrDefault(s.Slice);
        var rimX = center.X + (Math.Cos(s.Mid) * (rx + (LiftOut * lift)));
        var x = Math.Clamp(rimX - (TipWidth / 2), 0, Math.Max(0, Bounds.Width - TipWidth));
        var front = Math.Sin(s.Mid) > 0;
        var y = front
            ? center.Y + ry + Depth + 10
            : center.Y - ry - (LiftUp * lift) - TipHeight - 10;
        TipPosition = new Point(x, y);
    }

    private void Watch(IEnumerable? slices)
    {
        if (_collection is not null)
        {
            _collection.CollectionChanged -= OnCollectionChanged;
        }

        _collection = slices as INotifyCollectionChanged;
        if (_collection is not null)
        {
            _collection.CollectionChanged += OnCollectionChanged;
        }

        WatchItems();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        WatchItems();
        StartGrow();
    }

    private void WatchItems()
    {
        foreach (var old in _watched.OfType<INotifyPropertyChanged>())
        {
            old.PropertyChanged -= OnSliceChanged;
        }

        _watched = Slices?.OfType<IDonutSlice>().ToList() ?? [];
        foreach (var item in _watched.OfType<INotifyPropertyChanged>())
        {
            item.PropertyChanged += OnSliceChanged;
        }

        foreach (var gone in _lift.Keys.Except(_watched).ToList())
        {
            _lift.Remove(gone);
        }
    }

    private void OnSliceChanged(object? sender, PropertyChangedEventArgs e) => Animate();

    /// <summary>The pie opens like a fan when its data changes (another month, expenses ↔ income).</summary>
    private void StartGrow()
    {
        _grow = 0.02;
        Animate();
    }

    private void Animate()
    {
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }

        InvalidateVisual();
    }

    /// <summary>One frame: lifts ease toward their target, the fan opens; stops when nothing moves.</summary>
    private void Step()
    {
        var moving = false;
        if (_grow < 1)
        {
            _grow = Math.Min(1, _grow + ((1 - _grow) * 0.16) + 0.008);
            moving = true;
        }

        foreach (var slice in _watched)
        {
            var target = ReferenceEquals(slice, HoveredSlice) || slice.IsHighlighted ? 1.0 : 0.0;
            var now = _lift.GetValueOrDefault(slice);
            if (Math.Abs(target - now) > 0.004)
            {
                _lift[slice] = now + ((target - now) * 0.22);
                moving = true;
            }
            else
            {
                _lift[slice] = target;
            }
        }

        InvalidateVisual();
        if (!moving)
        {
            _timer.Stop();
        }
    }

    private static void DrawWall(DrawingContext context, IBrush brush, Point c, double rx, double ry, double depth, double angle)
    {
        var edge = new Point(c.X + (Math.Cos(angle) * rx), c.Y + (Math.Sin(angle) * ry));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(c, true);
            g.LineTo(edge);
            g.LineTo(new Point(edge.X, edge.Y + depth));
            g.LineTo(new Point(c.X, c.Y + depth));
            g.EndFigure(true);
        }

        context.DrawGeometry(brush, null, geometry);
    }

    private static StreamGeometry Wedge(Point c, double rx, double ry, double a0, double a1)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(c, true);
        g.LineTo(On(c, rx, ry, a0));

        // In two halves: an arc that ends where it starts (one category, the whole pie) draws nothing at all.
        var middle = (a0 + a1) / 2;
        g.ArcTo(On(c, rx, ry, middle), new Size(rx, ry), 0, false, SweepDirection.Clockwise);
        g.ArcTo(On(c, rx, ry, a1), new Size(rx, ry), 0, false, SweepDirection.Clockwise);
        g.EndFigure(true);
        return geometry;
    }

    private static StreamGeometry Rim(Point c, double rx, double ry, double depth, double a0, double a1)
    {
        var below = new Point(c.X, c.Y + depth);
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(On(c, rx, ry, a0), true);
        g.ArcTo(On(c, rx, ry, a1), new Size(rx, ry), 0, a1 - a0 > Math.PI, SweepDirection.Clockwise);
        g.LineTo(On(below, rx, ry, a1));
        g.ArcTo(On(below, rx, ry, a0), new Size(rx, ry), 0, a1 - a0 > Math.PI, SweepDirection.CounterClockwise);
        g.EndFigure(true);
        return geometry;
    }

    private static Point On(Point c, double rx, double ry, double angle) =>
        new(c.X + (Math.Cos(angle) * rx), c.Y + (Math.Sin(angle) * ry));

    /// <summary>Angles in [−π/2, 3π/2), the range the slices are laid out in.</summary>
    private static double Normalize(double angle)
    {
        while (angle < -Math.PI / 2)
        {
            angle += 2 * Math.PI;
        }

        while (angle >= 3 * Math.PI / 2)
        {
            angle -= 2 * Math.PI;
        }

        return angle;
    }

    private static bool Within(double angle, double start, double end) =>
        (angle >= start && angle <= end) || (angle + (2 * Math.PI) >= start && angle + (2 * Math.PI) <= end);

    private static Color Shade(Color c, double factor) => Color.FromArgb(
        c.A,
        (byte)Math.Clamp(c.R * factor, 0, 255),
        (byte)Math.Clamp(c.G * factor, 0, 255),
        (byte)Math.Clamp(c.B * factor, 0, 255));

    private sealed record SliceAngles(IDonutSlice Slice, double Start, double End, double Mid);
}
