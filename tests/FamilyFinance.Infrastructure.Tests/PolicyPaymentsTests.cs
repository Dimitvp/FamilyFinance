using FamilyFinance.Application.Insurance;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>An invented policy with a statement on 01.07.2026 and transfers before and after it.</summary>
public sealed class PolicyPaymentsTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private InsurancePolicy _policy = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        var card = new Account(Guid.NewGuid(), "Карта", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var other = new Account(Guid.NewGuid(), "Друга полица", AccountType.InsuranceInvestment, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var policyAccount = new Account(Guid.NewGuid(), "Bulstrad", AccountType.InsuranceInvestment, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var food = new Category(Guid.NewGuid(), "Храна", CategoryKind.Expense);
        _policy = new InsurancePolicy(Guid.NewGuid(), Ownership.Shared, "1/1", "Булстрад Живот", new DateOnly(2020, 1, 1), 10, 100m, 4, 0m,
            new PolicyTerms(10m, 5m, 1m, 3, [100m, 50m, 20m], 1m, []), new PolicyValuation(new DateOnly(2026, 7, 1), 500m, []));
        _db.AddRange(card, other, policyAccount, food, _policy);
        _db.Transactions.AddRange(
            Transaction.Expense(Guid.NewGuid(), At(4, 1), Money.Eur(5m), card.Id, food.Id, Ownership.Shared),          // first record
            Transaction.Transfer(Guid.NewGuid(), At(6, 20), Money.Eur(100m), card.Id, policyAccount.Id, Ownership.Shared), // for 01.07, early
            Transaction.Transfer(Guid.NewGuid(), At(10, 2), Money.Eur(100m), card.Id, policyAccount.Id, Ownership.Shared), // for 01.10
            Transaction.Transfer(Guid.NewGuid(), At(8, 1), Money.Eur(100m), card.Id, other.Id, Ownership.Shared),          // another policy
            Transaction.Transfer(Guid.NewGuid(), At(9, 15), Money.Eur(40m), card.Id, policyAccount.Id, Ownership.Shared)); // extra
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static DateTimeOffset At(int month, int day) => new(2026, month, day, 12, 0, 0, TimeSpan.FromHours(3));

    [Fact]
    public async Task Money_IsTheStatementPlusTheTransfersToThePolicysAccountAfterIt()
    {
        var result = await new PolicyPaymentsService(new InsurancePolicyRepository(_db), new AccountRepository(_db), new TransactionRepository(_db), TimeZoneInfo.Utc, _db)
            .CheckAsync(_policy.Id, default);

        Assert.Equal(("Bulstrad", new DateOnly(2026, 7, 1), 500m), (result.AccountName, result.StatementDate, result.StatementTotal));
        Assert.Equal([(new DateOnly(2026, 9, 15), 40m), (new DateOnly(2026, 10, 2), 100m)], result.TransfersSince.Select(t => (t.On, t.Amount)));
        Assert.Equal("Карта", result.TransfersSince[0].From);
        Assert.Equal(640m, result.Now); // the 20.06 transfer is in the statement; the other policy's isn't counted
    }

    [Fact]
    public async Task NewStatement_BecomesTheBase_AndKeepsTheHistory()
    {
        var service = new PolicyPaymentsService(new InsurancePolicyRepository(_db), new AccountRepository(_db), new TransactionRepository(_db), TimeZoneInfo.Utc, _db);
        var fund = new FundHolding("Фонд", "AT0000000000", 2m, 300m);

        await service.RecordStatementAsync(_policy.Id, new PolicyValuation(new DateOnly(2026, 9, 30), 50m, [fund], 1000m), default);
        var result = await service.CheckAsync(_policy.Id, default);

        Assert.Equal([new DateOnly(2026, 7, 1), new DateOnly(2026, 9, 30)], result.Statements.Select(s => s.AsOf));
        Assert.Equal(650m, result.StatementTotal);
        Assert.Equal(750m, result.Now);         // + the 02.10 transfer only
        Assert.Equal(1100m, result.PaidInNow);  // premiums paid in + the transfer after the statement
        Assert.Equal(150m, result.WaitingNow);  // waiting cash + the transfer, not yet invested
        Assert.Equal(-350m, result.GainNow);
    }

    [Fact]
    public async Task RemovingTheLatestStatement_FallsBackToThePreviousOne()
    {
        var service = new PolicyPaymentsService(new InsurancePolicyRepository(_db), new AccountRepository(_db), new TransactionRepository(_db), TimeZoneInfo.Utc, _db);
        await service.RecordStatementAsync(_policy.Id, new PolicyValuation(new DateOnly(2026, 9, 30), 50m, []), default);

        await service.RemoveStatementAsync(_policy.Id, new DateOnly(2026, 9, 30), default);
        var result = await service.CheckAsync(_policy.Id, default);

        Assert.Equal(new DateOnly(2026, 7, 1), result.StatementDate);
        Assert.Single(result.Statements);
    }
}
