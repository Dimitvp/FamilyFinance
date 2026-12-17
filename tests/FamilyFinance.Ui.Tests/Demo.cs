using FamilyFinance.Application.Categories;
using FamilyFinance.Application.Goals;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Reports;
using FamilyFinance.Application.Setup;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>A made-up household (Иван, Мария, Ани) for the screen tests. No real data anywhere.</summary>
public static class Demo
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static async Task In(IServiceProvider root, Func<IServiceProvider, Task> work)
    {
        using var scope = root.CreateScope();
        await work(scope.ServiceProvider);
    }

    public static async Task SeedAsync(IServiceProvider services)
    {
        await In(services, sp => sp.GetRequiredService<SetupImportService>().ImportAsync(new SetupData
        {
            BaseCurrency = "EUR",
            Members = [new("Иван", MemberRole.Self), new("Мария", MemberRole.Spouse), new("Ани", MemberRole.Child)],
            DefaultOwner = "Иван",
            Accounts =
            [
                new("Разплащателна", AccountType.BankCurrent, "EUR", "Иван", 2450.30m, null),
                new("Карта на Мария", AccountType.Card, "EUR", "Мария", 812.55m, null),
                new("В брой", AccountType.Cash, "EUR", null, 140m, null),
                new("Авариен фонд", AccountType.Savings, "EUR", null, 6000m, true),
                new("Ваканция (сейф)", AccountType.SavingsPot, "EUR", null, 900m, null),
                new("Брокерска сметка", AccountType.Brokerage, "EUR", "Иван", 320m, null),
                new("Доларова сметка", AccountType.BankCurrent, "USD", "Иван", 150m, null),
                new("Кредит за кола", AccountType.Loan, "EUR", null, -7400m, null),
                new("Ваучери за храна", AccountType.Voucher, "EUR", "Мария", 60m, null),
            ],
            Categories = [.. StarterCategories.All],
            ScheduledPayments =
            [
                new("Застраховка на колата", 420m, [3], null, null),
                new("Данък сграда и такса смет", 180m, [4, 10], null, null),
                new("Подаръци за Коледа", 300m, [12], null, null),
                new("Годишен абонамент за фитнес с много дълго име", 360m, [9], "Мария", null),
            ],
            IncomeSources = [new("Заплата - Фирма Пример ООД", "Иван", 2100m, 2700m), new("Заплата - Учебен център", "Мария", 1500m, null)],
            Payslips = [.. Enumerable.Range(7, 5).Select(m => new PayslipData("Иван", "Фирма Пример ООД", 2026, m, 2500m, 2500m, 1950m,
            [
                new(101, "Основна заплата", FamilyFinance.Domain.Payroll.PayslipLineKind.Earning, FamilyFinance.Domain.Payroll.PayPurpose.None, 2400m),
                new(110, "Клас прослужено време", FamilyFinance.Domain.Payroll.PayslipLineKind.Earning, FamilyFinance.Domain.Payroll.PayPurpose.None, 100m, 2m),
                new(501, "ДОО фонд Пенсии (служител)", FamilyFinance.Domain.Payroll.PayslipLineKind.Deduction, FamilyFinance.Domain.Payroll.PayPurpose.StatePension, 167.5m, 6.7m),
                new(502, "ДЗПО УПФ (служител)", FamilyFinance.Domain.Payroll.PayslipLineKind.Deduction, FamilyFinance.Domain.Payroll.PayPurpose.SecondPillarPension, 55m, 2.2m),
                new(503, "Здравно осигуряване (служител)", FamilyFinance.Domain.Payroll.PayslipLineKind.Deduction, FamilyFinance.Domain.Payroll.PayPurpose.Health, 80m, 3.2m),
                new(600, "ДДФЛ", FamilyFinance.Domain.Payroll.PayslipLineKind.Deduction, FamilyFinance.Domain.Payroll.PayPurpose.IncomeTax, 247.5m, 10m),
                new(701, "Ваучери за храна", FamilyFinance.Domain.Payroll.PayslipLineKind.Benefit, FamilyFinance.Domain.Payroll.PayPurpose.None, 100m),
            ]))],
            PensionProfiles = [new("Иван", new DateOnly(2046, 3, 1), 40,
                new FamilyFinance.Domain.Pensions.StatePensionData(new DateOnly(2026, 6, 1), 18, 4, 1.25m, 0.95m, 1100m, 1.35m),
                new FamilyFinance.Domain.Pensions.SecondPillarData("УПФ „Пример“", new DateOnly(2026, 9, 30), 14500m, 3.75m, 18))],
            InsurancePolicies = [new("Иван", "000000123", "Примерно застраховане АД", new DateOnly(2021, 3, 1), 20, 50m, 12, 10000m,
                new FamilyFinance.Domain.Insurance.PolicyTerms(24m, 2m, 1m, 5, [100m, 90m, 60m, 30m, 10m], 1.5m, [0.0015m, 0.0016m, 0.0018m]),
                new FamilyFinance.Domain.Insurance.PolicyValuation(new DateOnly(2026, 11, 30), 35m,
                [
                    new("Фонд Световни акции - динамичен (примерен)", "XX0000000001", 150.123m, 12.34m),
                    new("Фонд Европейски облигации (примерен)", "XX0000000002", 80.5m, 9.87m),
                ], 3300m))],
        }, Ct));

        await In(services, sp => sp.GetRequiredService<FamilyFinance.Application.Currencies.CurrencyService>().SaveAsync("USD", 1.08m, Ct));
        IReadOnlyList<AccountOption> accounts = [];
        IReadOnlyList<CategoryOption> cats = [];
        IReadOnlyList<MemberOption> members = [];
        await In(services, async sp =>
        {
            var l = sp.GetRequiredService<ILookupQueries>();
            accounts = await l.AccountsAsync(Ct);
            cats = await l.CategoriesAsync(Ct);
            members = await l.MembersAsync(Ct);
        });

        Guid A(string n) => accounts.First(a => a.Name == n).Id;
        Guid C(BudgetGroup g, CategoryKind k = CategoryKind.Expense) => cats.First(c => c.BudgetGroup == g && c.Kind == k).Id;
        Guid M(string n) => members.First(m => m.Name == n).Id;

        // Subcategories under the car
        var fuel = C(BudgetGroup.FuelAndRepairs);
        Guid gas = default, parts = default;
        await In(services, async sp =>
        {
            var cs = sp.GetRequiredService<ICategoryService>();
            var car = await cs.CreateAsync(new CategoryInput("Кола", CategoryKind.Expense, null, null, null, BudgetGroup.FuelAndRepairs), Ct);
            fuel = car;
            gas = await cs.CreateAsync(new CategoryInput("Гориво", CategoryKind.Expense, fuel, null, null, BudgetGroup.FuelAndRepairs), Ct);
            parts = await cs.CreateAsync(new CategoryInput("Части и сервиз", CategoryKind.Expense, fuel, null, null, BudgetGroup.FuelAndRepairs), Ct);
        });

        var rnd = new Random(7);
        var tz = TimeSpan.FromHours(2);
        var today = new DateTime(2026, 12, 7);
        var food = C(BudgetGroup.Food);
        var daily = C(BudgetGroup.DailySpending);
        var util = C(BudgetGroup.Utilities);
        var fun = C(BudgetGroup.Entertainment);
        var kids = C(BudgetGroup.Children);
        var clothes = C(BudgetGroup.Clothes);
        var loanPay = C(BudgetGroup.LoanPayments);
        var salary = C(BudgetGroup.Salary, CategoryKind.Income);
        var other = C(BudgetGroup.Other, CategoryKind.Income);
        string[] shops = ["Лидл", "Билла", "Кауфланд", "Фантастико", "Т-Маркет"];

        await In(services, async sp =>
        {
            var ts = sp.GetRequiredService<TransactionService>();
            Task Add(TransactionKind k, DateTime d, decimal amt, string acc, Guid? cat, string? note, string? owner = null, string? target = null, decimal? fee = null) =>
                ts.CreateAsync(new TransactionInput(k, new DateTimeOffset(d, tz), amt, A(acc), target is null ? null : A(target), null, cat, owner is null ? null : M(owner), note, null, Fee: fee), Ct);

            for (var month = new DateTime(2026, 6, 1); month <= today; month = month.AddMonths(1))
            {
                var last = month.Month == today.Month ? today.Day : DateTime.DaysInMonth(month.Year, month.Month);
                if (month.AddDays(9) <= today)
                {
                    await Add(TransactionKind.Income, month.AddDays(9), 2100m, "Разплащателна", salary, "Заплата", "Иван");
                    await Add(TransactionKind.Income, month.AddDays(9), 1500m, "Карта на Мария", salary, "Заплата", "Мария");
                    await Add(TransactionKind.Expense, month.AddDays(14), 61.20m + rnd.Next(0, 30), "Разплащателна", util, "Ток");
                    await Add(TransactionKind.Expense, month.AddDays(14), 24.90m, "Разплащателна", util, "Интернет и телевизия");
                    await Add(TransactionKind.Transfer, month.AddDays(15), 310m, "Разплащателна", null, "Вноска по кредита", target: "Кредит за кола");
                    await Add(TransactionKind.Transfer, month.AddDays(11), 200m, "Разплащателна", null, "Месечно спестяване", target: "Авариен фонд", fee: 0.5m);
                }

                for (var d = 1; d <= last; d += rnd.Next(1, 3))
                {
                    var day = month.AddDays(d - 1).AddHours(9 + rnd.Next(0, 10));
                    var who = rnd.Next(2) == 0 ? "Разплащателна" : "Карта на Мария";
                    await Add(TransactionKind.Expense, day, Math.Round((decimal)(rnd.NextDouble() * 70 + 6), 2), who, food, shops[rnd.Next(shops.Length)]);
                    if (rnd.Next(4) == 0) await Add(TransactionKind.Expense, day, Math.Round((decimal)(rnd.NextDouble() * 20 + 2), 2), "В брой", daily, "Кафе и закуска");
                    if (rnd.Next(7) == 0) await Add(TransactionKind.Expense, day, Math.Round((decimal)(rnd.NextDouble() * 60 + 40), 2), "Разплащателна", gas, "Бензиностанция");
                    if (rnd.Next(12) == 0) await Add(TransactionKind.Expense, day, Math.Round((decimal)(rnd.NextDouble() * 90 + 15), 2), "Карта на Мария", kids, "Занималня и учебни пособия за Ани");
                    if (rnd.Next(15) == 0) await Add(TransactionKind.Expense, day, Math.Round((decimal)(rnd.NextDouble() * 80 + 20), 2), "Карта на Мария", clothes, "Обувки");
                    if (rnd.Next(14) == 0) await Add(TransactionKind.Expense, day, Math.Round((decimal)(rnd.NextDouble() * 60 + 20), 2), "Разплащателна", fun, "Кино и вечеря");
                }
            }

            await Add(TransactionKind.Expense, today.AddDays(-20), 486.40m, "Разплащателна", parts, "Смяна на гуми и ремонт на спирачки - сервиз „Пример“");
            await Add(TransactionKind.Income, today.AddDays(-12), 45m, "В брой", other, "Продаден велосипед");
            await Add(TransactionKind.Expense, today.AddDays(-3), 12.99m, "Доларова сметка", fun, "Абонамент");
        });

        // Investments (no live prices: valued at the trade price)
        await In(services, async sp =>
        {
            var inv = sp.GetRequiredService<InvestmentService>();
            var acc = A("Брокерска сметка");
            async Task Buy(string sym, string name, InstrumentType t, DateTime d, decimal q, decimal p)
            {
                var existing = (await inv.InstrumentsAsync(Ct)).FirstOrDefault(i => i.Symbol == sym);
                await inv.RecordTradeAsync(new TradeInput(acc, existing?.Id, existing is null ? new NewInstrument(sym, name, "EUR", t, null, PriceSource.None) : null, false, new DateTimeOffset(d, tz), q, p, 1.25m), Ct);
            }

            await Buy("SXR8.DE", "iShares Core S&P 500 UCITS ETF (Acc)", InstrumentType.Etf, new DateTime(2026, 7, 2), 1.2m, 610m);
            await Buy("SXR8.DE", "iShares Core S&P 500 UCITS ETF (Acc)", InstrumentType.Etf, new DateTime(2026, 9, 2), 0.8m, 655m);
            await Buy("XSX6.DE", "Xtrackers Stoxx Europe 600 UCITS ETF 1C", InstrumentType.Etf, new DateTime(2026, 8, 3), 3m, 128m);
            await Buy("SMH.MI", "VanEck Semiconductor UCITS ETF", InstrumentType.Etf, new DateTime(2026, 10, 5), 4m, 41m);
        });

        await In(services, async sp =>
        {
            var ds = sp.GetRequiredService<IDividendService>();
            await ds.AddAsync(new DividendInput(A("Брокерска сметка"), "VWCE.DE", "IE00BK5BQT80", new DateOnly(2026, 9, 24), 4.12m, 0m, "EUR"), Ct);
            await ds.AddAsync(new DividendInput(A("Брокерска сметка"), "AAPL", "US0378331005", new DateOnly(2026, 11, 13), 2.60m, 0.39m, "USD", "Примерна акция от САЩ"), Ct);
            await ds.AddAsync(new DividendInput(A("Брокерска сметка"), "VUSA.L", "IE00B3XXRP09", new DateOnly(2026, 10, 1), 3.05m, 0m, "USD"), Ct);
        });

        await In(services, async sp =>
        {
            var gs = sp.GetRequiredService<IGoalService>();
            await gs.CreateAsync(new GoalInput("Авариен фонд за 6 месеца", "Спокойствие", 12000m, new DateOnly(2027, 12, 31), null, [A("Авариен фонд")]), Ct);
            await gs.CreateAsync(new GoalInput("Почивка на море", null, 2500m, new DateOnly(2027, 7, 1), null, [A("Ваканция (сейф)")]), Ct);
            await gs.CreateAsync(new GoalInput("Образование на Ани - университет в чужбина", "Да има избор", 40000m, new DateOnly(2040, 9, 1), M("Ани"), [A("Брокерска сметка")], 0m, 7m), Ct);
        });

        await In(services, async sp =>
        {
            var gs = sp.GetRequiredService<FamilyFinance.Application.Shopping.ShoppingGroupService>();
            await gs.AddUsualAsync(Ct);
            var groups = await gs.ListAsync(Ct);
            var ls = sp.GetRequiredService<FamilyFinance.Application.Shopping.ShoppingListService>();
            var list = await ls.CreateAsync("Седмица", FamilyFinance.Domain.Household.Ownership.Shared, Ct);
            var items = new (string Text, string? Qty, int Group)[]
            {
                ("Хляб", null, 1), ("Домати", "1 кг", 0), ("Банани", null, 0), ("Кисело мляко", "3", 3), ("Сирене", null, 3),
                ("Ябълки", "2 кг", 0), ("Препарат за съдове", null, 5), ("Минерална вода", "6", 4), ("Батерии АА", null, -1), ("Кафе", null, -1),
            };
            foreach (var (text, qty, group) in items)
            {
                var id = await ls.AddItemAsync(list, text, qty, Ct);
                if (group >= 0)
                {
                    await ls.SetGroupAsync(list, id, groups[group].Id, Ct);
                }
            }
        });

        await In(services, async sp =>
        {
            var rs = sp.GetRequiredService<ReceiptEntryService>();
            for (var i = 0; i < 6; i++)
            {
                var d = new DateTimeOffset(today.AddDays(-i * 9), tz);
                await rs.SaveAsync(null, new ReceiptInput(shops[i % shops.Length], d, null, null,
                [
                    new("Хляб Добруджа 500 г", 1, QuantityUnit.Piece, 1.29m + i * 0.02m, Group: "хляб"),
                    new("Прясно мляко Верея 3,6 % 1 л", 2, QuantityUnit.Piece, 1.79m + i * 0.03m, Group: "мляко"),
                    new("Банани", 1.234m, QuantityUnit.Kilogram, 1.89m),
                    new("Кашкавал от краве мляко Витоша 400 г", 1, QuantityUnit.Piece, 6.49m + i * 0.1m),
                    new("Минерална вода Девин 1,5 л", 6, QuantityUnit.Piece, 0.69m, Group: "напитки"),
                    new("Минерална вода Банкя 1,5 л", 2, QuantityUnit.Piece, 0.65m),
                ], []), Ct);
            }
        });
    }
}
