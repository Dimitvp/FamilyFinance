using System.Globalization;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Import;

public sealed record ParsedCategoryName(string Name, string? Icon);

/// <summary>Splits Money Manager names like "🍜 Food" into an icon ("🍜") and a name ("Food").</summary>
public static class CategoryNameParser
{
    public static ParsedCategoryName Parse(string raw)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raw);
        var text = raw.Trim();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        var icon = new System.Text.StringBuilder();

        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            if (!IsSymbol(element))
            {
                break;
            }

            icon.Append(element);
        }

        var name = text[icon.Length..].Trim();
        return name.Length == 0
            ? new ParsedCategoryName(text, null)
            : new ParsedCategoryName(name, icon.Length == 0 ? null : icon.ToString());
    }

    private static bool IsSymbol(string textElement)
    {
        var category = CharUnicodeInfo.GetUnicodeCategory(textElement, 0);
        return category is UnicodeCategory.OtherSymbol or UnicodeCategory.Surrogate or UnicodeCategory.NonSpacingMark
            || char.IsSurrogate(textElement[0]);
    }
}

/// <summary>Maps the user's categories to rows of Стойне's ОПР / monthly-budget table.</summary>
public static class BudgetGroupMapper
{
    private static readonly (string Keyword, BudgetGroup Group)[] Rules =
    [
        ("salary", BudgetGroup.Salary),
        ("bonus", BudgetGroup.Bonus),
        ("bills", BudgetGroup.Utilities),
        ("food", BudgetGroup.Food),
        ("готово", BudgetGroup.Food),
        ("kid", BudgetGroup.Children),
        ("car", BudgetGroup.FuelAndRepairs),
        ("transport", BudgetGroup.DailySpending),
        ("household", BudgetGroup.HomeMaintenance),
        ("градина", BudgetGroup.HomeMaintenance),
        ("apparel", BudgetGroup.Clothes),
        ("vacation", BudgetGroup.Holidays),
        ("social", BudgetGroup.Entertainment),
        ("culture", BudgetGroup.Entertainment),
        ("beer", BudgetGroup.Entertainment),
        ("alcohol", BudgetGroup.Entertainment),
        ("books", BudgetGroup.Entertainment),
        ("sport", BudgetGroup.SportAndCosmetics),
        ("health", BudgetGroup.SportAndCosmetics),
        ("insurance", BudgetGroup.HomeInsurance),
    ];

    public static BudgetGroup Map(string categoryName)
    {
        ArgumentNullException.ThrowIfNull(categoryName);
        foreach (var (keyword, group) in Rules)
        {
            if (categoryName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return group;
            }
        }

        return BudgetGroup.Other;
    }
}
