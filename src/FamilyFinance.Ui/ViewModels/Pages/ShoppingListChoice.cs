using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Shopping;

namespace FamilyFinance.Ui.ViewModels.Pages;

public sealed class ShoppingListChoice(ShoppingListView view, string? ownerName, IReadOnlyList<MemberOption> members)
{
    public ShoppingListView View { get; } = view;

    public IReadOnlyList<MemberOption> Members { get; } = members;

    public Guid Id => View.Id;

    public string Label => (ownerName is null ? View.Name : $"{View.Name} · {ownerName}") + (View.ToBuy > 0 ? $" ({View.ToBuy})" : string.Empty);

    public override string ToString() => Label;
}
