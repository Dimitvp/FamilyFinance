using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Views.Pages;

public sealed partial class ShoppingListView : UserControl
{
    public ShoppingListView() => InitializeComponent();

    private ShoppingListPageViewModel? Page => DataContext as ShoppingListPageViewModel;

    /// <summary>
    /// Enter (the phone keyboard's send key) adds the thing, like "+"; the field stays focused for the next one. When
    /// the suggestions are open, Enter first picks one (the box handles it) and the next Enter adds.
    /// </summary>
    private async void OnNewItemKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Page is not { } page)
        {
            return;
        }

        e.Handled = true;
        await page.AddItemCommand.ExecuteAsync(null);
        NewItemBox.Focus();
    }

    private async void OnNewGroupKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Page is { } page)
        {
            e.Handled = true;
            await page.GroupsEditor.AddCommand.ExecuteAsync(null);
        }
    }

    private async void OnGroupNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (sender as Control)?.DataContext is ShoppingGroupRow row)
        {
            e.Handled = true;
            await row.CommitCommand.ExecuteAsync(null);
        }
    }

    private async void OnGroupNameLostFocus(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ShoppingGroupRow row)
        {
            await row.CommitCommand.ExecuteAsync(null);
        }
    }
}
