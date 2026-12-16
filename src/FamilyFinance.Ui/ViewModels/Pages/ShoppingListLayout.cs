using System.Globalization;
using FamilyFinance.Application.Shopping;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// How a shopping list is laid out: things still to buy before the taken ones, by name or in the order added, and cut
/// into the parts of the shop in the shop's order, with "Други" last. No state and no services, so it is tested alone.
/// </summary>
public static class ShoppingListLayout
{
    /// <summary>Things nobody has put in a group: last, as in the shop.</summary>
    public const string OtherTitle = "Други";

    private static readonly StringComparer ByName = StringComparer.Create(CultureInfo.GetCultureInfo("bg-BG"), ignoreCase: true);

    /// <summary>Not taken first; within that alphabetically when <paramref name="byName"/>, otherwise in the order added.</summary>
    public static IReadOnlyList<ShoppingItemRow> Order(IEnumerable<ShoppingItemRow> rows, bool byName) =>
        [.. rows
            .OrderBy(r => r.IsTaken)
            .ThenBy(r => byName ? r.Text : string.Empty, ByName)
            .ThenBy(r => r.AddedAt)];

    /// <summary>One section per group that has items, in the shop's order; without groups, one plain section.</summary>
    public static IEnumerable<ShoppingSection> Sections(IReadOnlyList<ShoppingItemRow> rows, IReadOnlyList<ShoppingGroupView> groups, IShoppingListViewStore store)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(store);
        return groups.Count == 0 ? Plain(rows, store) : Grouped(rows, groups, store);
    }

    private static IEnumerable<ShoppingSection> Plain(IReadOnlyList<ShoppingItemRow> rows, IShoppingListViewStore store)
    {
        if (rows.Count > 0)
        {
            yield return new ShoppingSection(null, null, rows, isOpen: true, store);
        }
    }

    private static IEnumerable<ShoppingSection> Grouped(IReadOnlyList<ShoppingItemRow> rows, IReadOnlyList<ShoppingGroupView> groups, IShoppingListViewStore store)
    {
        var known = groups.Select(g => g.Id).ToHashSet();
        var closed = store.ShoppingClosedGroups;
        foreach (var group in groups)
        {
            var inGroup = rows.Where(r => r.GroupId == group.Id).ToList();
            var key = group.Id.ToString("N");
            if (inGroup.Count > 0)
            {
                yield return new ShoppingSection(key, group.Name, inGroup, !closed.Contains(key), store);
            }
        }

        var rest = rows.Where(r => r.GroupId is not { } id || !known.Contains(id)).ToList();
        if (rest.Count > 0)
        {
            yield return new ShoppingSection(ShoppingSection.OtherKey, OtherTitle, rest, !closed.Contains(ShoppingSection.OtherKey), store);
        }
    }
}
