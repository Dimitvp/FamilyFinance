using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Insurance;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class LiquidityTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
        var current = new Account(Guid.NewGuid(), "Разплащателна", AccountType.BankCurrent, Currency.Eur, Ownership.Shared, Money.Eur(1_600m));
        var broker = new Account(Guid.NewGuid(), "IBKR", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var savings = new Account(Guid.NewGuid(), "Спестовна", AccountType.Savings, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var loan = new Account(Guid.NewGuid(), "Кредит", AccountType.Loan, Currency.Eur, Ownership.Shared, Money.Eur(-300m));
        var etf = new Instrument(Guid.NewGuid(), "SXR8.DE", "S&P 500", Currency.Eur, InstrumentType.Etf);
        var bar = new Instrument(Guid.NewGuid(), "BAR10", "Кюлче 10 г", Currency.Eur, InstrumentType.PhysicalGold);
        db.AddRange(current, broker, savings, loan, etf, bar);
        var at = new DateTimeOffset(2026, 1, 5, 10, 0, 0, TimeSpan.Zero);
        db.Transactions.Add(Transaction.Transfer(Guid.NewGuid(), at, Money.Eur(600m), current.Id, broker.Id, Ownership.Shared));
        var bought = new Holding(Guid.NewGuid(), broker.Id, etf.Id);
        bought.Buy(at, 1m, 500m, Money.Eur(0m));
        var gold = new Holding(Guid.NewGuid(), savings.Id, bar.Id);
        gold.Buy(at, 1m, 1_100m, Money.Eur(0m));
        db.Holdings.AddRange(bought, gold);
        db.Transactions.Add(Transaction.Transfer(Guid.NewGuid(), at, Money.Eur(1_100m), current.Id, savings.Id, Ownership.Shared));
        db.PersonalAssets.Add(new PersonalAsset(Guid.NewGuid(), "Жилище", AssetKind.Home, Money.Eur(100_000m), new DateOnly(2026, 1, 1), Ownership.Shared));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task QuickMoney_IsCashAndInvestments_LessDebts_WithoutGoldOrTheHome()
    {
        await using var db = Context();
        var baseCurrency = new BaseCurrency();
        var service = new BalanceSheetService(
            new EfAccountQueries(db), new InsuranceService(new InsurancePolicyRepository(db), db), new PersonalAssetRepository(db),
            new EfReportQueries(db, TimeZoneInfo.Utc, baseCurrency), new CurrencyRateRepository(db), db, baseCurrency,
            new FamilyFinance.Application.Assets.AssetValuationRecorder(new AssetValuationRepository(db)));

        var sheet = await service.GetAsync(OwnerFilter.Everyone, new DateOnly(2026, 12, 4), default);

        // current 1 600 − 600 − 1 100 = −100 is a debt; 100 cash left at the broker; the ETF 500; the gold bar apart
        Assert.Equal((100m, 500m, 400m, 200m), (sheet.Liquidity!.Cash, sheet.Liquidity.Investments, sheet.Liquidity.Debts, sheet.Liquidity.LiquidNetWorth));
        Assert.Equal(101_100m, sheet.Illiquid); // the home and the gold
    }

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
}
