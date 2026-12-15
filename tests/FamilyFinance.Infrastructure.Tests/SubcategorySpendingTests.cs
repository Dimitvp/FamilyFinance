using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class SubcategorySpendingTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Nov = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _card = null!;
    private Category _car = null!;
    private Category _fuel = null!;
    private Category _repairs = null!;
    private Category _tyres = null!;
    private Category _food = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _card = new Account(Guid.NewGuid(), "Card", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(1000m));
        _car = new Category(Guid.NewGuid(), "Car", CategoryKind.Expense);
        _fuel = new Category(Guid.NewGuid(), "Fuel", CategoryKind.Expense, _car.Id);
        _repairs = new Category(Guid.NewGuid(), "Repairs", CategoryKind.Expense, _car.Id);
        _tyres = new Category(Guid.NewGuid(), "Tyres", CategoryKind.Expense, _repairs.Id);
        _food = new Category(Guid.NewGuid(), "Food", CategoryKind.Expense);
        _db.AddRange(_card, _car, _fuel, _repairs, _tyres, _food);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task TopLevelTotalsStay_AndSplitBySubcategory()
    {
        await SpendAsync(60m, _fuel);
        await SpendAsync(30m, _tyres);
        await SpendAsync(10m, _car);
        await SpendAsync(50m, _food);

        var byCategory = await QueryAsync();

        var car = byCategory.Single(c => c.CategoryId == _car.Id);
        Assert.Equal(100m, car.AmountEur);
        Assert.Equal(
            new[] { (_fuel.Id as Guid?, 60m, 60m), (_repairs.Id, 30m, 30m), (null, 10m, 10m) },
            car.Subcategories.Select(s => (s.CategoryId, s.AmountEur, s.SharePercent)));
        Assert.Equal("Car (без подкатегория)", car.Subcategories.Single(s => s.CategoryId is null).Category);
        Assert.Empty(byCategory.Single(c => c.CategoryId == _food.Id).Subcategories);
    }

    [Fact]
    public async Task OnlyParentBookings_HaveNoBreakdown()
    {
        await SpendAsync(40m, _car);

        var car = Assert.Single(await QueryAsync());

        Assert.Empty(car.Subcategories);
    }

    [Fact]
    public async Task RefundsReduceTheirSubcategory()
    {
        await SpendAsync(60m, _fuel);
        await SpendAsync(40m, _repairs);
        var refund = Transaction.Refund(Guid.NewGuid(), Nov, Money.Eur(40m), _card.Id, _repairs.Id, Ownership.Shared, "warranty");
        refund.RecordBaseAmount(Money.Eur(40m));
        _db.Add(refund);
        await _db.SaveChangesAsync();

        var car = Assert.Single(await QueryAsync());

        Assert.Equal(60m, car.AmountEur);
        Assert.Equal(_fuel.Id, Assert.Single(car.Subcategories).CategoryId);
    }

    [Fact]
    public async Task EachCategoryCarriesItsRecords_NewestFirst()
    {
        await SpendAsync(60m, _fuel);
        await SpendAsync(30m, _tyres, Nov.AddDays(2), "tyre change");
        await SpendAsync(50m, _food);

        var byCategory = await QueryAsync();

        var car = byCategory.Single(c => c.CategoryId == _car.Id);
        Assert.Equal(
            new[] { ("Tyres", "tyre change", 30m), ("Fuel", (string?)null, 60m) },
            car.Entries.Select(e => (e.Title, e.Note, e.AmountInBase)));
        Assert.Equal(car.Count, car.Entries.Count);
        Assert.Equal(50m, Assert.Single(byCategory.Single(c => c.CategoryId == _food.Id).Entries).AmountInBase);
    }

    private async Task SpendAsync(decimal amount, Category category, DateTimeOffset? at = null, string? note = null)
    {
        var expense = Transaction.Expense(Guid.NewGuid(), at ?? Nov, Money.Eur(amount), _card.Id, category.Id, Ownership.Shared, note);
        expense.RecordBaseAmount(Money.Eur(amount));
        _db.Add(expense);
        await _db.SaveChangesAsync();
    }

    private Task<IReadOnlyList<CategorySpending>> QueryAsync() =>
        new EfTransactionQueries(_db, TimeZoneInfo.Utc, new BaseCurrency())
            .GetByCategoryAsync(2026, 11, TransactionKind.Expense, OwnerFilter.Everyone, default);
}
