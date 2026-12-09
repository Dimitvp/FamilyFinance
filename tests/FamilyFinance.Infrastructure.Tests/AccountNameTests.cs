using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>A second account with a name already in use is told to the person instead of failing in the database.</summary>
public sealed class AccountNameTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task Create_WithANameAlreadyInUse_IsARuleWithAHint()
    {
        await CreateAsync("SXR8");

        var error = await Assert.ThrowsAsync<DomainException>(() => CreateAsync(" sxr8 "));

        Assert.Contains("Вече има сметка „sxr8“", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rename_ToAnotherAccountsName_IsARule_ButKeepingItsOwnNameIsFine()
    {
        await CreateAsync("SXR8");
        var other = await CreateAsync("SXR8 детето");

        await Assert.ThrowsAsync<DomainException>(() => UpdateAsync(other, "SXR8"));
        await UpdateAsync(other, "SXR8 детето");
    }

    [Fact]
    public async Task DuplicateReachingTheDatabase_IsToldAsARule_NotADatabaseError()
    {
        await using var db = Context();
        // A unique field other than an account's name (names are checked by AccountService, not the database).
        db.Add(new FamilyFinance.Domain.Currencies.CurrencyRate(Guid.NewGuid(), new Currency("USD"), 1.08m, new DateOnly(2026, 12, 1)));
        db.Add(new FamilyFinance.Domain.Currencies.CurrencyRate(Guid.NewGuid(), new Currency("USD"), 1.09m, new DateOnly(2026, 12, 2)));

        var error = await Assert.ThrowsAsync<DomainException>(() => ((IUnitOfWork)db).SaveChangesAsync(default));

        Assert.IsType<DbUpdateException>(error.InnerException);
    }

    private static Account Account(string name) =>
        new(Guid.NewGuid(), name, AccountType.Brokerage, new Currency("EUR"), Ownership.Shared, new Money(0m, new Currency("EUR")));

    private async Task<Guid> CreateAsync(string name)
    {
        await using var db = Context();
        return await new AccountService(new AccountRepository(db), new TransactionRepository(db), db)
            .CreateAsync(new AccountInput(name, AccountType.Brokerage, "EUR", null, null, false), default);
    }

    private async Task UpdateAsync(Guid id, string name)
    {
        await using var db = Context();
        await new AccountService(new AccountRepository(db), new TransactionRepository(db), db)
            .UpdateAsync(id, new AccountInput(name, AccountType.Brokerage, "EUR", null, null, false), default);
    }

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
}
