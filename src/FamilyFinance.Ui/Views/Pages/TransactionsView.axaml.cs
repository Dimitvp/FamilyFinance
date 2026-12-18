using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Views.Pages;

public sealed partial class TransactionsView : UserControl
{
    private TopLevel? _topLevel;

    public TransactionsView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        _topLevel?.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _topLevel?.RemoveHandler(KeyDownEvent, OnWindowKeyDown);
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>How close to the end of the list (in pixels) the next records are drawn, before the person gets there.</summary>
    private const double DrawMoreBefore = 600;

    /// <summary>Scrolling near the end of what is drawn draws the next page of records.</summary>
    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (DataContext is TransactionsPageViewModel { HasMore: true } vm
            && Scroller.Offset.Y + Scroller.Viewport.Height >= Scroller.Extent.Height - DrawMoreBefore)
        {
            vm.ShowMoreCommand.Execute(null);
        }
    }

    /// <summary>Ctrl+F jumps to the search box; Esc in it clears the search.</summary>
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsFocused && DataContext is TransactionsPageViewModel vm)
        {
            vm.Search.ClearCommand.Execute(null);
            e.Handled = true;
        }
    }
}
