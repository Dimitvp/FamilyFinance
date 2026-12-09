using ClosedXML.Excel;
using FamilyFinance.Application.Import;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Import;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class MoneyManagerImportTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = NewContext();
        await _db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Import_CreatesAccountsCategoriesAndTransactions()
    {
        var result = await ImportAsync(SampleExport());

        Assert.Equal(5, result.Imported);
        Assert.Equal(4, result.AccountsCreated);

        var food = await _db.Categories.SingleAsync(c => c.Name == "Food");
        Assert.Equal("🍜", food.Icon);
        Assert.Equal(BudgetGroup.Food, food.BudgetGroup);

        var lei = await _db.Accounts.SingleAsync(a => a.Name == "Cash Lei");
        Assert.Equal(Currency.Ron, lei.Currency);
        Assert.Equal(AccountType.Cash, lei.Type);

        var emergency = await _db.Accounts.SingleAsync(a => a.Name == "TBI bank авариен фонд");
        Assert.True(emergency.IsEmergencyFund);
    }

    [Fact]
    public async Task Import_ForeignCurrencyOnEuroCard_KeepsOriginalAmount()
    {
        await ImportAsync(SampleExport());

        var dinner = await _db.Transactions.SingleAsync(t => t.Note == "Вечеря в чужбина");
        Assert.Equal(Money.Eur(41.20m), dinner.Amount);
        Assert.Equal(new Money(205m, Currency.Ron), dinner.OriginalAmount);
    }

    [Fact]
    public async Task Import_BalanceCorrection_BecomesAdjustment()
    {
        await ImportAsync(SampleExport());

        Assert.Equal(1, await _db.Transactions.CountAsync(t => t.Kind == TransactionKind.BalanceAdjustment));
    }

    [Fact]
    public async Task Import_Twice_SkipsDuplicates()
    {
        await ImportAsync(SampleExport());
        _db.ChangeTracker.Clear();

        var second = await ImportAsync(SampleExport());

        Assert.Equal(0, second.Imported);
        Assert.Equal(5, second.SkippedAsDuplicate);
    }

    /// <summary>
    /// Runs against the user's real export when MM_EXPORT points to it. Skipped otherwise,
    /// so personal data never has to live in the repository.
    /// </summary>
    [Fact]
    public async Task Import_RealExport_WhenAvailable()
    {
        var path = Environment.GetEnvironmentVariable("MM_EXPORT");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return;
        }

        await using var file = File.OpenRead(path);
        var result = await ImportAsync(file);

        Assert.True(result.Imported > 0);
        Assert.Equal(result.Imported, await _db.Transactions.CountAsync());
    }

    private async Task<ImportResult> ImportAsync(Stream export)
    {
        var service = new MoneyManagerImportService(
            new ClosedXmlMoneyManagerReader(),
            new KeywordAccountTypeClassifier(["SXR8"]),
            new AccountRepository(_db),
            new CategoryRepository(_db),
            new TransactionRepository(_db),
            _db,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Sofia"), new FamilyFinance.Application.Currencies.BaseCurrency());
        return await service.ImportAsync(export, Ownership.Shared, CancellationToken.None);
    }

    private FinanceDbContext NewContext() =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);

    private static MemoryStream SampleExport()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Sheet1");
        string[] header = ["Date", "Account", "Category", "Subcategory", "Note", "EUR", "Income/Expense", "Tag", "Description", "Amount", "Currency", "Account"];
        for (var i = 0; i < header.Length; i++)
        {
            sheet.Cell(1, i + 1).Value = header[i];
        }

        object?[][] rows =
        [
            [new DateTime(2026, 3, 2, 8, 0, 0), "Revolut", "Modified Bal.", null, "Difference", 50.00, "Income", null, null, 50.00, "EUR", 50.00],
            [new DateTime(2026, 6, 10, 18, 20, 0), "Карта", "🍜 Food", null, "Магазин", 18.40, "Expense", null, null, 18.40, "EUR", 18.40],
            [new DateTime(2026, 6, 20, 20, 30, 0), "Карта", "🍜 Food", null, "Вечеря в чужбина", 41.20, "Expense", null, null, 205.00, "RON", 41.20],
            [new DateTime(2026, 6, 20, 20, 31, 0), "Cash Lei", "🍜 Food", null, "Бакшиш", 10.00, "Expense", null, null, 50.00, "RON", 50.00],
            [new DateTime(2026, 7, 1, 9, 0, 0), "TBI bank авариен фонд", "Revolut", null, "Трансфер", 1.00, "Transfer-Out", null, null, 1.00, "EUR", 1.00],
        ];

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 2, c + 1).Value = rows[r][c] switch
                {
                    null => Blank.Value,
                    DateTime d => d,
                    double n => n,
                    string s => s,
                    var other => other.ToString(),
                };
            }
        }

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }
}
