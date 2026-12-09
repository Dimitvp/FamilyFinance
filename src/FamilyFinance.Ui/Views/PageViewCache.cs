using Avalonia.Controls;
using Avalonia.Controls.Templates;
using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Views;

/// <summary>
/// Builds each page's view once and keeps it: going back to a page shows the view it already has instead of making
/// all its controls again, which on a phone took more than a second. Pages are single instances, so one view each.
/// </summary>
internal sealed class PageViewCache(IEnumerable<IDataTemplate> templates) : IDataTemplate
{
    private readonly Dictionary<PageViewModel, Control> _views = [];

    public bool Match(object? data) => data is PageViewModel;

    public Control? Build(object? param)
    {
        if (param is not PageViewModel page)
        {
            return null;
        }

        if (!_views.TryGetValue(page, out var view))
        {
            view = templates.FirstOrDefault(t => t != this && t.Match(page))?.Build(page)
                ?? new TextBlock { Text = $"Няма изглед за {page.GetType().Name}" };
            _views[page] = view;
        }

        return view;
    }
}
