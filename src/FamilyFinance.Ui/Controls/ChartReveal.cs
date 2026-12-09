using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Threading;

namespace FamilyFinance.Ui.Controls;

/// <summary>
/// Keeps a chart in step with its data and draws it in: lines grow from left to right, bars rise, rings sweep round.
/// The reveal replays when the chart appears and whenever its items change (another month, another member in
/// "Чий бюджет") — pages refill the same list, so the chart listens to it, not only to being given another list.
/// It listens only while the chart is on screen, so a closed page's chart is not kept alive by its list.
/// </summary>
internal sealed class ChartReveal
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(700);

    private readonly Visual _chart;
    private readonly DispatcherTimer _timer;
    private INotifyCollectionChanged? _items;
    private bool _onScreen;
    private DateTime _started;

    public ChartReveal(Visual chart)
    {
        _chart = chart;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        chart.AttachedToVisualTree += (_, _) =>
        {
            _onScreen = true;
            Subscribe();
            Restart();
        };
        chart.DetachedFromVisualTree += (_, _) =>
        {
            _onScreen = false;
            Unsubscribe();
            _timer.Stop();
        };
    }

    /// <summary>0 at the start of the reveal, 1 when the chart is fully drawn (eased: fast, then settling).</summary>
    public double Progress { get; private set; } = 1;

    /// <summary>
    /// The progress of the n-th of <paramref name="count"/> items, a little behind the one before it, so bars rise one
    /// after another instead of all at once.
    /// </summary>
    public double ProgressOf(int index, int count)
    {
        if (count <= 1)
        {
            return Progress;
        }

        var lag = Math.Min(0.08, 0.5 / count);
        var span = 1 - (lag * (count - 1));
        return Math.Clamp((Progress - (lag * index)) / span, 0, 1);
    }

    /// <summary>Call when the chart's collection property changes.</summary>
    public void Watch(IEnumerable? items)
    {
        Unsubscribe();
        _items = items as INotifyCollectionChanged;
        if (_onScreen)
        {
            Subscribe();
            Restart();
        }
    }

    private void Restart()
    {
        _started = DateTime.UtcNow;
        Progress = 0;
        _timer.Start();
        _chart.InvalidateVisual();
    }

    private void Tick()
    {
        var t = Math.Clamp((DateTime.UtcNow - _started) / Duration, 0, 1);
        Progress = 1 - Math.Pow(1 - t, 3);
        _chart.InvalidateVisual();
        if (t >= 1)
        {
            _timer.Stop();
        }
    }

    private void Subscribe()
    {
        if (_items is not null)
        {
            _items.CollectionChanged += OnItemsChanged;
        }
    }

    private void Unsubscribe()
    {
        if (_items is not null)
        {
            _items.CollectionChanged -= OnItemsChanged;
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Restart();
}
