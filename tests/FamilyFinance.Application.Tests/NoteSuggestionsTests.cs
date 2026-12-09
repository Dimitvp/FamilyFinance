using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Tests;

public sealed class NoteSuggestionsTests
{
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Health = Guid.NewGuid();

    private static DateTimeOffset Day(int d) => new(2026, 11, d, 12, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<NoteSuggestion> Known() => NoteSuggestions.FromHistory(
    [
        ("Фантастико", TransactionKind.Expense, Food, Day(1)),
        ("фантастико ", TransactionKind.Expense, Food, Day(3)),
        ("Фантастико", TransactionKind.Expense, Health, Day(2)),
        ("Бира от Фантастико", TransactionKind.Expense, Food, Day(4)),
        ("Аптека до Фантастико", TransactionKind.Expense, Health, Day(5)),
        ("Изплащане на лихва", TransactionKind.Income, null, Day(1)),
        (null, TransactionKind.Expense, Food, Day(1)),
    ]);

    [Fact]
    public void History_GroupsANoteIgnoringCaseAndSpaces_WithItsMostUsedCategory()
    {
        var fantastico = Known().Single(s => s.Note.Equals("фантастико", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(("фантастико", 3, Food), (fantastico.Note, fantastico.Uses, fantastico.CategoryId)); // latest spelling, 2 × food vs 1
    }

    [Fact]
    public void Match_SameKind_StartFirst_ThenWordStart_ThenMostUsed()
    {
        Assert.Equal(["фантастико", "Аптека до Фантастико", "Бира от Фантастико"], NoteSuggestions.Match(Known(), TransactionKind.Expense, "фант").Select(s => s.Note));
        Assert.Equal(["Изплащане на лихва"], NoteSuggestions.Match(Known(), TransactionKind.Income, "лих").Select(s => s.Note));
        Assert.Empty(NoteSuggestions.Match(Known(), TransactionKind.Income, "фант"));
        Assert.Empty(NoteSuggestions.Match(Known(), TransactionKind.Expense, " "));
    }
}
