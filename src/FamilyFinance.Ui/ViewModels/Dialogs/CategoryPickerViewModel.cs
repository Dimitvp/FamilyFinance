using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// A category picked from a grid of icon tiles, like Money Manager: the income categories for an income, the expense
/// ones otherwise, each under its parent. On a phone the tiles open only from the category field (or after the
/// amount), so the form fits on the screen; a pick closes them. On a wide screen they are always shown.
/// </summary>
public sealed partial class CategoryPickerViewModel : ObservableObject
{
    private IReadOnlyList<CategoryOption> _all = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private CategoryTile? _selected;

    [ObservableProperty]
    private bool _isPicking;

    /// <summary>A tile was tapped: the view moves on to the next field.</summary>
    public event EventHandler? Picked;

    public ObservableCollection<CategoryTile> Tiles { get; } = [];

    public string Label => Selected is { } c ? (c.HasParent ? $"{c.Name} · {c.Parent}" : c.Name) : "Избери категория";

    /// <summary>All the family's categories; the tiles show those that fit <paramref name="kind"/>.</summary>
    public void Load(IReadOnlyList<CategoryOption> all, TransactionKind kind)
    {
        ArgumentNullException.ThrowIfNull(all);
        _all = all;
        Show(kind);
    }

    /// <summary>The tiles for a transaction of this kind; the selected one stays selected when it is among them.</summary>
    public void Show(TransactionKind kind)
    {
        var categoryKind = kind == TransactionKind.Income ? CategoryKind.Income : CategoryKind.Expense;
        var selectedId = Selected?.Id;
        var names = _all.ToDictionary(c => c.Id, c => c.Name);
        Tiles.Clear();
        foreach (var c in _all.Where(c => c.Kind == categoryKind).OrderBy(c => c.ParentId is null ? c.Name : names.GetValueOrDefault(c.ParentId.Value) + c.Name))
        {
            var parent = c.ParentId is { } p ? names.GetValueOrDefault(p) : null;
            Tiles.Add(new CategoryTile(c.Id, c.Name, parent, c.Look, Pick));
        }

        Select(selectedId);
    }

    /// <summary>Selects the tile of this category, or none when it is not shown.</summary>
    public void Select(Guid? id) => Selected = Tiles.FirstOrDefault(c => c.Id == id);

    [RelayCommand]
    private void Toggle() => IsPicking = !IsPicking;

    private void Pick(CategoryTile tile)
    {
        Selected = tile;
        IsPicking = false;
        Picked?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedChanged(CategoryTile? oldValue, CategoryTile? newValue)
    {
        oldValue?.Select(false);
        newValue?.Select(true);
    }
}
