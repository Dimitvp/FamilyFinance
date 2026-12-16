using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Shopping;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>A group in the editor: its name is saved when the field is left or Enter is pressed.</summary>
public sealed partial class ShoppingGroupRow(
    ShoppingGroupView group,
    bool isFirst,
    bool isLast,
    Func<ShoppingGroupRow, Task> rename,
    Func<ShoppingGroupRow, int, Task> move,
    Func<ShoppingGroupRow, Task> delete) : ObservableObject
{
    [ObservableProperty] private string _name = group.Name;

    public Guid Id { get; } = group.Id;

    public bool CanMoveUp { get; } = !isFirst;

    public bool CanMoveDown { get; } = !isLast;

    [RelayCommand]
    private Task CommitAsync() =>
        string.IsNullOrWhiteSpace(Name) || Name.Trim() == group.Name ? Task.CompletedTask : rename(this);

    [RelayCommand]
    private Task UpAsync() => move(this, -1);

    [RelayCommand]
    private Task DownAsync() => move(this, +1);

    [RelayCommand]
    private Task DeleteAsync() => delete(this);
}
