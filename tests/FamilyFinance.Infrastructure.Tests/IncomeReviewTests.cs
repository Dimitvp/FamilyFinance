using FamilyFinance.Application.IncomeReview;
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

public sealed class IncomeReviewTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Nov = new(2026, 11, 10, 12, 0, 0, TimeSpan.FromHours(2));
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _cash = null!;
    private Account _card = null!;
    private Category _health = null!;
    private Category _other = null!;
    private Category _salary = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _cash = new Account(Guid.NewGuid(), "Cash", AccountType.Cash, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _card = new Account(Guid.NewGuid(), "Карта", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(1000m));
        _health = new Category(Guid.NewGuid(), "Health", CategoryKind.Expense);
        _other = new Category(Guid.NewGuid(), "Other", CategoryKind.Income);
        _salary = new Category(Guid.NewGuid(), "Salary", CategoryKind.Income, budgetGroup: BudgetGroup.Salary);
        _db.AddRange(_cash, _card, _health, _other, _salary);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task List_SkipsSalary_AndSuggestsPerNote()
    {
        await IncomeAsync("Заплата", 2000m, _salary);
        await IncomeAsync("Възстановяване fihealth", 20m);
        await IncomeAsync("Мишо за покрива", 400m);
        await IncomeAsync("На заем от входа", 40m);

        var rows = await Service().ListAsync(default);

        Assert.Equal(3, rows.Count);
        Assert.Equal(ChoiceRef.Existing(_health.Id), rows.Single(r => r.Suggested == IncomeTreatment.Refund).Category);
        Assert.Equal(ChoiceRef.Existing(_card.Id), rows.Single(r => r.Suggested == IncomeTreatment.HeldForOthers).Account);
        Assert.Equal(ChoiceRef.New("Заем от входа"), rows.Single(r => r.Suggested == IncomeTreatment.Loan).Account);
    }

    [Fact]
    public async Task Apply_ConvertsEachKind_KeepsImportReference_AndBalances()
    {
        var refund = await IncomeAsync("Възстановяване fihealth", 20m, reference: "mm:1");
        var roof = await IncomeAsync("Мишо за покрива", 400m);
        var loan1 = await IncomeAsync("На заем от входа", 40m);
        var loan2 = await IncomeAsync("На заем от входа", 10m);
        var fee = await IncomeAsync("От входа, касиер", 120m);
        var loanAccount = ChoiceRef.New("Заем от входа");

        var changed = await Service().ApplyAsync(
        [
            new IncomeDecision(refund, IncomeTreatment.Refund, ChoiceRef.Existing(_health.Id), ChoiceRef.None),
            new IncomeDecision(roof, IncomeTreatment.HeldForOthers, ChoiceRef.None, ChoiceRef.Existing(_card.Id)),
            new IncomeDecision(loan1, IncomeTreatment.Loan, ChoiceRef.None, loanAccount),
            new IncomeDecision(loan2, IncomeTreatment.Loan, ChoiceRef.None, loanAccount),
            new IncomeDecision(fee, IncomeTreatment.KeepIncome, ChoiceRef.New(IncomeClassifier.TreasurerCategory), ChoiceRef.None),
        ], default);

        Assert.Equal(5, changed);
        var all = await _db.Transactions.AsNoTracking().ToDictionaryAsync(t => t.Id);
        Assert.Equal(TransactionKind.Refund, all[refund].Kind);
        Assert.Equal("mm:1", all[refund].ExternalReference);
        Assert.Equal((TransactionKind.Transfer, _card.Id, _cash.Id), (all[roof].Kind, all[roof].AccountId, all[roof].TargetAccountId!.Value));
        var lender = await _db.Accounts.AsNoTracking().SingleAsync(a => a.Type == AccountType.Loan);
        Assert.Equal("Заем от входа", lender.Name);
        Assert.All(new[] { loan1, loan2 }, id => Assert.Equal(lender.Id, all[id].AccountId));
        var treasurer = await _db.Categories.AsNoTracking().SingleAsync(c => c.Name == IncomeClassifier.TreasurerCategory);
        Assert.Equal((TransactionKind.Income, treasurer.Id), (all[fee].Kind, all[fee].CategoryId!.Value));
    }

    [Fact]
    public async Task MonthSummary_CountsRefundsAgainstSpending()
    {
        var spent = Transaction.Expense(Guid.NewGuid(), Nov, Money.Eur(100m), _card.Id, _health.Id, Ownership.Shared, "Лекар");
        spent.RecordBaseAmount(Money.Eur(100m));
        var back = Transaction.Refund(Guid.NewGuid(), Nov, Money.Eur(30m), _card.Id, _health.Id, Ownership.Shared, "fihealth");
        back.RecordBaseAmount(Money.Eur(30m));
        _db.AddRange(spent, back);
        await _db.SaveChangesAsync();
        var queries = new EfTransactionQueries(_db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency());

        var month = await queries.GetMonthAsync(2026, 11, OwnerFilter.Everyone, default);
        var byCategory = await queries.GetByCategoryAsync(2026, 11, TransactionKind.Expense, OwnerFilter.Everyone, default);

        Assert.Equal((0m, 70m, -70m), (month.IncomeEur, month.ExpenseEur, month.NetEur));
        Assert.Equal(70m, Assert.Single(byCategory).AmountEur);
    }

    [Fact]
    public async Task MonthSummary_LoanInstallmentsReduceWhatIsLeft_BorrowingOffsetsThem()
    {
        var phone = new Account(Guid.NewGuid(), "Phone loan", AccountType.Loan, Currency.Eur, Ownership.Shared, Money.Eur(-900m));
        _db.Add(phone);
        var salary = Transaction.Income(Guid.NewGuid(), Nov, Money.Eur(2000m), _card.Id, _salary.Id, Ownership.Shared, "Заплата");
        var installment = Transaction.Transfer(Guid.NewGuid(), Nov, Money.Eur(180m), _card.Id, phone.Id, Ownership.Shared, "Вноска");
        var borrowed = Transaction.Transfer(Guid.NewGuid(), Nov, Money.Eur(40m), phone.Id, _cash.Id, Ownership.Shared, "Заем");
        var savings = Transaction.Transfer(Guid.NewGuid(), Nov, Money.Eur(500m), _card.Id, _cash.Id, Ownership.Shared, "Теглене");
        foreach (var t in new[] { salary, installment, borrowed, savings })
        {
            t.RecordBaseAmount(t.Amount);
        }

        _db.AddRange(salary, installment, borrowed, savings);
        await _db.SaveChangesAsync();

        var month = await new EfTransactionQueries(_db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency()).GetMonthAsync(2026, 11, OwnerFilter.Everyone, default);

        Assert.Equal((180m, 40m, 1860m), (month.LoanPaymentsEur, month.BorrowedEur, month.NetEur));
    }

    [Fact]
    public async Task Apply_OpeningBalanceBecomesAdjustment()
    {
        var opening = await IncomeAsync("Начално салдо", 120.64m);

        await Service().ApplyAsync([new IncomeDecision(opening, IncomeTreatment.BalanceAdjustment, ChoiceRef.None, ChoiceRef.None)], default);

        var t = await _db.Transactions.AsNoTracking().SingleAsync(x => x.Id == opening);
        Assert.Equal((TransactionKind.BalanceAdjustment, (Guid?)null), (t.Kind, t.CategoryId));
    }

    private IncomeReviewService Service() =>
        new(new TransactionRepository(_db), new AccountRepository(_db), new CategoryRepository(_db), _db);

    private async Task<Guid> IncomeAsync(string note, decimal amount, Category? category = null, string? reference = null)
    {
        var t = Transaction.Income(Guid.NewGuid(), Nov, Money.Eur(amount), _cash.Id, (category ?? _other).Id, Ownership.Shared, note);
        t.RecordBaseAmount(Money.Eur(amount));
        if (reference is not null)
        {
            t.MarkImported(reference);
        }

        _db.Add(t);
        await _db.SaveChangesAsync();
        return t.Id;
    }
}
