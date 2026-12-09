using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Tests;

public sealed class QuickEntryTests
{
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Child = Guid.NewGuid();

    private static readonly CategoryOption[] Categories =
    [
        new(Food, "Храна", null, CategoryKind.Expense, CategoryLook.Auto),
        new(Guid.NewGuid(), "Супермаркет", Food, CategoryKind.Expense, CategoryLook.Auto),
        new(Child, "Дете", null, CategoryKind.Expense, CategoryLook.Auto),
        new(Guid.NewGuid(), "Детска градина", Child, CategoryKind.Expense, CategoryLook.Auto),
        new(Guid.NewGuid(), "Заведения", null, CategoryKind.Expense, CategoryLook.Auto),
        new(Guid.NewGuid(), "Заплата", null, CategoryKind.Income, CategoryLook.Auto),
    ];

    [Theory]
    [InlineData("12,50 храна лидл", 12.50, "Храна", "лидл")]
    [InlineData("лидл храна 12.50", 12.50, "Храна", "лидл")]
    [InlineData("9лв супер", 9, "Супермаркет", null)]
    [InlineData("90 градина за декември", 90, "Детска градина", "за декември")]
    [InlineData("4,20€ кафе", 4.20, null, "кафе")]
    public void AnExpenseLine_IsReadInAnyOrder(string text, double amount, string? category, string? note)
    {
        var entry = QuickEntryParser.Parse(text, Categories)!;

        Assert.Equal((decimal)amount, entry.Amount);
        Assert.Equal(TransactionKind.Expense, entry.Kind);
        Assert.Equal(category, entry.Category?.Name);
        Assert.Equal(note, entry.Note);
    }

    [Fact]
    public void APlus_MakesItIncome_AndLooksOnlyAtIncomeCategories()
    {
        var entry = QuickEntryParser.Parse("+2000 заплата", Categories)!;

        Assert.Equal((2000m, TransactionKind.Income, "Заплата"), (entry.Amount, entry.Kind, entry.Category?.Name));
        Assert.Null(QuickEntryParser.Parse("+50 храна", Categories)!.Category);
    }

    [Fact]
    public void AnExactName_WinsOverABeginning()
    {
        Assert.Equal("Дете", QuickEntryParser.Parse("15 дете", Categories)!.Category?.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("храна лидл")]
    [InlineData("0 храна")]
    [InlineData("-5 храна")]
    public void WithoutAPositiveAmount_ThereIsNothingToAdd(string text) =>
        Assert.Null(QuickEntryParser.Parse(text, Categories));

    [Fact]
    public void ShortWords_DoNotPickACategory()
    {
        Assert.Null(QuickEntryParser.Parse("3 за", Categories)!.Category);
    }
}
