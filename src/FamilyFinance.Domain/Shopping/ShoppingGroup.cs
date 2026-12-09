using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Shopping;

/// <summary>
/// A part of the shop ("Плодове и зеленчуци", "Млечни"): the family's lists show their items by these groups, in this
/// order, so the shop can be walked through once. Common to all lists.
/// </summary>
public sealed class ShoppingGroup : Entity
{
    public ShoppingGroup(Guid id, string name, int order)
        : base(id)
    {
        Name = Guard.NotBlank(name, nameof(name)).Trim();
        Order = order;
    }

    private ShoppingGroup()
    {
        Name = string.Empty;
    }

    public string Name { get; private set; }

    /// <summary>Where it comes in the shop: smaller first.</summary>
    public int Order { get; private set; }

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name)).Trim();

    public void PlaceAt(int order) => Order = order;
}

/// <summary>
/// Which group a thing to buy went in last time, so the same thing goes there again by itself. Keyed by the text as
/// written, ignoring case and extra spaces.
/// </summary>
public sealed class ShoppingGroupChoice
{
    public ShoppingGroupChoice(string text, Guid groupId)
    {
        Key = KeyOf(text);
        GroupId = groupId;
    }

    private ShoppingGroupChoice()
    {
        Key = string.Empty;
    }

    public string Key { get; private init; }

    public Guid GroupId { get; private set; }

    public void MoveTo(Guid groupId) => GroupId = groupId;

    /// <summary>"  Прясно   мляко " and "прясно мляко" are the same thing.</summary>
    public static string KeyOf(string text) =>
        string.Join(' ', Guard.NotBlank(text, nameof(text)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
