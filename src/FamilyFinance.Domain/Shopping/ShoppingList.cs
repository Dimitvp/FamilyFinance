using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Shopping;

/// <summary>
/// A list of things to buy. A shared list belongs to the whole family; a personal one is seen only by its owner
/// and by the members the owner invited (the invitation can be withdrawn).
/// </summary>
public sealed class ShoppingList : Entity
{
    private readonly List<ShoppingItem> _items = [];
    private List<Guid> _sharedWith = [];

    public ShoppingList(Guid id, string name, Ownership owner, DateTimeOffset createdAt)
        : base(id)
    {
        Name = Guard.NotBlank(name, nameof(name)).Trim();
        Owner = owner;
        CreatedAt = createdAt;
    }

    private ShoppingList()
    {
        Name = string.Empty;
        Owner = Ownership.Shared;
    }

    public string Name { get; private set; }

    public Ownership Owner { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Members invited to a personal list.</summary>
    public IReadOnlyList<Guid> SharedWith => _sharedWith;

    /// <summary>Not yet taken first (in the order added), then the taken ones.</summary>
    public IReadOnlyList<ShoppingItem> Items => [.. _items.OrderBy(i => i.IsTaken).ThenBy(i => i.AddedAt)];

    public bool IsVisibleTo(Guid memberId) => Owner.IsShared || Owner.MemberId == memberId || _sharedWith.Contains(memberId);

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name)).Trim();

    public void InviteMember(Guid memberId)
    {
        if (Owner.IsShared)
        {
            throw new DomainException("Общият списък се вижда от всички; покани се правят само към личен списък.");
        }

        if (Owner.MemberId == memberId)
        {
            throw new DomainException("Собственикът вижда списъка си и без покана.");
        }

        if (!_sharedWith.Contains(memberId))
        {
            _sharedWith = [.. _sharedWith, memberId];
        }
    }

    public void WithdrawInvitation(Guid memberId) => _sharedWith = [.. _sharedWith.Where(m => m != memberId)];

    public ShoppingItem AddItem(Guid id, string text, string? quantity, Guid? productId, DateTimeOffset addedAt, Guid? groupId = null)
    {
        var item = new ShoppingItem(id, text, quantity, productId, addedAt) { GroupId = groupId };
        _items.Add(item);
        return item;
    }

    /// <summary>Puts an item in a part of the shop, or among the rest (null).</summary>
    public ShoppingItem PutInGroup(Guid itemId, Guid? groupId)
    {
        var item = Item(itemId);
        item.GroupId = groupId;
        return item;
    }

    /// <summary>The group is gone: its items go among the rest.</summary>
    public void LeaveGroup(Guid groupId)
    {
        foreach (var item in _items.Where(i => i.GroupId == groupId))
        {
            item.GroupId = null;
        }
    }

    public void RemoveItem(Guid itemId) => _items.Remove(Item(itemId));

    public void MarkTaken(Guid itemId, DateTimeOffset at) => Item(itemId).MarkTaken(at);

    public void MarkNotTaken(Guid itemId) => Item(itemId).MarkNotTaken();

    /// <summary>After the shop: what was taken leaves the list.</summary>
    public int ClearTaken() => _items.RemoveAll(i => i.IsTaken);

    private ShoppingItem Item(Guid itemId) =>
        _items.Find(i => i.Id == itemId) ?? throw new DomainException("Няма такъв артикул в списъка.");
}

/// <summary>One thing to buy, optionally linked to a product from the receipts (for prices).</summary>
public sealed class ShoppingItem : Entity
{
    internal ShoppingItem(Guid id, string text, string? quantity, Guid? productId, DateTimeOffset addedAt)
        : base(id)
    {
        Text = Guard.NotBlank(text, nameof(text)).Trim();
        Quantity = string.IsNullOrWhiteSpace(quantity) ? null : quantity.Trim();
        ProductId = productId;
        AddedAt = addedAt;
    }

    private ShoppingItem()
    {
        Text = string.Empty;
    }

    public string Text { get; private set; }

    /// <summary>As written: "2", "1 кг", "голям".</summary>
    public string? Quantity { get; private set; }

    public Guid? ProductId { get; private set; }

    /// <summary>The part of the shop it is in; null while nobody has sorted it (shown among "Други").</summary>
    public Guid? GroupId { get; internal set; }

    public DateTimeOffset AddedAt { get; private set; }

    /// <summary>When it was put in the basket; null while still to buy.</summary>
    public DateTimeOffset? TakenAt { get; private set; }

    public bool IsTaken => TakenAt is not null;

    internal void MarkTaken(DateTimeOffset at) => TakenAt ??= at;

    internal void MarkNotTaken() => TakenAt = null;
}
