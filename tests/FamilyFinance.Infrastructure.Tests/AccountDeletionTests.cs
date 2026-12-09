using FamilyFinance.Application.Accounts;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Deleting an account takes its records, the transfers to and from it and its positions — and only on the typed name.</summary>
public sealed class AccountDeletionTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Day = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _savings = null!;
    private Account _card = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _savings = new Account(Guid.NewGuid(), "Спестовна", AccountType.Savings, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _card = new Account(Guid.NewGuid(), "Карта", AccountType.BankCurrent, Currency.Eur, Ownership.Shared, Money.Eur(100m));
        var food = new Category(Guid.NewGuid(), "Храна", CategoryKind.Expense);
        _db.AddRange(_savings, _card, food);
        _db.AddRange(
            Transaction.Transfer(Guid.NewGuid(), Day, Money.Eur(50m), _card.Id, _savings.Id, Ownership.Shared),
            Transaction.Transfer(Guid.NewGuid(), Day.AddDays(1), Money.Eur(50m), _savings.Id, _card.Id, Ownership.Shared),
            Transaction.Expense(Guid.NewGuid(), Day, Money.Eur(10m), _card.Id, food.Id, Ownership.Shared));
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private AccountDeletionService Service() => new(new AccountRepository(_db), new TransactionRepository(_db), new HoldingRepository(_db), new DividendRepository(_db), _db);

    [Fact]
    public async Task Preview_ListsTheRecordsAndTheAccountsWhoseBalanceChanges()
    {
        var preview = await Service().PreviewAsync(_savings.Id, default);

        Assert.Equal(2, preview.Records);
        Assert.Equal([new TransferPartner("Карта", 2)], preview.TransfersWith);
    }

    [Fact]
    public async Task Delete_NeedsTheExactName()
    {
        await Assert.ThrowsAsync<DomainException>(() => Service().DeleteAsync(_savings.Id, "спестов", default));
        Assert.True(await _db.Accounts.AnyAsync(a => a.Id == _savings.Id));
    }

    [Fact]
    public async Task Delete_RemovesTheAccountAndItsTransfers_KeepsTheOthers()
    {
        await Service().DeleteAsync(_savings.Id, " Спестовна ", default);
        _db.ChangeTracker.Clear();

        Assert.False(await _db.Accounts.AnyAsync(a => a.Id == _savings.Id));
        Assert.Equal([TransactionKind.Expense], await _db.Transactions.Select(t => t.Kind).ToListAsync());
    }
}
