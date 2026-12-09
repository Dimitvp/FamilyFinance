using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace FamilyFinance.Ui.Views.Pages;

/// <summary>
/// On a phone a page shows either its list or the picked item's details in the same place.
/// When one swaps for the other, the page scrolls to the top of that place, so the new content is in sight
/// instead of somewhere below the fold.
/// </summary>
internal sealed class ListOrDetailsSwitcher
{
    private readonly UserControl _view;
    private readonly ScrollViewer _body;
    private readonly Visual _place;
    private readonly string _selectionProperty;
    private INotifyPropertyChanged? _page;

    private ListOrDetailsSwitcher(UserControl view, ScrollViewer body, Visual place, string selectionProperty)
    {
        _view = view;
        _body = body;
        _place = place;
        _selectionProperty = selectionProperty;
        view.DataContextChanged += (_, _) => Watch(view.DataContext as INotifyPropertyChanged);
        Watch(view.DataContext as INotifyPropertyChanged);
    }

    /// <param name="selectionProperty">The page's property that turns true when an item is picked.</param>
    public static void Attach(UserControl view, ScrollViewer body, Visual place, string selectionProperty) =>
        _ = new ListOrDetailsSwitcher(view, body, place, selectionProperty);

    private void Watch(INotifyPropertyChanged? page)
    {
        if (_page is not null)
        {
            _page.PropertyChanged -= OnPagePropertyChanged;
        }

        _page = page;
        if (_page is not null)
        {
            _page.PropertyChanged += OnPagePropertyChanged;
        }
    }

    private void OnPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == _selectionProperty && _view.IsVisible)
        {
            // After the layout pass, when the swapped card has its size.
            Dispatcher.UIThread.Post(ScrollToPlace, DispatcherPriority.Loaded);
        }
    }

    private void ScrollToPlace()
    {
        if (_body.Content is Visual content && _place.TranslatePoint(default, content) is { } top && top.Y < _body.Offset.Y)
        {
            _body.Offset = _body.Offset.WithY(top.Y);
        }
    }
}
