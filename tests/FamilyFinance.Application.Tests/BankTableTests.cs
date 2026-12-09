using FamilyFinance.Application.Import.Statements;

namespace FamilyFinance.Application.Tests;

/// <summary>Reading any bank's table: CSV, numbers and dates as banks write them, the first guess of the columns.</summary>
public sealed class BankTableTests
{
    // An invented Bulgarian-bank export: a title line, ";" separated, debit/credit columns, decimal comma.
    private const string BankCsv =
        "Извлечение по сметка;;;;\n" +
        "Дата;Основание;Контрагент;Дебит;Кредит;Валута\n" +
        "02.11.2026;Плащане с карта;\"Магазин; Център\";12,50;;BGN\n" +
        "05.11.2026;Заплата;Работодател ООД;;1 850,00;BGN\n" +
        "07.11.2026;Такса;Банката;1,20;;BGN\n" +
        "Общо;;;13,70;1 850,00;\n";

    [Fact]
    public void Csv_DetectsTheDelimiter_AndKeepsQuotedDelimiters()
    {
        var table = CsvTable.Parse(BankCsv);

        Assert.Equal(';', CsvTable.DetectDelimiter(BankCsv));
        Assert.Equal("Магазин; Център", table[2][2]);
        Assert.Equal(6, table[1].Count);
    }

    [Theory]
    [InlineData("1 234,56", 1234.56)]
    [InlineData("-1,234.56", -1234.56)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("(12.00)", -12.00)]
    [InlineData("12,50 лв.", 12.50)]
    [InlineData("-€6.50", -6.50)]
    [InlineData("1,234", 1234)]
    [InlineData("0,5", 0.5)]
    public void Number_ReadsBothDecimalSeparators(string text, double expected) =>
        Assert.Equal((decimal)expected, CellValues.Number(text));

    [Fact]
    public void DateFormat_PrefersDayBeforeMonth_WhenBothFit() =>
        Assert.Equal("dd/MM/yyyy", CellValues.DateFormatOf(["02/11/2026", "05/11/2026"]));

    [Fact]
    public void DateFormat_FallsBackToMonthFirst_WhenTheDayIsAbove12() =>
        Assert.Equal("MM/dd/yyyy", CellValues.DateFormatOf(["11/02/2026", "11/25/2026"]));

    [Fact]
    public void Guess_FindsHeaderDateDebitCreditDescriptionAndCurrency()
    {
        var table = CsvTable.Parse(BankCsv);

        var guess = ColumnGuess.Guess(table, "EUR")!;

        Assert.Equal(1, guess.HeaderRow);
        Assert.Equal((0, "dd.MM.yyyy"), (guess.Date, guess.DateFormat));
        Assert.Null(guess.Amount);
        Assert.Equal((4, 3), (guess.MoneyIn, guess.MoneyOut));
        Assert.Equal([1, 2], guess.Description);
        Assert.Equal(5, guess.Currency);
    }

    [Fact]
    public void MappedFormat_ReadsTheMovements_AndSkipsTheTotal()
    {
        var table = CsvTable.Parse(BankCsv);
        var guess = ColumnGuess.Guess(table, "EUR")!;
        var format = new MappedStatementFormat("ДСК", MappedStatementFormat.SignatureOf(table[guess.HeaderRow]), guess);

        var rows = format.Read(table);

        Assert.True(format.Matches(table));
        Assert.Equal(
            [(new DateOnly(2026, 11, 2), -12.50m, "Плащане с карта · Магазин; Център"), (new DateOnly(2026, 11, 5), 1850m, "Заплата · Работодател ООД"), (new DateOnly(2026, 11, 7), -1.20m, "Такса · Банката")],
            rows.Select(r => (r.Date, r.Amount, r.Description)));
        Assert.All(rows, r => Assert.Equal(("ДСК (BGN)", "BGN"), (r.Product, r.Currency)));
    }

    [Fact]
    public void MappedFormat_DoesNotMatchAnotherBanksHeader()
    {
        var table = CsvTable.Parse(BankCsv);
        var other = CsvTable.Parse("Date,Description,Amount\n2026-11-02,Coffee,-3.20\n");
        var guess = ColumnGuess.Guess(table, "EUR")!;

        Assert.False(new MappedStatementFormat("ДСК", MappedStatementFormat.SignatureOf(table[1]), guess).Matches(other));
    }

    [Fact]
    public void Guess_OneSignedAmountColumn()
    {
        var guess = ColumnGuess.Guess(CsvTable.Parse("Date,Description,Amount,Currency\n2026-11-02,Coffee,-3.20,EUR\n2026-11-03,Refund,5.00,EUR\n"), "EUR")!;

        Assert.Equal((0, "yyyy-MM-dd", 2, (int?)null), (guess.Date, guess.DateFormat, guess.Amount!.Value, guess.MoneyIn));
        Assert.Equal([1], guess.Description);
    }
}
