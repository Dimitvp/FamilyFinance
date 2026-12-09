using FamilyFinance.Application.Import.Statements;

namespace FamilyFinance.Application.Tests;

public sealed class RevolutStatementTests
{
    private static string[] R(params string[] cells) => cells;

    // Layout of Revolut's consolidated statement; descriptions and amounts are made up.
    internal static readonly IReadOnlyList<IReadOnlyList<string>> Sample =
    [
        R("Current Accounts Summaries", "", "", ""),
        R("Personal Account (EUR)", "", "", ""),
        R("Opening balance", "€35.98", "", ""),
        R("Current Accounts Transaction Statements", "", "", ""),
        R("Personal Account (EUR)", "", "", ""),
        R("Transaction statement", "", "", ""),
        R("Date", "Description", "Category", "Money in/out", "Balance", "Tax withheld", "Other taxes", "Fees"),
        R("Jan 2, 2026", "Top-up by *1234", "Top up", "€20.00", "€55.98", "€0.00", "€0.00", "€0.00"),
        R("Jan 11, 2026", "Coffee shop", "Merchant", "-€1,006.50", "€49.48", "€0.00", "€0.00", "€0.25"),
        R("Total", "", "", "€-986.50"),
        R("---------", "", "", ""),
        R("Savings Accounts Transaction Statements", "", "", ""),
        R("Instant Access Savings  (EUR)", "", "", ""),
        R("Transaction statement (only interest receipt)", "", "", ""),
        R("Date", "Description", "Gross interest", "Net interest"),
        R("Feb 1, 2026", "Interest", "€0.02", "€0.02"),
    ];

    [Fact]
    public void Parse_ReadsTheAccountsTables_AndSkipsSummariesTotalsAndOtherTables()
    {
        var rows = RevolutStatement.Parse(Sample);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(("Personal Account (EUR)", "EUR"), (r.Product, r.Currency)));
        Assert.Equal(new StatementRow("Personal Account (EUR)", "EUR", 8, new DateOnly(2026, 1, 2), "Top-up by *1234", "Top up", 20m, 0m), rows[0]);
        Assert.Equal((-1006.50m, 0.25m), (rows[1].Amount, rows[1].Fees));
    }

    [Theory]
    [InlineData("-€6.50", -6.50)]
    [InlineData("€1,234.56", 1234.56)]
    [InlineData("-RON 12.00", -12.00)]
    public void Amount_ReadsSignSymbolsAndThousands(string text, double expected) =>
        Assert.Equal((decimal)expected, RevolutStatement.Amount(text));
}
