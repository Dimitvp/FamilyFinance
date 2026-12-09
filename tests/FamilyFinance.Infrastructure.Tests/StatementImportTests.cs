using FamilyFinance.Application.Import.Statements;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>An invented Revolut account: some payments entered by hand a few days off, some missing.</summary>
public sealed class StatementImportTests : IAsyncLifetime
{
    private const string Product = "Personal Account (EUR)";
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _revolut = null!;
    private Account _bank = null!;
    private Category _food = null!;
    private Category _gifts = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _revolut = new Account(Guid.NewGuid(), "Revolut", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(50m));
        _bank = new Account(Guid.NewGuid(), "Банка", AccountType.BankCurrent, Currency.Eur, Ownership.Shared, Money.Eur(1000m));
        _food = new Category(Guid.NewGuid(), "Храна", CategoryKind.Expense);
        _gifts = new Category(Guid.NewGuid(), "Подаръци", CategoryKind.Income);
        _db.AddRange(_revolut, _bank, _food, _gifts);
        _db.Transactions.AddRange(
            Imported(Transaction.Expense(Guid.NewGuid(), At(4, 1), Money.Eur(3.25m), _revolut.Id, _food.Id, Ownership.Shared, "BILLA")),
            Transaction.Transfer(Guid.NewGuid(), At(4, 3), Money.Eur(40m), _bank.Id, _revolut.Id, Ownership.Shared));
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    /// <summary>Records brought in from Money Manager carry its reference; they still count as already entered.</summary>
    private static Transaction Imported(Transaction t)
    {
        t.MarkImported("mm:" + Guid.NewGuid().ToString("N"));
        return t;
    }

    private static DateTimeOffset At(int month, int day) => new(2026, month, day, 18, 0, 0, TimeSpan.FromHours(3));

    private static StatementRow Row(int line, int month, int day, string description, string category, decimal amount) =>
        new(Product, "EUR", line, new DateOnly(2026, month, day), description, category, amount, 0m);

    private const string Prefix = StatementImportService.RevolutPrefix;

    private StatementImportService Service() => new(
        new TransactionRepository(_db), new AccountRepository(_db), new CategoryRepository(_db), TimeZoneInfo.Utc, _db, new FamilyFinance.Application.Currencies.BaseCurrency());

    private static readonly StatementRow[] Statement =
    [
        Row(1, 3, 20, "Coffee", "Merchant", -2.00m),          // before the first record: the balance has it
        Row(2, 4, 5, "BILLA", "Merchant", -3.25m),            // entered by hand on 01.04
        Row(3, 4, 3, "Top-up by *1234", "Top up", 40m),       // the transfer from the bank
        Row(4, 5, 2, "BILLA", "Merchant", -7.10m),            // new: learned to be food
        Row(5, 5, 3, "Top-up by *1234", "Top up", 20m),       // new: top-ups come from the bank
        Row(6, 5, 4, "Transfer from Auntie", "Others", 70m),  // new: nothing to learn from
        Row(7, 5, 5, "Parking", "Merchant", -1.13m),
        Row(8, 5, 5, "Parking", "Merchant", -1.13m),          // the same twice on one day is two payments
    ];

    [Fact]
    public async Task Preview_RecognisesHandEntries_SkipsOlderRows_AndSuggestsWhatTheNewAre()
    {
        var preview = await Service().PreviewAsync(Statement, _revolut.Id, Prefix, default);

        Assert.Equal(new DateOnly(2026, 4, 1), preview.FirstRecord);
        Assert.Equal(
            [StatementRowStatus.BeforeFirstRecord, StatementRowStatus.AlreadyRecorded, StatementRowStatus.AlreadyRecorded,
             StatementRowStatus.New, StatementRowStatus.New, StatementRowStatus.New, StatementRowStatus.New, StatementRowStatus.New],
            preview.Rows.Select(r => r.Status));
        Assert.Equal("въведено 01.04 (−4 дни) „BILLA“", preview.Rows[1].Note);
        Assert.Equal(_food.Id, preview.Rows[3].Suggested?.Id);
        Assert.Equal((_bank.Id, true), (preview.Rows[4].Suggested!.Id, preview.Rows[4].Suggested!.IsTransfer));
        Assert.Null(preview.Rows[5].Suggested);
        Assert.Contains(preview.IncomeChoices, c => c.Id == _gifts.Id);
        Assert.DoesNotContain(preview.ExpenseChoices, c => c.Id == _revolut.Id);
    }

    [Fact]
    public async Task Import_AddsTheChosenRows_OnceEvenWhenRunAgain()
    {
        var preview = await Service().PreviewAsync(Statement, _revolut.Id, Prefix, default);
        var food = new StatementChoice(_food.Id, "Храна", false);
        var chosen = preview.Rows.Where(r => r.Status == StatementRowStatus.New)
            .Select(r => (r.Row, r.Suggested ?? (r.Row.Amount < 0m ? food : new StatementChoice(_gifts.Id, "Подаръци", false))))
            .ToList();

        Assert.Equal(5, await Service().ImportAsync(_revolut.Id, Prefix, chosen, default));
        Assert.Equal(0, await Service().ImportAsync(_revolut.Id, Prefix, chosen, default));

        var again = await Service().PreviewAsync(Statement, _revolut.Id, Prefix, default);
        Assert.All(again.Rows.Skip(1), r => Assert.Equal(StatementRowStatus.AlreadyRecorded, r.Status));
        var topUp = await _db.Transactions.SingleAsync(t => t.Kind == TransactionKind.Transfer && t.Amount.Amount == 20m);
        Assert.Equal((_bank.Id, _revolut.Id), (topUp.AccountId, topUp.TargetAccountId));
        Assert.Equal(2, await _db.Transactions.CountAsync(t => t.Note == "Parking"));
        var gift = await _db.Transactions.SingleAsync(t => t.Amount.Amount == 70m);
        Assert.Equal((TransactionKind.Income, _gifts.Id), (gift.Kind, gift.CategoryId));
    }
}
