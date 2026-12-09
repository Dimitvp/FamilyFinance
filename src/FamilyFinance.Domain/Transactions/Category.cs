using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Transactions;

public enum CategoryKind
{
    Expense,
    Income,
}

/// <summary>
/// Spending/income category. <see cref="BudgetGroup"/> maps it to a row in Стойне's ОПР/budget table,
/// so reports can be produced in his layout regardless of how granular the user's categories are.
/// </summary>
public sealed class Category : Entity
{
    public Category(Guid id, string name, CategoryKind kind, Guid? parentId = null, string? icon = null, BudgetGroup budgetGroup = BudgetGroup.Other)
        : base(id)
    {
        if (parentId == id)
        {
            throw new DomainException("A category cannot be its own parent.");
        }

        Name = Guard.NotBlank(name, nameof(name));
        Kind = kind;
        ParentId = parentId;
        Icon = icon;
        BudgetGroup = budgetGroup;
    }

    private Category()
    {
        Name = string.Empty;
    }

    public string Name { get; private set; }

    public CategoryKind Kind { get; private set; }

    public Guid? ParentId { get; private set; }

    /// <summary>Material icon name. Null or anything else (e.g. an emoji from Money Manager) lets the app pick one from the name.</summary>
    public string? Icon { get; private set; }

    /// <summary>Badge colour as #RRGGBB; null lets the app pick one from the category name.</summary>
    public string? Color { get; private set; }

    public bool IsTopLevel => ParentId is null;

    public BudgetGroup BudgetGroup { get; private set; }

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name));

    public void ChangeIcon(string? icon) => Icon = string.IsNullOrWhiteSpace(icon) ? null : icon.Trim();

    public void ChangeColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            Color = null;
            return;
        }

        var value = color.Trim();
        if (value.Length != 7 || value[0] != '#' || !value.AsSpan(1).ToString().All(Uri.IsHexDigit))
        {
            throw new DomainException($"Colour must look like #RRGGBB (was {color}).");
        }

        Color = value.ToUpperInvariant();
    }

    /// <summary>
    /// Makes this a subcategory of <paramref name="parent"/>, or a top-level category when null.
    /// Categories have two levels like Money Manager, and a subcategory keeps its parent's kind.
    /// </summary>
    public void MoveUnder(Category? parent)
    {
        if (parent is null)
        {
            ParentId = null;
            return;
        }

        if (parent.Id == Id)
        {
            throw new DomainException("Категорията не може да е подкатегория на себе си.");
        }

        if (!parent.IsTopLevel)
        {
            throw new DomainException("Подкатегория може да има само основна категория (две нива).");
        }

        if (parent.Kind != Kind)
        {
            throw new DomainException("Разходна категория не може да е под приходна и обратно.");
        }

        ParentId = parent.Id;
    }

    public void AssignBudgetGroup(BudgetGroup group) => BudgetGroup = group;
}

/// <summary>Rows of Стойне Василев's "Отчет за приходите и разходите" / "Месечен бюджет".</summary>
public enum BudgetGroup
{
    Other,
    Salary,
    Bonus,
    PassiveIncome,
    Utilities,
    LoanPayments,
    Food,
    Children,
    DailySpending,
    HomeMaintenance,
    FuelAndRepairs,
    CarMaintenance,
    CarTaxesAndInsurance,
    Clothes,
    HomeInsurance,
    Holidays,
    Entertainment,
    SportAndCosmetics,

    /// <summary>Income tax and social contributions withheld from pay (Стойне keeps them on their own row).</summary>
    TaxesAndContributions,

    /// <summary>Interest received on deposits, savings and cash at a broker — shown by year on the taxes page.</summary>
    Interest,
}
