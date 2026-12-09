using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Export;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class TaxYearServiceTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
        var broker = new Account(Guid.NewGuid(), "IBKR", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var xetra = new Instrument(Guid.NewGuid(), "SXR8.DE", "S&P 500", Currency.Eur, InstrumentType.Etf);
        var london = new Instrument(Guid.NewGuid(), "VUSA.L", "S&P 500", Currency.Eur, InstrumentType.Etf);
        db.AddRange(broker, xetra, london);
        db.Holdings.Add(Traded(broker.Id, xetra.Id, buy: 100m, sell: 150m)); // +50, exempt
        db.Holdings.Add(Traded(broker.Id, london.Id, buy: 100m, sell: 400m)); // +300, taxable
        var interest = new FamilyFinance.Domain.Transactions.Category(Guid.NewGuid(), "Лихва по спестовна", FamilyFinance.Domain.Transactions.CategoryKind.Income, budgetGroup: FamilyFinance.Domain.Transactions.BudgetGroup.Interest);
        db.Categories.Add(interest);
        db.Transactions.Add(FamilyFinance.Domain.Transactions.Transaction.Income(Guid.NewGuid(), new DateTimeOffset(2026, 6, 30, 12, 0, 0, TimeSpan.Zero), Money.Eur(12.34m), broker.Id, interest.Id, Ownership.Shared));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task SalesOnAnEuMarket_AreDeclaredButNotTaxed_TheOthersAre()
    {
        var year = await Run(s => s.GetAsync(2026, OwnerFilter.Everyone, default));

        Assert.Equal([("SXR8.DE", true), ("VUSA.L", false)], year.Sales.Select(r => (r.Symbol, r.IsExempt)).Order());
        Assert.Equal(50m, year.ExemptResult);
        Assert.Equal((300m, 270m, 27m), (year.Taxable.Profits, year.Taxable.TaxableIncome, year.Taxable.Tax));
        Assert.Equal(new DateOnly(2027, 4, 30), year.Deadline);
        Assert.Equal([("Лихва по спестовна", 12.34m)], year.Interest!.Select(i => (i.Category, i.Amount)));
        Assert.Empty((await Run(s => s.GetAsync(2025, OwnerFilter.Everyone, default))).Sales);
    }

    private static Holding Traded(Guid account, Guid instrument, decimal buy, decimal sell)
    {
        var holding = new Holding(Guid.NewGuid(), account, instrument);
        holding.Buy(new DateTimeOffset(2025, 6, 1, 10, 0, 0, TimeSpan.Zero), 1m, buy, Money.Eur(1m));
        holding.Sell(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero), 1m, sell, Money.Eur(1m));
        return holding;
    }

    private async Task<T> Run<T>(Func<TaxYearService, Task<T>> work)
    {
        await using var db = Context();
        var baseCurrency = new BaseCurrency();
        var dividends = new DividendService(new DividendRepository(db), new AccountRepository(db), new CurrencyRateRepository(db), baseCurrency, Array.Empty<ITableWriter>(), db);
        var service = new TaxYearService(
            new HoldingRepository(db), new InstrumentRepository(db), new AccountRepository(db), new PersonalAssetRepository(db),
            new EfReportQueries(db, TimeZoneInfo.Utc, baseCurrency), new CurrencyRateRepository(db), baseCurrency, dividends, new EfLookupQueries(db));
        return await work(service);
    }

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
}
