using CommunityToolkit.Mvvm.Input;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>One choice in an item's "put in group" menu.</summary>
public sealed partial class GroupMove(string name, bool isCurrent, Func<Task> move)
{
    public string Name { get; } = name;

    public bool IsCurrent { get; } = isCurrent;

    public string Label => IsCurrent ? $"✓ {Name}" : Name;

    [RelayCommand]
    private Task MoveAsync() => move();
}
