using FamilyFinance.Application.Accounts;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Export;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class DividendServiceTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private Guid _broker;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
        _broker = await new AccountService(new AccountRepository(db), new TransactionRepository(db), db)
            .CreateAsync(new AccountInput("Interactive Brokers", AccountType.Brokerage, "EUR", null, 0m, false), default);
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task AYear_AddsUpTheDividends_AndTheTaxStillDue()
    {
        await Run(s => s.AddAsync(new DividendInput(_broker, "vwrl", "IE00B3RBWM25", new DateOnly(2026, 3, 25), 100m, 0m), default));
        await Run(s => s.AddAsync(new DividendInput(_broker, "ABC", "DE0000000001", new DateOnly(2026, 6, 25), 200m, 30m), default));
        await Run(s => s.AddAsync(new DividendInput(_broker, "VWRL", "IE00B3RBWM25", new DateOnly(2025, 12, 20), 80m, 0m), default));

        var year = await Run(s => s.ListAsync(2026, OwnerFilter.Everyone, default));

        Assert.Equal(["VWRL", "ABC"], year.Rows.Select(r => r.Symbol));
        Assert.Equal((300m, 30m, 270m), (year.GrossInBase, year.WithheldInBase, year.NetInBase));
        Assert.Equal(5m, year.DueInBase); // 5 on the first; the 30 kept abroad covers the second's 10
        Assert.Equal([2026, 2025], year.Years);
        Assert.Equal("IE", year.Rows[0].Country);
        Assert.False(year.ConvertedAtTodaysRate);
    }

    [Fact]
    public async Task ACurrencyWithoutARate_IsListedButLeftOutOfTheTotals()
    {
        await Run(s => s.AddAsync(new DividendInput(_broker, "KO", "US1912161007", new DateOnly(2026, 7, 1), 12m, 1.2m, "USD"), default));

        var year = await Run(s => s.ListAsync(2026, OwnerFilter.Everyone, default));

        Assert.Single(year.Rows);
        Assert.Equal(0m, year.GrossInBase);
        Assert.Equal(["USD"], year.WithoutRate);
    }

    [Fact]
    public async Task ImportingTheSameStatementTwice_AddsNothingTheSecondTime()
    {
        IReadOnlyList<BrokerDividend> paid = [new("VWRL", "IE00B3RBWM25", "EUR", new DateOnly(2026, 3, 25), 12m, 0m)];

        var first = await Run(s => s.ImportAsync(paid, _ => _broker, default));
        var second = await Run(s => s.ImportAsync(paid, _ => _broker, default));

        Assert.Equal((1, 0), (first.Added, first.AlreadyThere));
        Assert.Equal((0, 1), (second.Added, second.AlreadyThere));
    }

    [Fact]
    public async Task WithheldMoreThanTheDividend_IsRefused() =>
        await Assert.ThrowsAsync<DomainException>(() => Run(s => s.AddAsync(new DividendInput(_broker, "X", null, new DateOnly(2026, 1, 1), 10m, 11m), default)));

    private async Task<T> Run<T>(Func<DividendService, Task<T>> work)
    {
        await using var db = Context();
        var service = new DividendService(
            new DividendRepository(db), new AccountRepository(db), new CurrencyRateRepository(db), new BaseCurrency(), Array.Empty<ITableWriter>(), db);
        return await work(service);
    }

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
}
