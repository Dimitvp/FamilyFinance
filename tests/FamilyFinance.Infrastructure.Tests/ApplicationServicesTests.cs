using System.Text;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Pensions;
using FamilyFinance.Application.Search;
using FamilyFinance.Application.Insurance;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Domain.Pensions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Setup;
using FamilyFinance.Application.SinkingFunds;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.SinkingFunds;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Application services against a real (in-memory SQLite) database, through the same EF mappings the app uses.</summary>
public sealed class ApplicationServicesTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Nov23 = new(2026, 11, 23, 10, 0, 0, TimeSpan.FromHours(2));
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private readonly Application.Currencies.BaseCurrency _base = new();

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task SpendingHistory_GroupsByTopCategory_PastMonthsAndThisMonth()
    {
        var card = await Accounts().CreateAsync(new AccountInput("Карта", AccountType.Card, "EUR", null, 0m, false), default);
        var food = Guid.NewGuid();
        var market = Guid.NewGuid();
        _db.Categories.AddRange(new Category(food, "Храна", CategoryKind.Expense), new Category(market, "Супермаркет", CategoryKind.Expense, food));
        _db.Transactions.AddRange(
            Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 9, 3, 12, 0, 0, TimeSpan.Zero), new Money(40m, Currency.Eur), card, market, Domain.Household.Ownership.Shared),
            Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 10, 3, 12, 0, 0, TimeSpan.Zero), new Money(60m, Currency.Eur), card, food, Domain.Household.Ownership.Shared),
            Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero), new Money(25m, Currency.Eur), card, market, Domain.Household.Ownership.Shared, "лидл"),
            Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 3, 3, 12, 0, 0, TimeSpan.Zero), new Money(999m, Currency.Eur), card, food, Domain.Household.Ownership.Shared));
        await _db.SaveChangesAsync();

        var history = await new EfTransactionQueries(_db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency())
            .SpendingHistoryAsync(2026, 11, 6, OwnerFilter.Everyone, default);

        var food6 = Assert.Single(history);
        Assert.Equal("Храна", food6.Category);
        Assert.Equal([0m, 0m, 0m, 0m, 40m, 60m], food6.PastMonths); // May … October; March is outside
        Assert.Equal([("лидл", 25m)], food6.ThisMonth);
    }

    [Fact]
    public async Task Export_WritesEveryRow_ToCsvForBulgarianSpreadsheets_AndToExcel()
    {
        var card = await Accounts().CreateAsync(new AccountInput("Карта", AccountType.Card, "EUR", null, 0m, false), default);
        var food = Guid.NewGuid();
        _db.Categories.Add(new Category(food, "Храна", CategoryKind.Expense));
        for (var i = 0; i < 520; i++)
        {
            _db.Transactions.Add(Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero).AddMinutes(i), new Money(12.5m, Currency.Eur), card, food, Domain.Household.Ownership.Shared, i == 0 ? "лидл; \"акция\"" : null));
        }

        await _db.SaveChangesAsync();
        var service = new FamilyFinance.Application.Export.TransactionExportService(
            new EfTransactionQueries(_db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency()),
            [new FamilyFinance.Infrastructure.Export.CsvTableWriter(), new FamilyFinance.Infrastructure.Export.XlsxTableWriter()]);
        var month = new FamilyFinance.Application.Search.TransactionSearch(OwnerFilter.Everyone, [], From: new DateOnly(2026, 11, 1), To: new DateOnly(2026, 11, 30));

        using var csv = new MemoryStream();
        Assert.Equal(520, await service.ExportAsync(month, FamilyFinance.Application.Export.ExportFormat.Csv, csv, default));
        var text = Encoding.UTF8.GetString(csv.ToArray());
        Assert.StartsWith("\uFEFFДата;Час;Вид", text, StringComparison.Ordinal);
        Assert.Contains("Разход;Храна;;-12,50;EUR;-12,50;Карта;;\"лидл; \"\"акция\"\"\"", text, StringComparison.Ordinal);
        Assert.Equal(521, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);

        using var xlsx = new MemoryStream();
        await service.ExportAsync(month, FamilyFinance.Application.Export.ExportFormat.Excel, xlsx, default);
        xlsx.Position = 0;
        using var book = new ClosedXML.Excel.XLWorkbook(xlsx);
        var sheet = book.Worksheet(1);
        Assert.Equal(521, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal(-12.5, sheet.Cell(2, 6).GetDouble());
        Assert.Equal(new DateTime(2026, 11, 1), sheet.Cell(2, 1).GetDateTime());
    }

    [Fact]
    public async Task QuickEntry_StartsFromTheAccountOfTheLatestExpense()
    {
        var older = await Accounts().CreateAsync(new AccountInput("Карта", AccountType.Card, "EUR", null, 0m, false), default);
        var newer = await Accounts().CreateAsync(new AccountInput("Кеш", AccountType.Cash, "EUR", null, 0m, false), default);
        var food = Guid.NewGuid();
        _db.Categories.Add(new Category(food, "Храна", CategoryKind.Expense));
        _db.Transactions.AddRange(
            Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), new Money(5m, Currency.Eur), newer, food, Domain.Household.Ownership.Shared),
            Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero), new Money(5m, Currency.Eur), older, food, Domain.Household.Ownership.Shared));
        await _db.SaveChangesAsync();
        var queries = new EfTransactionQueries(_db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency());

        Assert.Equal(newer, await queries.LastAccountAsync(TransactionKind.Expense, default));
        Assert.Null(await queries.LastAccountAsync(TransactionKind.Income, default));
    }

    [Fact]
    public async Task ALoansInterestRate_IsKept_AndReachesItsBalanceLine()
    {
        var id = await Accounts().CreateAsync(new AccountInput("Жилищен", AccountType.Loan, "EUR", null, -50_000m, false, InterestRate: 2.69m), default);

        var balance = (await new EfAccountQueries(_db).GetBalancesAsync(OwnerFilter.Everyone, default)).Single(b => b.Id == id);

        Assert.Equal(2.69m, balance.InterestRate);
        await Assert.ThrowsAsync<DomainException>(() => Accounts().UpdateAsync(id, new AccountInput("Жилищен", AccountType.Loan, "EUR", null, null, false, InterestRate: 120m), default));
    }

    [Fact]
    public async Task CashFlow_CountsTheEverydayAccounts_ByMonth_AndLeavesOutTransfersBetweenThem()
    {
        var current = await Accounts().CreateAsync(new AccountInput("Разплащателна", AccountType.BankCurrent, "EUR", null, 1000m, false), default);
        var cash = await Accounts().CreateAsync(new AccountInput("Кеш", AccountType.Cash, "EUR", null, 0m, false), default);
        var fund = await Accounts().CreateAsync(new AccountInput("Фонд", AccountType.Savings, "EUR", null, 0m, true), default);
        var food = Guid.NewGuid();
        _db.Categories.Add(new Category(food, "Храна", CategoryKind.Expense));
        await _db.SaveChangesAsync();
        DateTimeOffset On(int month, int day) => new(2026, month, day, 12, 0, 0, TimeSpan.Zero);
        Money Eur(decimal amount) => new(amount, Currency.Eur);
        _db.Transactions.AddRange(
            Transaction.Expense(Guid.NewGuid(), On(11, 5), Eur(80m), current, food, Domain.Household.Ownership.Shared),
            Transaction.Expense(Guid.NewGuid(), On(12, 1), Eur(30m), current, food, Domain.Household.Ownership.Shared),
            Transaction.Transfer(Guid.NewGuid(), On(11, 6), Eur(100m), current, cash, Domain.Household.Ownership.Shared),
            Transaction.Transfer(Guid.NewGuid(), On(11, 26), Eur(300m), current, fund, Domain.Household.Ownership.Shared));
        await _db.SaveChangesAsync();

        var (liquid, flows) = await new EfAccountQueries(_db).CashFlowAsync(OwnerFilter.Everyone, new DateOnly(2026, 12, 1), 3, default);

        Assert.Equal(590m, liquid); // 1000 − 80 − 30 − 300; the cash move stays inside
        Assert.Equal([("Храна", -80m, -30m), ("→ Фонд", -300m, 0m)], flows.OrderBy(f => f.PastMonths[2]).Select(f => (f.Name, f.PastMonths[2], f.ThisMonth)).Reverse());
    }

    [Fact]
    public async Task MonthlyPace_IsWhatWentIn_NotTheOpeningBalance()
    {
        var id = await Accounts().CreateAsync(new AccountInput("Почивка", AccountType.Savings, "EUR", null, 600m, false), default);

        var pace = await new EfAccountQueries(_db).MonthlyPaceAsync(new DateOnly(2026, 12, 3), 6, default);

        Assert.Equal(0m, pace[id]);
    }

    [Fact]
    public async Task Transaction_CreateEditDelete_RoundTrips()
    {
        var card = await NewAccountAsync("Карта", 100m);
        var food = new Category(Guid.NewGuid(), "Food", CategoryKind.Expense);
        _db.Categories.Add(food);
        await _db.SaveChangesAsync();
        var service = Transactions();

        var id = await service.CreateAsync(new TransactionInput(TransactionKind.Expense, Nov23, 20.22m, card, null, null, food.Id, null, "Kaufland", null), default);
        await service.UpdateAsync(id, new TransactionInput(TransactionKind.Expense, Nov23, 25m, card, null, null, food.Id, null, "Kaufland Резбарска", null), default);

        var edited = await service.GetForEditAsync(id, default);
        Assert.Equal(25m, edited.Amount);
        Assert.Equal("Kaufland Резбарска", edited.Note);
        Assert.Equal(75m, await BalanceAsync(card));

        await service.DeleteAsync(id, default);
        Assert.Equal(100m, await BalanceAsync(card));
    }

    [Fact]
    public async Task Transfer_ToRonAccount_RequiresReceivedAmount()
    {
        var cash = await NewAccountAsync("Cash", 200m);
        var lei = await NewAccountAsync("Cash Lei", 0m, "RON");

        await Assert.ThrowsAsync<DomainException>(() =>
            Transactions().CreateAsync(new TransactionInput(TransactionKind.Transfer, Nov23, 100.04m, cash, lei, null, null, null, "Tavex", null), default));

        await Transactions().CreateAsync(new TransactionInput(TransactionKind.Transfer, Nov23, 100.04m, cash, lei, 518m, null, null, "Tavex", null), default);
        Assert.Equal(518m, await BalanceAsync(lei));
    }

    [Fact]
    public async Task Account_CurrentBalance_ReconcilesOpeningBalance()
    {
        var card = await NewAccountAsync("Карта", 0m);
        _db.Transactions.Add(Transaction.Adjustment(Guid.NewGuid(), Nov23, Money.Eur(21.29m), card, Domain.Household.Ownership.Shared));
        await _db.SaveChangesAsync();

        await Accounts().UpdateAsync(card, new AccountInput("Карта", AccountType.BankCurrent, "EUR", null, 8.55m, false), default);

        Assert.Equal(8.55m, await BalanceAsync(card));
    }

    [Fact]
    public async Task Loan_EnteredAsPositiveDebt_IsNegativeBalance()
    {
        var loan = await NewAccountAsync("TBI телефон кредит", 0m, type: AccountType.Loan);

        await Accounts().UpdateAsync(loan, new AccountInput("TBI телефон кредит", AccountType.Loan, "EUR", null, 898.05m, false), default);

        Assert.Equal(-898.05m, await BalanceAsync(loan));
    }

    [Fact]
    public async Task SetupImport_CreatesMembersAccountsAndPayments_AndIsIdempotent()
    {
        const string json = """
            {
              // comment allowed
              "members": [ { "name": "Мария", "role": "Spouse" } ],
              "accounts": [ { "name": "Авариен фонд (Мария)", "type": "SavingsPot", "owner": "Мария", "currentBalance": 2500, "emergencyFund": true } ],
              "scheduledPayments": [ { "name": "каско", "amount": 95.10, "dueMonths": [1,4,7,10] },
                                     { "name": "ток", "amount": 90, "dueMonths": [1,2,3,4,5,6,7,8,9,10,11,12], "overrides": { "1": 84.04 } } ]
            }
            """;

        var first = await Setup().ImportAsync(SetupImportService.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json))), default);
        _db.ChangeTracker.Clear();
        var second = await Setup().ImportAsync(SetupImportService.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json))), default);

        Assert.Equal(new SetupResult(1, 1, 1, 2, 0), first);
        Assert.Equal(new SetupResult(0, 0, 1, 0, 2), second);
        var fund = await _db.Accounts.SingleAsync();
        Assert.True(fund.IsEmergencyFund);
        Assert.False(fund.Owner.IsShared);
        Assert.Equal(2500m, await BalanceAsync(fund.Id));

        _db.ChangeTracker.Clear();
        var overview = await new ScheduledPaymentService(new ScheduledPaymentRepository(_db), new EvenMonthlyAllocationPolicy(), _db, new FamilyFinance.Application.Currencies.BaseCurrency()).GetOverviewAsync(default);
        var electricity = overview.Funds.Single(f => f.Name == "ток");
        Assert.Equal(84.04m, electricity.PaidByMonth[0]);
        Assert.Equal(1074.04m, electricity.AnnualCost);
    }

    [Fact]
    public async Task OwnerFilter_SharedOnly_HidesMembersAccounts()
    {
        await Setup().ImportAsync(new SetupData
        {
            Members = [new MemberData("Мария", Domain.Household.MemberRole.Spouse)],
            Accounts = [new AccountData("Revolut (Мария)", AccountType.BankCurrent, "EUR", "Мария", 10m, false), new AccountData("Общ", AccountType.Cash, "EUR", null, 5m, false)],
        }, default);

        var shared = await new EfAccountQueries(_db).GetBalancesAsync(OwnerFilter.Shared, default);

        Assert.Equal("Общ", Assert.Single(shared).Name);
    }

    [Fact]
    public async Task SetupImport_StarterCategories_AreAddedOnce_WithTheirBudgetRow()
    {
        var data = new SetupData
        {
            Members = [new MemberData("Аз", Domain.Household.MemberRole.Self)],
            Accounts = [new AccountData("Разплащателна", AccountType.BankCurrent, "EUR", "Аз", 250m, null)],
            Categories = [.. StarterCategories.All.Where(StarterCategories.IsSuggested)],
        };

        var first = await Setup().ImportAsync(data, default);
        var again = await Setup().ImportAsync(data, default);

        Assert.Equal(StarterCategories.All.Count - 1, first.CategoriesAdded);
        Assert.Equal(0, again.CategoriesAdded);
        var food = await _db.Categories.SingleAsync(c => c.Name == "Храна");
        Assert.Equal((CategoryKind.Expense, BudgetGroup.Food), (food.Kind, food.BudgetGroup));
        Assert.True(await _db.Categories.AnyAsync(c => c.Name == "Разни" && c.Kind == CategoryKind.Expense));
        Assert.True(await _db.Categories.AnyAsync(c => c.Name == "Други приходи" && c.Kind == CategoryKind.Income));
    }

    [Fact]
    public async Task SetupImport_ArchivedAccount_IsHiddenFromBalances()
    {
        await NewAccountAsync("Спестявания в кеш", -440m);

        await Setup().ImportAsync(new SetupData { Accounts = [new AccountData("Спестявания в кеш", null, null, null, null, null, Archived: true)] }, default);

        Assert.Empty(await new EfAccountQueries(_db).GetBalancesAsync(OwnerFilter.Everyone, default));
    }

    [Fact]
    public async Task SetupImport_DefaultOwner_TakesUnassignedAccountsAndTheirTransactions()
    {
        var card = await NewAccountAsync("Карта", 0m);
        _db.Transactions.Add(Transaction.Adjustment(Guid.NewGuid(), Nov23, Money.Eur(5m), card, Domain.Household.Ownership.Shared));
        await _db.SaveChangesAsync();

        await Setup().ImportAsync(new SetupData
        {
            DefaultOwner = "Аз",
            Members = [new MemberData("Аз", Domain.Household.MemberRole.Self), new MemberData("Мария", Domain.Household.MemberRole.Spouse)],
            Accounts = [new AccountData("Авариен фонд (Мария)", AccountType.SavingsPot, "EUR", "Мария", 2500m, true)],
            ScheduledPayments = [new ScheduledPaymentData("ток", 90m, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], null, null)],
        }, default);

        var me = (await _db.Members.SingleAsync(m => m.Name == "Аз")).Id;
        var wife = (await _db.Members.SingleAsync(m => m.Name == "Мария")).Id;
        Assert.Equal(me, (await _db.Accounts.SingleAsync(a => a.Name == "Карта")).Owner.MemberId);
        Assert.Equal(wife, (await _db.Accounts.SingleAsync(a => a.Name == "Авариен фонд (Мария)")).Owner.MemberId);
        Assert.Equal(me, (await _db.Transactions.SingleAsync()).Owner.MemberId);
        Assert.Equal(me, (await _db.ScheduledPayments.SingleAsync()).Owner.MemberId);
    }

    [Fact]
    public async Task Payslip_ImportedFromSetup_IsBrokenDownAndMatchedWithSalaryOnTheAccount()
    {
        // Invented figures in the shape of the real slips (no salary data in the repo).
        const string json = """
        {
          "members": [{ "name": "Аз", "role": "Self" }],
          "defaultOwner": "Аз",
          "payslips": [{
            "employer": "Example Ltd", "year": 2026, "month": 10, "baseSalary": 2000, "insurableIncome": 2000, "net": 1700,
            "lines": [
              { "code": 101, "name": "Основна заплата", "kind": "Earning", "purpose": "None", "amount": 2000 },
              { "code": 118, "name": "Ваучер", "kind": "Benefit", "purpose": "None", "amount": 50 },
              { "code": 301, "name": "ДДФЛ", "kind": "Deduction", "purpose": "IncomeTax", "amount": 172.44, "rate": 10 },
              { "code": 311, "name": "ДОО пенсии", "kind": "Deduction", "purpose": "StatePension", "amount": 127.56 },
              { "code": 0, "name": "ДЗПО в УПФ", "kind": "EmployerContribution", "purpose": "SecondPillarPension", "amount": 56 }
            ]
          }]
        }
        """;
        var setup = SetupImportService.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        await Setup().ImportAsync(setup, default);
        await Setup().ImportAsync(setup, default);

        var me = (await _db.Members.SingleAsync()).Id;
        var card = await NewAccountAsync("Карта", 0m);
        var salary = new Category(Guid.NewGuid(), "💰 Salary", CategoryKind.Income);
        _db.Categories.Add(salary);
        _db.Transactions.Add(Transaction.Income(Guid.NewGuid(), new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero), Money.Eur(1700.01m), card, salary.Id, Domain.Household.Ownership.Of(me)));
        await _db.SaveChangesAsync();

        var overview = await Payroll().GetOverviewAsync(2026, OwnerFilter.Of(me), default);

        var october = Assert.Single(overview.Months);
        Assert.Equal(2000m, october.Gross);
        Assert.Equal(1700m, october.Net);
        Assert.Equal(0m, october.NetDiscrepancy);
        Assert.Equal(127.56m, october.StatePension);
        Assert.Equal(2056m, october.TotalLabourCost);
        Assert.Equal(0.01m, october.ReceivedDifference);
    }

    [Fact]
    public async Task IncomeSource_FromSetup_ShowsNetAndEstimatedGross()
    {
        var setup = new SetupData
        {
            Members = [new MemberData("Мария", Domain.Household.MemberRole.Spouse)],
            IncomeSources = [new IncomeSourceData("Заплата", "Мария", 1000m, null)],
        };
        await Setup().ImportAsync(setup, default);
        await Setup().ImportAsync(setup, default);

        var wife = (await _db.Members.SingleAsync()).Id;
        var service = new IncomeSourceService(new IncomeSourceRepository(_db), new Application.Law.StatutoryRatesService(new StatutoryRatesRepository(_db), _db, TimeProvider.System), _db);
        var income = Assert.Single(await service.ListAsync(OwnerFilter.Of(wife), default));

        Assert.Equal(1000m, income.NetMonthly);
        Assert.True(income.IsGrossEstimated);
        Assert.Equal(NetToGrossEstimator.Estimate(1000m, Domain.Law.StatutoryRates.BulgariaDefaults()[^1].Employee), income.Gross);
        Assert.Empty(await service.ListAsync(OwnerFilter.Shared, default));
    }

    [Fact]
    public async Task Pension_FromSetup_UsesTheLatestPayslipForContributionsAndTrend()
    {
        var setup = new SetupData
        {
            Members = [new MemberData("Аз", Domain.Household.MemberRole.Self)],
            DefaultOwner = "Аз",
            PensionProfiles =
            [
                new PensionProfileData(null, new DateOnly(2046, 6, 1), 40,
                    new StatePensionData(new DateOnly(2026, 6, 1), 10, 0, 1.5m, 1.2m, 1000m, 1.35m),
                    new SecondPillarData("УПФ", new DateOnly(2026, 6, 1), 1000m, 0m, 20)),
            ],
        };
        await Setup().ImportAsync(setup, default);
        await Setup().ImportAsync(setup, default);
        var me = (await _db.Members.SingleAsync()).Id;
        PayslipLine[] lines =
        [
            new(101, "Заплата", PayslipLineKind.Earning, PayPurpose.None, 2000m),
            new(303, "ДЗПО в УПФ", PayslipLineKind.Deduction, PayPurpose.SecondPillarPension, 60m),
            new(0, "ДЗПО в УПФ", PayslipLineKind.EmployerContribution, PayPurpose.SecondPillarPension, 40m),
        ];
        await Payroll().CreateAsync(new PayslipInput(me, "Example Ltd", 2026, 5, 2000m, 3000m, 1940m, lines), default);

        var service = new PensionService(new PensionProfileRepository(_db), new PayslipRepository(_db), _db);
        var overview = Assert.Single(await service.GetOverviewAsync(OwnerFilter.Of(me), default));

        Assert.Equal(162.00m, overview.Today.MonthlyPension);
        Assert.Equal(3.0m, overview.CurrentIncomeRatio);
        Assert.Equal(810.00m, overview.CurrentTrend!.MonthlyPension);
        Assert.Equal(120, overview.ShortfallMonths);
        Assert.Equal(100m, overview.SecondPillar!.MonthlyContribution);
        Assert.Equal(3, overview.SecondPillar.Scenarios.Count);
        Assert.Equal(1, await _db.PensionProfiles.CountAsync());
    }

    [Fact]
    public async Task InsurancePolicy_FromSetup_RoundTripsAndShowsSurrenderAndFeeChange()
    {
        var terms = new PolicyTerms(10m, 5m, 1m, 3, [100m, 50m, 20m], 1m, [0.001m]);
        var valuation = new PolicyValuation(new DateOnly(2022, 6, 15), 50m, [new FundHolding("Fund", "AT0000000000", 100m, 10m)]);
        var setup = new SetupData
        {
            InsurancePolicies = [new InsurancePolicyData(null, "1/1", "Insurer", new DateOnly(2020, 1, 1), 10, 100m, 4, 5000m, terms, valuation)],
        };
        await Setup().ImportAsync(setup, default);
        await Setup().ImportAsync(setup, default);
        _db.ChangeTracker.Clear();

        var service = new InsuranceService(new InsurancePolicyRepository(_db), _db);
        var o = Assert.Single(await service.GetOverviewAsync(OwnerFilter.Everyone, new DateOnly(2022, 7, 1), default));

        Assert.Equal(11, o.InstalmentsPaid);
        Assert.Equal(1100m, o.Paid);
        Assert.Equal(2900m, o.Remaining);
        Assert.Equal(1050m, o.Valuation.Total);
        Assert.Equal(850m, o.SurrenderToday.Value);
        Assert.NotNull(o.FeeChange);
        Assert.Equal(new DateOnly(2023, 1, 1), o.FeeChange!.Date);
        Assert.Equal(1m, o.FeeChange.FeePercent);
        Assert.Equal(3, o.Scenarios.Count);
    }

    [Fact]
    public async Task Search_CombinesTextAmountDateCategoryAndAccount()
    {
        var card = await NewAccountAsync("Карта", 0m);
        var cash = await NewAccountAsync("Cash", 0m);
        var food = new Category(Guid.NewGuid(), "Food", CategoryKind.Expense);
        var groceries = new Category(Guid.NewGuid(), "Groceries", CategoryKind.Expense, food.Id);
        var car = new Category(Guid.NewGuid(), "Car", CategoryKind.Expense);
        _db.Categories.AddRange(food, groceries, car);
        Transaction Spend(int day, decimal amount, Guid account, Guid category, string note) =>
            Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 5, day, 12, 0, 0, TimeSpan.Zero), Money.Eur(amount), account, category, Domain.Household.Ownership.Shared, note);
        _db.Transactions.AddRange(
            Spend(1, 12.50m, card, groceries.Id, "Лидъл кренвирши"),
            Spend(2, 7.20m, cash, groceries.Id, "Кафе"),
            Spend(10, 50m, card, car.Id, "Бензин OMV"),
            Spend(20, 12.50m, cash, food.Id, "Пица"));
        await _db.SaveChangesAsync();
        var queries = new EfTransactionQueries(_db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency());
        Task<SearchResult> Find(string text, DateOnly? from = null, DateOnly? to = null, Guid? category = null, Guid? account = null)
        {
            var (words, amount) = SearchTextParser.Parse(text);
            return queries.SearchAsync(new TransactionSearch(OwnerFilter.Everyone, words, amount, from, to, null,
                category is { } c ? new HashSet<Guid> { c } : null, account is { } a ? new HashSet<Guid> { a } : null), default);
        }

        Assert.Equal(2, (await Find("12,50")).Count);
        Assert.Equal("Лидъл кренвирши", Assert.Single((await Find("лидъл")).Items).Note);
        Assert.Equal(1, (await Find("кренвирши 12.50")).Count);
        Assert.Equal(1, (await Find("карта >20")).Count);
        Assert.Equal(3, (await Find("", category: food.Id)).Count); // parent finds its sub-category
        Assert.Equal(2, (await Find("", account: cash)).Count);
        var may = await Find("", new DateOnly(2026, 5, 2), new DateOnly(2026, 5, 10));
        Assert.Equal(2, may.Count);
        Assert.Equal(57.20m, may.ExpenseEur);
    }

    [Fact]
    public async Task Payslip_EditAndDelete_RoundTrip()
    {
        var service = Payroll();
        PayslipLine[] lines = [new(101, "Заплата", Domain.Payroll.PayslipLineKind.Earning, Domain.Payroll.PayPurpose.None, 1000m)];
        var id = await service.CreateAsync(new PayslipInput(null, "Example Ltd", 2026, 9, 1000m, 1000m, 1000m, lines), default);

        var input = await service.GetForEditAsync(id, default);
        await service.UpdateAsync(id, input with { Month = 8, StatedNet = 999m }, default);

        var edited = await service.GetForEditAsync(id, default);
        Assert.Equal(8, edited.Month);
        Assert.Single(edited.Lines);

        await service.DeleteAsync(id, default);
        Assert.Equal(0, await _db.Payslips.CountAsync());
    }

    [Fact]
    public async Task ATransfersFee_IsAnExpenseOnTheSendingAccount_RememberedForTheNextTransfer_AndGoesWithIt()
    {
        var bank = await NewAccountAsync("Банка", 1000m);
        var ibkr = await NewAccountAsync("IBKR", 0m, type: AccountType.Brokerage);
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

        Assert.Null(await Transactions().SuggestFeeAsync(bank, ibkr, default));
        var transfer = await Transactions().CreateAsync(new TransactionInput(TransactionKind.Transfer, at, 500m, bank, ibkr, null, null, null, null, null, Fee: 1.50m), default);

        var fee = await _db.Transactions.AsNoTracking().SingleAsync(t => t.FeeForId == transfer);
        Assert.Equal(TransactionKind.Expense, fee.Kind);
        Assert.Equal(bank, fee.AccountId);
        Assert.Equal("Такси", (await _db.Categories.AsNoTracking().SingleAsync(c => c.Id == fee.CategoryId)).Name);
        Assert.Equal(498.50m, await BalanceAsync(bank));
        Assert.Equal(500m, await BalanceAsync(ibkr));
        Assert.Equal(1.50m, await Transactions().SuggestFeeAsync(bank, ibkr, default));
        Assert.Null(await Transactions().SuggestFeeAsync(ibkr, bank, default)); // the other way is another transfer
        Assert.Equal(1.50m, (await Transactions().GetForEditAsync(transfer, default)).Fee);

        await Transactions().UpdateAsync(transfer, new TransactionInput(TransactionKind.Transfer, at, 500m, bank, ibkr, null, null, null, null, null, Fee: 2m), default);
        Assert.Equal(498m, await BalanceAsync(bank));
        Assert.Single(await _db.Categories.AsNoTracking().Where(c => c.Name == "Такси").ToListAsync()); // made once

        await Transactions().UpdateAsync(transfer, new TransactionInput(TransactionKind.Transfer, at, 500m, bank, ibkr, null, null, null, null, null), default);
        Assert.False(await _db.Transactions.AnyAsync(t => t.FeeForId == transfer));

        await Transactions().UpdateAsync(transfer, new TransactionInput(TransactionKind.Transfer, at, 500m, bank, ibkr, null, null, null, null, null, Fee: 1m), default);
        await Transactions().DeleteAsync(transfer, default);
        Assert.Equal(1000m, await BalanceAsync(bank));
        Assert.False(await _db.Transactions.AnyAsync());
    }

    [Fact]
    public async Task ATransfersFee_GoesToAFeeCategoryTheUserAlreadyHas()
    {
        var mine = new Category(Guid.NewGuid(), "Банкови такси", CategoryKind.Expense);
        _db.Categories.Add(mine);
        await _db.SaveChangesAsync();
        var from = await NewAccountAsync("Банка", 100m);
        var to = await NewAccountAsync("Revolut", 0m);

        var transfer = await Transactions().CreateAsync(new TransactionInput(TransactionKind.Transfer, DateTimeOffset.UtcNow, 50m, from, to, null, null, null, null, null, Fee: 0.5m), default);

        Assert.Equal(mine.Id, (await _db.Transactions.AsNoTracking().SingleAsync(t => t.FeeForId == transfer)).CategoryId);
    }

    private TransactionService Transactions() => new(new TransactionRepository(_db), new AccountRepository(_db), new CategoryRepository(_db), new Storage.FileAttachmentStore(Path.Combine(Path.GetTempPath(), "ff-tests", Guid.NewGuid().ToString("N"))), new CurrencyRateRepository(_db), _db, new FamilyFinance.Application.Currencies.BaseCurrency(), new Sync.AttachmentCopies(_db, new Storage.FileAttachmentStore(Path.GetTempPath()), null, null, TimeProvider.System));

    private AccountService Accounts() => new(new AccountRepository(_db), new TransactionRepository(_db), _db);

    private SetupImportService Setup() =>
        new(new MemberRepository(_db), new AccountRepository(_db), new ScheduledPaymentRepository(_db), new TransactionRepository(_db), new PayslipRepository(_db), new IncomeSourceRepository(_db), new PensionProfileRepository(_db), new InsurancePolicyRepository(_db), new CategoryRepository(_db), Accounts(), _db,
            new Application.Currencies.BaseCurrencyService(new HouseholdSettingsRepository(_db), new TransactionRepository(_db), new CurrencyRateRepository(_db), _db, _base), _base);

    private PayrollService Payroll() => new(new PayslipRepository(_db), new EfTransactionQueries(_db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency()), _db, new FamilyFinance.Application.Currencies.BaseCurrency());

    private async Task<Guid> NewAccountAsync(string name, decimal opening, string currency = "EUR", AccountType type = AccountType.BankCurrent)
    {
        var c = new Currency(currency);
        var account = new Account(Guid.NewGuid(), name, type, c, Domain.Household.Ownership.Shared, new Money(opening, c));
        _db.Accounts.Add(account);
        await _db.SaveChangesAsync();
        return account.Id;
    }

    private async Task<decimal> BalanceAsync(Guid accountId)
    {
        var account = await _db.Accounts.AsNoTracking().SingleAsync(a => a.Id == accountId);
        return BalanceCalculator.BalanceOf(account, await _db.Transactions.AsNoTracking().ToListAsync()).Amount;
    }
}
