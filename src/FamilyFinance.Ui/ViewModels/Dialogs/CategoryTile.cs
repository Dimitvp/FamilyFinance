using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Visuals;
using Material.Icons;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>One category in the editor's grid of icon tiles.</summary>
public sealed partial class CategoryTile : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public CategoryTile(Guid id, string name, string? parent, CategoryLook look, Action<CategoryTile> pick)
    {
        Id = id;
        Name = name;
        Parent = parent;
        var visual = CategoryVisuals.For(look.Icon, look.Color, parent is null ? name : $"{parent} {name}");
        Icon = visual.Icon;
        Color = visual.Color;
        PickCommand = new RelayCommand(() => pick(this));
    }

    public Guid Id { get; }

    public string Name { get; }

    public string? Parent { get; }

    public bool HasParent => Parent is not null;

    public MaterialIconKind Icon { get; }

    public string Color { get; }

    public IRelayCommand PickCommand { get; }

    internal void Select(bool selected) => IsSelected = selected;
}
