using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Shopping;

namespace FamilyFinance.Ui.ViewModels.Pages;

public sealed partial class ShoppingItemRow : ObservableObject
{
    private readonly Func<ShoppingItemRow, Task> _toggle;
    private readonly Func<ShoppingItemRow, Task> _remove;
    private bool _isTaken;

    public ShoppingItemRow(
        ShoppingItemView item,
        Func<ShoppingItemRow, Task> toggle,
        Func<ShoppingItemRow, Task> remove,
        IReadOnlyList<ShoppingGroupView> groups,
        Func<ShoppingItemRow, Guid?, Task> move)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(groups);
        Id = item.Id;
        Text = item.Text;
        Quantity = item.Quantity;
        IsLinked = item.ProductId is not null;
        GroupId = item.GroupId;
        AddedAt = item.AddedAt;
        _isTaken = item.IsTaken;
        _toggle = toggle;
        _remove = remove;
        var inKnownGroup = groups.Any(g => g.Id == item.GroupId);
        Moves = groups.Count == 0
            ? []
            : [.. groups.Select(g => new GroupMove(g.Name, g.Id == item.GroupId, () => move(this, g.Id))),
               new GroupMove(ShoppingListLayout.OtherTitle, !inKnownGroup, () => move(this, null))];
    }

    public Guid Id { get; }

    public string Text { get; }

    public string? Quantity { get; }

    public bool HasQuantity => Quantity is not null;

    /// <summary>Known from the receipts, so its prices can be compared.</summary>
    public bool IsLinked { get; }

    public Guid? GroupId { get; }

    public DateTimeOffset AddedAt { get; }

    /// <summary>Where it can be put: each group, then "Други". Empty while there are no groups.</summary>
    public IReadOnlyList<GroupMove> Moves { get; }

    public bool CanMove => Moves.Count > 0;

    public bool IsTaken
    {
        get => _isTaken;
        set
        {
            if (SetProperty(ref _isTaken, value))
            {
                _ = _toggle(this);
            }
        }
    }

    [RelayCommand]
    private Task RemoveAsync() => _remove(this);
}
