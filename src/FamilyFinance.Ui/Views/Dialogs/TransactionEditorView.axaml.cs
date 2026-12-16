using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Views.Dialogs;

/// <summary>
/// Moving through the form like a calculator app: a new entry starts in the amount; Enter (the keyboard's „Напред“) goes
/// on to the category tiles on a phone, or to the note; a picked category goes on to the note. Nothing is required.
/// </summary>
public sealed partial class TransactionEditorView : UserControl
{
    private TransactionEditorViewModel? _editor;

    public TransactionEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow(DataContext as TransactionEditorViewModel);
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(StartInAmount, DispatcherPriority.Background);
    }

    private bool IsCompact => this.GetVisualAncestors().OfType<Grid>().Any(g => g.Classes.Contains("compact"));

    private void Follow(TransactionEditorViewModel? editor)
    {
        if (_editor is not null)
        {
            _editor.Categories.Picked -= OnCategoryPicked;
        }

        _editor = editor;
        if (_editor is not null)
        {
            _editor.Categories.Picked += OnCategoryPicked;
        }
    }

    /// <summary>A new entry: straight into the amount (the phone's keyboard opens with it).</summary>
    private void StartInAmount()
    {
        if (_editor is { IsEditing: false })
        {
            AmountBox.Focus();
        }
    }

    private void OnAmountKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _editor is null)
        {
            return;
        }

        e.Handled = true;
        if (IsCompact && _editor.NeedsCategory && _editor.Categories.Selected is null)
        {
            CategoryField.Focus(); // the keyboard goes; the tiles take its place
            _editor.Categories.IsPicking = true;
            CategoryTiles.BringIntoView();
            return;
        }

        NoteBox.Focus();
    }

    private void OnCategoryPicked(object? sender, EventArgs e)
    {
        if (IsCompact)
        {
            Dispatcher.UIThread.Post(() => NoteBox.Focus(), DispatcherPriority.Background);
        }
    }
}
