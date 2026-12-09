using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Shopping;

namespace FamilyFinance.Application.Shopping;

public sealed record ShoppingItemView(Guid Id, string Text, string? Quantity, bool IsTaken, Guid? ProductId, Guid? GroupId = null, DateTimeOffset AddedAt = default);

/// <param name="SharedWith">Members invited to a personal list.</param>
public sealed record ShoppingListView(Guid Id, string Name, Ownership Owner, IReadOnlyList<Guid> SharedWith, IReadOnlyList<ShoppingItemView> Items)
{
    public int ToBuy => Items.Count(i => !i.IsTaken);
}

/// <summary>Shopping lists: the family's shared ones and personal ones with invitations.</summary>
public sealed class ShoppingListService(IShoppingListRepository lists, IProductRepository products, IShoppingGroupRepository groups, IUnitOfWork unitOfWork, TimeProvider time)
{
    /// <summary>The lists the viewed person may see: all, shared only, or shared + own + invited.</summary>
    public async Task<IReadOnlyList<ShoppingListView>> ListAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var all = await lists.ListAsync(cancellationToken).ConfigureAwait(false);
        return [.. all
            .Where(l => filter.Kind switch
            {
                OwnerFilterKind.Everyone => true,
                OwnerFilterKind.SharedOnly => l.Owner.IsShared,
                _ => l.IsVisibleTo(filter.MemberId!.Value),
            })
            .OrderBy(l => !l.Owner.IsShared)
            .ThenBy(l => l.CreatedAt)
            .Select(View)];
    }

    public async Task<Guid> CreateAsync(string name, Ownership owner, CancellationToken cancellationToken)
    {
        var list = new ShoppingList(Guid.NewGuid(), name, owner, time.GetUtcNow());
        lists.Add(list);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return list.Id;
    }

    public Task RenameAsync(Guid listId, string name, CancellationToken cancellationToken) =>
        ChangeAsync(listId, l => l.Rename(name), cancellationToken);

    public async Task DeleteAsync(Guid listId, CancellationToken cancellationToken)
    {
        lists.Remove(await GetAsync(listId, cancellationToken).ConfigureAwait(false));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds a line; a text that names a known product (or one of its receipt names) is linked to it, and a thing that
    /// was put in a group before goes in that group again.
    /// </summary>
    public async Task<Guid> AddItemAsync(Guid listId, string text, string? quantity, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var list = await GetAsync(listId, cancellationToken).ConfigureAwait(false);
        var wanted = text.Trim();
        var product = (await products.ListAsync(cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(p => Same(p.Name, wanted) || p.Aliases.Any(a => Same(a, wanted)));
        var group = (await groups.ChoiceAsync(ShoppingGroupChoice.KeyOf(wanted), cancellationToken).ConfigureAwait(false))?.GroupId;
        var item = list.AddItem(Guid.NewGuid(), wanted, quantity, product?.Id, time.GetUtcNow(), group);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return item.Id;
    }

    /// <summary>
    /// Puts an item in a group (null: among "Други"). On a shared list this is remembered for the next time the same
    /// thing is added to any list; a personal list's items are not remembered, so their names stay with their owner.
    /// </summary>
    public async Task SetGroupAsync(Guid listId, Guid itemId, Guid? groupId, CancellationToken cancellationToken)
    {
        var list = await GetAsync(listId, cancellationToken).ConfigureAwait(false);
        var item = list.PutInGroup(itemId, groupId);
        if (list.Owner.IsShared)
        {
            var key = ShoppingGroupChoice.KeyOf(item.Text);
            var choice = await groups.ChoiceAsync(key, cancellationToken).ConfigureAwait(false);
            switch (choice, groupId)
            {
                case (null, { } id):
                    groups.Add(new ShoppingGroupChoice(item.Text, id));
                    break;
                case ({ } known, { } id):
                    known.MoveTo(id);
                    break;
                case ({ } known, null):
                    groups.Remove(known);
                    break;
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task SetTakenAsync(Guid listId, Guid itemId, bool taken, CancellationToken cancellationToken) =>
        ChangeAsync(listId, l =>
        {
            if (taken)
            {
                l.MarkTaken(itemId, time.GetUtcNow());
            }
            else
            {
                l.MarkNotTaken(itemId);
            }
        }, cancellationToken);

    public Task RemoveItemAsync(Guid listId, Guid itemId, CancellationToken cancellationToken) =>
        ChangeAsync(listId, l => l.RemoveItem(itemId), cancellationToken);

    public Task ClearTakenAsync(Guid listId, CancellationToken cancellationToken) =>
        ChangeAsync(listId, l => l.ClearTaken(), cancellationToken);

    public Task SetInvitedAsync(Guid listId, Guid memberId, bool invited, CancellationToken cancellationToken) =>
        ChangeAsync(listId, l =>
        {
            if (invited)
            {
                l.InviteMember(memberId);
            }
            else
            {
                l.WithdrawInvitation(memberId);
            }
        }, cancellationToken);

    /// <summary>Product names for typing suggestions, most familiar first.</summary>
    public async Task<IReadOnlyList<string>> ProductNamesAsync(CancellationToken cancellationToken) =>
        [.. (await products.ListAsync(cancellationToken).ConfigureAwait(false)).Select(p => p.Name).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCulture)];

    private async Task ChangeAsync(Guid listId, Action<ShoppingList> change, CancellationToken cancellationToken)
    {
        change(await GetAsync(listId, cancellationToken).ConfigureAwait(false));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<ShoppingList> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await lists.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Shopping list", id);

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b, StringComparison.OrdinalIgnoreCase);

    private static ShoppingListView View(ShoppingList l) =>
        new(l.Id, l.Name, l.Owner, l.SharedWith, [.. l.Items.Select(i => new ShoppingItemView(i.Id, i.Text, i.Quantity, i.IsTaken, i.ProductId, i.GroupId, i.AddedAt))]);
}
