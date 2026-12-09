using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Invented accounts and rates: a RON cash wallet and a euro card used in Romania.</summary>
public sealed class CurrencyTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Day = new(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(2));
    private static readonly Currency Ron = new("RON");
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Guid _food;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        var food = new Category(Guid.NewGuid(), "Храна", CategoryKind.Expense);
        _db.Categories.Add(food);
        await _db.SaveChangesAsync();
        _food = food.Id;
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private CurrencyService Currencies() => new(new CurrencyRateRepository(_db), new TransactionRepository(_db), _db, TimeProvider.System, new FamilyFinance.Application.Currencies.BaseCurrency());

    private TransactionService Transactions() => new(new TransactionRepository(_db), new AccountRepository(_db), new CategoryRepository(_db),
        new Storage.FileAttachmentStore(Path.Combine(Path.GetTempPath(), "ff-tests", Guid.NewGuid().ToString("N"))), new CurrencyRateRepository(_db), _db, new FamilyFinance.Application.Currencies.BaseCurrency(), new Sync.AttachmentCopies(_db, new Storage.FileAttachmentStore(Path.GetTempPath()), null, null, TimeProvider.System));

    private async Task<Guid> AccountAsync(string name, Currency currency)
    {
        var account = new Account(Guid.NewGuid(), name, AccountType.Cash, currency, Ownership.Shared, new Money(0m, currency));
        _db.Accounts.Add(account);
        await _db.SaveChangesAsync();
        return account.Id;
    }

    private TransactionInput Expense(Guid account, decimal amount, decimal? inEur = null, decimal? paid = null, string? paidIn = null) =>
        new(TransactionKind.Expense, Day, amount, account, null, null, _food, null, "Кауфланд Букурещ", null, inEur, paid, paidIn);

    private async Task<Transaction> StoredAsync(Guid id) => await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == id);

    [Fact]
    public async Task ForeignAccount_NeedsARate_OrTheEuroAmount_AndTheTypedAmountWins()
    {
        var lei = await AccountAsync("Cash Lei", Ron);

        await Assert.ThrowsAsync<DomainException>(() => Transactions().CreateAsync(Expense(lei, 100m), default));

        await Currencies().SaveAsync("ron", 5.09m, default);
        var byRate = await Transactions().CreateAsync(Expense(lei, 100m), default);
        var byBank = await Transactions().CreateAsync(Expense(lei, 100m, inEur: 19.71m), default);

        Assert.Equal(Money.Eur(19.65m), (await StoredAsync(byRate)).AmountInBaseCurrency); // 100 / 5.09
        Assert.Equal(Money.Eur(19.71m), (await StoredAsync(byBank)).AmountInBaseCurrency);
        var edit = await Transactions().GetForEditAsync(byBank, default);
        Assert.Equal(19.71m, edit.AmountInBase);
        await Transactions().UpdateAsync(byBank, edit with { Note = "поправка" }, default);
        Assert.Equal(Money.Eur(19.71m), (await StoredAsync(byBank)).AmountInBaseCurrency); // editing keeps the bank's amount
    }

    [Fact]
    public async Task EuroCardAbroad_KeepsWhatTheShopCharged()
    {
        var card = await AccountAsync("Карта", Currency.Eur);

        var id = await Transactions().CreateAsync(Expense(card, 23.61m, paid: 120m, paidIn: "RON"), default);

        var stored = await StoredAsync(id);
        Assert.Equal(Money.Eur(23.61m), stored.AmountInBaseCurrency);
        Assert.Equal(new Money(120m, Ron), stored.OriginalAmount);
        Assert.Equal(5.082592m, stored.ExchangeRate); // the bank's rate for this payment
        var edit = await Transactions().GetForEditAsync(id, default);
        Assert.Equal((120m, "RON"), (edit.PaidAmount, edit.PaidCurrency));
    }

    [Fact]
    public async Task Rates_AreListed_AndFillOnlyMissingEuroAmounts()
    {
        var lei = await AccountAsync("Cash Lei", Ron);
        var missing = Transaction.Expense(Guid.NewGuid(), Day, new Money(50m, Ron), lei, _food, Ownership.Shared);
        var known = Transaction.Expense(Guid.NewGuid(), Day, new Money(50m, Ron), lei, _food, Ownership.Shared);
        known.RecordBaseAmount(Money.Eur(9.90m));
        _db.Transactions.AddRange(missing, known);
        await _db.SaveChangesAsync();
        await Currencies().SaveAsync("RON", 5m, default);

        var view = Assert.Single(await Currencies().ListAsync(default));
        Assert.Equal(("RON", 5m, 1), (view.Code, view.UnitsPerBase, view.WithoutBaseAmount));

        Assert.Equal(1, await Currencies().FillMissingBaseAsync("RON", default));
        Assert.Equal(Money.Eur(10m), (await StoredAsync(missing.Id)).AmountInBaseCurrency);
        Assert.Equal(Money.Eur(9.90m), (await StoredAsync(known.Id)).AmountInBaseCurrency);

        await Currencies().SaveAsync("RON", 4.97m, default);
        Assert.Equal(4.97m, Assert.Single(await Currencies().ListAsync(default)).UnitsPerBase);
        await Assert.ThrowsAsync<DomainException>(() => Currencies().SaveAsync("EUR", 1m, default));
        await Currencies().DeleteAsync("RON", default);
        Assert.Empty(await Currencies().ListAsync(default));
    }
}

/// <summary>A household that counts in leva: rates and totals are against BGN, and the choice is locked once there are transactions.</summary>
public sealed class BaseCurrencyTests : IAsyncLifetime
{
    private readonly Microsoft.Data.Sqlite.SqliteConnection _connection = new("Data Source=:memory:");
    private readonly FamilyFinance.Application.Currencies.BaseCurrency _base = new();
    private Persistence.FinanceDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new Persistence.FinanceDbContext(new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Persistence.FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private FamilyFinance.Application.Currencies.BaseCurrencyService Service() =>
        new(new Persistence.HouseholdSettingsRepository(_db), new Persistence.TransactionRepository(_db), new Persistence.CurrencyRateRepository(_db), _db, _base);

    [Fact]
    public async Task Change_BeforeAnyTransaction_IsStored_AndDropsTheOldRates()
    {
        Assert.Equal("EUR", (await Service().LoadAsync(default)).Code);
        _db.CurrencyRates.Add(new FamilyFinance.Domain.Currencies.CurrencyRate(Guid.NewGuid(), new FamilyFinance.Domain.Common.Currency("RON"), 5.09m, default));
        await _db.SaveChangesAsync();

        await Service().ChangeAsync("bgn", default);

        Assert.Equal("BGN", _base.Code);
        Assert.Empty(_db.CurrencyRates);
        var fresh = new FamilyFinance.Application.Currencies.BaseCurrency();
        await new FamilyFinance.Application.Currencies.BaseCurrencyService(new Persistence.HouseholdSettingsRepository(_db), new Persistence.TransactionRepository(_db), new Persistence.CurrencyRateRepository(_db), _db, fresh).LoadAsync(default);
        Assert.Equal("BGN", fresh.Code);
    }

    [Fact]
    public async Task Change_AfterTransactions_IsRefused()
    {
        var bgn = new FamilyFinance.Domain.Common.Currency("BGN");
        var account = new FamilyFinance.Domain.Accounts.Account(Guid.NewGuid(), "Сметка", FamilyFinance.Domain.Accounts.AccountType.Cash, FamilyFinance.Domain.Common.Currency.Eur,
            FamilyFinance.Domain.Household.Ownership.Shared, FamilyFinance.Domain.Common.Money.Eur(0m));
        _db.Accounts.Add(account);
        _db.Transactions.Add(FamilyFinance.Domain.Transactions.Transaction.Adjustment(Guid.NewGuid(), DateTimeOffset.UtcNow, FamilyFinance.Domain.Common.Money.Eur(5m), account.Id,
            FamilyFinance.Domain.Household.Ownership.Shared, null));
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<FamilyFinance.Domain.Common.DomainException>(() => Service().ChangeAsync(bgn.Code, default));
        Assert.Equal("EUR", _base.Code);
    }

    [Fact]
    public void Rates_ConvertToTheBaseCurrency()
    {
        var bgn = new FamilyFinance.Domain.Common.Currency("BGN");
        var rates = new FamilyFinance.Application.Currencies.CurrencyRates(bgn,
            [new FamilyFinance.Domain.Currencies.CurrencyRate(Guid.NewGuid(), FamilyFinance.Domain.Common.Currency.Eur, 0.5113m, default)]);

        Assert.Equal(new FamilyFinance.Domain.Common.Money(195.58m, bgn), rates.ToBase(FamilyFinance.Domain.Common.Money.Eur(100m)));
        Assert.Equal(new FamilyFinance.Domain.Common.Money(10m, bgn), rates.ToBase(new FamilyFinance.Domain.Common.Money(10m, bgn)));
    }
}
