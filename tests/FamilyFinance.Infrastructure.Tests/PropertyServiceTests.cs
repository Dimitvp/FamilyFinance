using FamilyFinance.Application.Assets;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Insurance;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class PropertyServiceTests : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2026, 12, 4);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Guid _flat = Guid.NewGuid();
    private readonly Guid _rent = Guid.NewGuid();
    private readonly Guid _costs = Guid.NewGuid();
    private readonly Guid _mortgage = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
        var current = new Account(Guid.NewGuid(), "Разплащателна", AccountType.BankCurrent, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        db.Accounts.AddRange(current, new Account(_mortgage, "Ипотека", AccountType.Loan, Currency.Eur, Ownership.Shared, Money.Eur(-40_000m)));
        db.Categories.AddRange(new Category(_rent, "Наем", CategoryKind.Income), new Category(_costs, "Разходи за имота", CategoryKind.Expense));
        for (var month = 1; month <= 12; month++)
        {
            db.Transactions.Add(Transaction.Income(Guid.NewGuid(), new DateTimeOffset(2026, month == 12 ? 11 : month, 10, 12, 0, 0, TimeSpan.Zero), Money.Eur(360m), current.Id, _rent, Ownership.Shared));
        }

        db.Transactions.Add(Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero), Money.Eur(770m), current.Id, _costs, Ownership.Shared));
        var flat = new PersonalAsset(_flat, "Апартамент", AssetKind.RealEstate, Money.Eur(60_000m), new DateOnly(2026, 1, 1), Ownership.Shared);
        flat.DescribeProperty(new PropertyDetails(50_000m, new DateOnly(2021, 12, 4), _mortgage, _rent, _costs));
        db.PersonalAssets.Add(flat);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task AProperty_ShowsGainEquityRentAndYield()
    {
        var view = Assert.Single(await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default)));

        Assert.Equal((10_000m, 20m), (view.Gain, view.GainPercent));
        Assert.Equal(4m, view.GainPercentPerYear); // 20 % over five years, not compounded
        Assert.Equal(("Ипотека", 40_000m, 20_000m), (view.LoanName, view.LoanRemaining, view.Equity));
        Assert.Equal((4_320m, 770m), (view.Rent, view.Costs)); // Dec 2025 – Nov 2026: twelve rents, no December 2026
        Assert.Equal(5.92m, decimal.Round(view.Yield!.NetYieldPercent, 2));
        Assert.Equal(388.80m, view.RentTax);
    }

    [Fact]
    public async Task Revalue_KeepsTheHistory_OneEntryADay()
    {
        await Run(async s => { await s.RevalueAsync(_flat, 62_000m, new DateOnly(2026, 6, 1), default); return 0; });
        await Run(async s => { await s.RevalueAsync(_flat, 63_000m, new DateOnly(2026, 6, 1), default); return 0; });
        await Run(async s => { await s.RevalueAsync(_flat, 65_000m, new DateOnly(2026, 12, 1), default); return 0; });

        var view = Assert.Single(await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default)));
        Assert.Equal([63_000m, 65_000m], view.History.Select(h => h.Value));
        Assert.Equal(65_000m, view.Value);
    }

    [Fact]
    public void ACarHasNoPropertyDetails()
    {
        var car = new PersonalAsset(Guid.NewGuid(), "Кола", AssetKind.Car, Money.Eur(9_000m), Today, Ownership.Shared);

        Assert.Throws<DomainException>(() => car.DescribeProperty(new PropertyDetails(12_000m)));
    }

    private async Task<T> Run<T>(Func<PropertyService, Task<T>> work)
    {
        await using var db = Context();
        var baseCurrency = new BaseCurrency();
        var valuations = new AssetValuationRepository(db);
        var service = new PropertyService(
            new PersonalAssetRepository(db), valuations, new AssetValuationRecorder(valuations),
            new EfAccountQueries(db), new EfReportQueries(db, TimeZoneInfo.Utc, baseCurrency), baseCurrency, db);
        return await work(service);
    }

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
}
