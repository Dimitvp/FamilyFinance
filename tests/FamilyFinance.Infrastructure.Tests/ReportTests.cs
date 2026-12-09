using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class ReportTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _card = null!;
    private Category _salary = null!;
    private Category _food = null!;
    private Category _restaurant = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _card = new Account(Guid.NewGuid(), "Card", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _salary = new Category(Guid.NewGuid(), "Salary", CategoryKind.Income, budgetGroup: BudgetGroup.Salary);
        _food = new Category(Guid.NewGuid(), "Food", CategoryKind.Expense, budgetGroup: BudgetGroup.Food);
        _restaurant = new Category(Guid.NewGuid(), "Restaurant", CategoryKind.Expense, _food.Id);
        _db.AddRange(_card, _salary, _food, _restaurant);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task IncomeStatement_AddsWithheldTaxesOfTheMatchingPayslip_AndLoanInstallments()
    {
        var slip = new Payslip(Guid.NewGuid(), Ownership.Shared, "Employer", 2026, 10, Currency.Eur);
        slip.ReplaceLines([
            new PayslipLine(101, "Основна заплата", PayslipLineKind.Earning, PayPurpose.None, 2990m),
            new PayslipLine(0, "ДДФЛ", PayslipLineKind.Deduction, PayPurpose.IncomeTax, 252m),
            new PayslipLine(0, "Осигуровки", PayslipLineKind.Deduction, PayPurpose.StatePension, 203.35m)]);
        slip.SetSummary(2990m, 2990m, 2534.65m);
        var loan = new Account(Guid.NewGuid(), "Phone loan", AccountType.Loan, Currency.Eur, Ownership.Shared, Money.Eur(-900m));
        _db.AddRange(slip, loan);
        await AddAsync(Transaction.Income(Guid.NewGuid(), Nov(4), Money.Eur(2534.65m), _card.Id, _salary.Id, Ownership.Shared, "Заплата"));
        await AddAsync(Transaction.Expense(Guid.NewGuid(), Nov(5), Money.Eur(40m), _card.Id, _restaurant.Id, Ownership.Shared, "Пица"));
        await AddAsync(Transaction.Transfer(Guid.NewGuid(), Nov(6), Money.Eur(179.61m), _card.Id, loan.Id, Ownership.Shared, "Вноска"));

        var statement = await Reports().IncomeStatementAsync(2026, 11, OwnerFilter.Everyone, default);

        Assert.Equal(2990m, statement.Amount(BudgetGroup.Salary));
        Assert.Equal(455.35m, statement.Amount(BudgetGroup.TaxesAndContributions));
        Assert.Equal(40m, statement.Amount(BudgetGroup.Food)); // the subcategory follows its parent's row
        Assert.Equal(179.61m, statement.Amount(BudgetGroup.LoanPayments));
        Assert.Equal(2315.04m, statement.NetCashFlow);
    }

    [Fact]
    public async Task Budget_SavesPlan_ComparesWithActual_AndSuggestsTheAverage()
    {
        await AddAsync(Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 8, 10, 12, 0, 0, TimeSpan.Zero), Money.Eur(300m), _card.Id, _food.Id, Ownership.Shared));
        await AddAsync(Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero), Money.Eur(600m), _card.Id, _food.Id, Ownership.Shared));
        await AddAsync(Transaction.Expense(Guid.NewGuid(), Nov(10), Money.Eur(450m), _card.Id, _food.Id, Ownership.Shared));

        await Budgets().SaveAsync(2026, 11, new Dictionary<BudgetGroup, decimal?> { [BudgetGroup.Food] = 400m, [BudgetGroup.Salary] = 3000m }, default);
        _db.ChangeTracker.Clear();
        var view = await Budgets().GetAsync(2026, 11, OwnerFilter.Everyone, default);

        var food = view.Rows.Single(r => r.Group == BudgetGroup.Food && !r.IsIncome);
        Assert.Equal((400m, 450m, 300m, true), (food.Planned!.Value, food.Actual, food.Suggested, food.IsOff));
        Assert.True(view.IsSaved);
        Assert.Equal(3000m - 400m, view.PlannedNet);
    }

    [Fact]
    public async Task BalanceSheet_SplitsAssets_AndEstimatesWhenLoansEnd()
    {
        var safe = new Account(Guid.NewGuid(), "Авариен фонд", AccountType.SavingsPot, Currency.Eur, Ownership.Shared, Money.Eur(7000m));
        var lei = new Account(Guid.NewGuid(), "Cash Lei", AccountType.Cash, new Currency("RON"), Ownership.Shared, new Money(50m, new Currency("RON")));
        var loan = new Account(Guid.NewGuid(), "TBI телефон", AccountType.Loan, Currency.Eur, Ownership.Shared, Money.Eur(-1077.66m));
        _db.AddRange(safe, lei, loan);
        await _db.SaveChangesAsync();
        await AddAsync(Transaction.Transfer(Guid.NewGuid(), Nov(25), Money.Eur(179.61m), safe.Id, loan.Id, Ownership.Shared, "Вноска"));
        await Balance().SaveAssetAsync(null, new AssetInput("Кола", Domain.Assets.AssetKind.Car, 8000m, new DateOnly(2026, 11, 1), null, null), default);
        await Balance().SaveAssetAsync(null, new AssetInput("Кюлче 10 г", Domain.Assets.AssetKind.Gold, 1100m, new DateOnly(2026, 11, 20), null, null), default);

        var sheet = await Balance().GetAsync(OwnerFilter.Everyone, new DateOnly(2026, 11, 26), default);

        Assert.Equal((6820.39m + 1100m, 8000m, 898.05m), (sheet.FinancialAssets, sheet.PersonalAssets, sheet.Liabilities));
        Assert.Equal(6820.39m + 1100m + 8000m - 898.05m, sheet.NetWorth);
        var phone = Assert.Single(sheet.Loans);
        Assert.Equal((898.05m, 179.61m, 5, new DateOnly(2027, 4, 25)), (phone.Remaining, phone.LastInstallment!.Value, phone.MonthsLeft!.Value, phone.EstimatedEnd!.Value));
        Assert.Contains(sheet.NotIncluded, n => n.StartsWith("Cash Lei", StringComparison.Ordinal));

        _db.CurrencyRates.Add(new Domain.Currencies.CurrencyRate(Guid.NewGuid(), new Currency("RON"), 5m, new DateOnly(2026, 11, 27)));
        await _db.SaveChangesAsync();
        var withRate = await Balance().GetAsync(OwnerFilter.Everyone, new DateOnly(2026, 11, 26), default);
        Assert.DoesNotContain(withRate.NotIncluded, n => n.StartsWith("Cash Lei", StringComparison.Ordinal));
        Assert.Equal(sheet.NetWorth + 10m, withRate.NetWorth); // 50 RON at 5 RON per euro
        Assert.EndsWith("RON по курс 5", withRate.Lines.Single(l => l.Name == "Cash Lei").Note, StringComparison.Ordinal);
    }

    private BalanceSheetService Balance() => new(
        new EfAccountQueries(_db),
        new Application.Insurance.InsuranceService(new InsurancePolicyRepository(_db), _db),
        new PersonalAssetRepository(_db),
        Reports(),
        new CurrencyRateRepository(_db),
        _db, new FamilyFinance.Application.Currencies.BaseCurrency(),
        new FamilyFinance.Application.Assets.AssetValuationRecorder(new AssetValuationRepository(_db)));

    private static DateTimeOffset Nov(int day) => new(2026, 11, day, 12, 0, 0, TimeSpan.Zero);

    private async Task AddAsync(Transaction t)
    {
        t.RecordBaseAmount(t.Amount);
        _db.Add(t);
        await _db.SaveChangesAsync();
    }

    private EfReportQueries Reports() => new(_db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency());

    private BudgetService Budgets() => new(new BudgetRepository(_db), Reports(), _db);
}
