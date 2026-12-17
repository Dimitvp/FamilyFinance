using FamilyFinance.Application.Accounts;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Law;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Budgets;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Relay.Tests;

/// <summary>
/// Two devices that, while apart, each made "the same" thing - a rate for USD, the budget for a month, a position in
/// the same ETF, the same imported payment. After syncing they must agree: one of each, on both, with nothing lost.
/// </summary>
public abstract partial class RelaySyncTests
{
    [Fact]
    public async Task ARateForTheSameCurrency_SetOnBothWhileApart_IsOneRate_TheLaterOne()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            await desktop.RunAsync<CurrencyService>(c => c.SaveAsync("USD", 1.05m, default));
            _time.Advance(TimeSpan.FromMinutes(1));
            await phone.RunAsync<CurrencyService>(c => c.SaveAsync("USD", 1.08m, default));

            await EveryoneSyncsAsync(desktop, phone);

            foreach (var device in new[] { desktop, phone })
            {
                var rates = await device.ReadAsync(db => db.CurrencyRates.ToListAsync());
                Assert.Equal([1.08m], rates.Where(r => r.Currency.Code == "USD").Select(r => r.UnitsPerBase));
            }
        }
    }

    [Fact]
    public async Task TheBudgetOfAMonth_PlannedOnBothWhileApart_IsOneBudget_WithBothPlans()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            await desktop.RunAsync<BudgetService>(b => b.SaveAsync(2026, 12, new Dictionary<BudgetGroup, decimal?> { [BudgetGroup.Food] = 600m, [BudgetGroup.Clothes] = 100m }, default));
            _time.Advance(TimeSpan.FromMinutes(1));
            await phone.RunAsync<BudgetService>(b => b.SaveAsync(2026, 12, new Dictionary<BudgetGroup, decimal?> { [BudgetGroup.Food] = 650m, [BudgetGroup.Utilities] = 250m }, default));

            await EveryoneSyncsAsync(desktop, phone);

            foreach (var device in new[] { desktop, phone })
            {
                var budgets = await device.ReadAsync(db => db.Set<MonthlyBudget>().Where(b => b.Year == 2026 && b.Month == 12).ToListAsync());
                var plan = Assert.Single(budgets).Lines.ToDictionary(l => l.Group, l => l.Amount);
                Assert.Equal(650m, plan[BudgetGroup.Food]);       // both planned it: the later plan
                Assert.Equal(100m, plan[BudgetGroup.Clothes]);    // only the computer planned it
                Assert.Equal(250m, plan[BudgetGroup.Utilities]);  // only the phone planned it
            }
        }
    }

    [Fact]
    public async Task NewRatesFromTheSameDay_EnteredOnBothWhileApart_AreOneSet()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            var draft = await desktop.RunAsync<IStatutoryRatesService, StatutoryRatesInput>(s => s.DraftNextAsync(default));
            var fromNewYear = draft with { ValidFrom = new DateOnly(2027, 1, 1) };
            await desktop.RunAsync<IStatutoryRatesService, Guid>(s => s.SaveAsync(null, fromNewYear with { MinimumInsurableIncome = 600m }, default));
            _time.Advance(TimeSpan.FromMinutes(1));
            await phone.RunAsync<IStatutoryRatesService, Guid>(s => s.SaveAsync(null, fromNewYear with { MinimumInsurableIncome = 620m }, default));

            await EveryoneSyncsAsync(desktop, phone);

            foreach (var device in new[] { desktop, phone })
            {
                var sets = await device.ReadAsync(db => db.StatutoryRates.Where(r => r.ValidFrom == new DateOnly(2027, 1, 1)).Select(r => r.MinimumInsurableIncome).ToListAsync());
                Assert.Equal([620m], sets);
            }
        }
    }

    [Fact]
    public async Task TheSameNewEtf_BoughtOnBothWhileApart_IsOnePosition_WithBothPurchases()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            var broker = await desktop.RunAsync<AccountService, Guid>(a => a.CreateAsync(new AccountInput("Брокер", AccountType.Brokerage, "EUR", null, 0m, false), default));
            await EveryoneSyncsAsync(desktop, phone);

            var etf = new NewInstrument("SXR8.DE", "iShares Core S&P 500", "EUR", InstrumentType.Etf, "IE00B5BMR087", PriceSource.Yahoo);
            await desktop.RunAsync<InvestmentService, Guid>(i => i.RecordTradeAsync(new TradeInput(broker, null, etf, false, _time.GetUtcNow(), 1m, 600m, 1m), default));
            _time.Advance(TimeSpan.FromMinutes(1));
            await phone.RunAsync<InvestmentService, Guid>(i => i.RecordTradeAsync(new TradeInput(broker, null, etf, false, _time.GetUtcNow(), 0.5m, 610m, 1m), default));

            await EveryoneSyncsAsync(desktop, phone);

            foreach (var device in new[] { desktop, phone })
            {
                var instruments = await device.ReadAsync(db => db.Set<Instrument>().Where(i => i.QuoteSymbol == "SXR8.DE").Select(i => i.Id).ToListAsync());
                var holdings = await device.ReadAsync(db => db.Set<Holding>().ToListAsync());
                Assert.Single(instruments);
                var holding = Assert.Single(holdings);
                Assert.Equal(instruments[0], holding.InstrumentId);
                Assert.Equal(1.5m, holding.Quantity);
                Assert.Equal(0, await device.ReadAsync(db => db.Set<FamilyFinance.Infrastructure.Sync.SyncPendingRow>().CountAsync()));
            }
        }
    }

    [Fact]
    public async Task TheSamePayment_ImportedOnBothWhileApart_IsThereOnce()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            var card = await desktop.RunAsync<AccountService, Guid>(a => a.CreateAsync(new AccountInput("Карта", AccountType.Card, "EUR", null, 100m, false), default));
            await EveryoneSyncsAsync(desktop, phone);

            foreach (var device in new[] { desktop, phone })
            {
                await device.WriteAsync(db =>
                {
                    var payment = Transaction.Adjustment(Guid.NewGuid(), _time.GetUtcNow(), new Money(-25m, new Currency("EUR")), card, Ownership.Shared, "Аптека");
                    payment.MarkImported("bank:2026-12-03:0001");
                    db.Transactions.Add(payment);
                });
                _time.Advance(TimeSpan.FromMinutes(1));
            }

            await EveryoneSyncsAsync(desktop, phone);

            foreach (var device in new[] { desktop, phone })
            {
                Assert.Equal(1, await device.ReadAsync(db => db.Transactions.CountAsync(t => t.ExternalReference == "bank:2026-12-03:0001")));
            }

            var onDesktop = await desktop.ReadAsync(db => db.Transactions.Select(t => t.Id).OrderBy(i => i).ToListAsync());
            Assert.Equal(onDesktop, await phone.ReadAsync(db => db.Transactions.Select(t => t.Id).OrderBy(i => i).ToListAsync()));
        }
    }

    [Fact]
    public async Task ARowAnOlderVersionRefused_IsWrittenOnce_FromTheLog()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            var savings = await desktop.RunAsync<AccountService, Guid>(a => a.CreateAsync(new AccountInput("Спестовна", AccountType.Savings, "EUR", null, 0m, false), default));
            await EveryoneSyncsAsync(desktop, phone);

            // As on a phone whose older version refused the account (its name was taken there): in the log, not in the data.
            await phone.WriteAsync(async db =>
            {
                await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Accounts\" WHERE \"Name\" = 'Спестовна'");
                await db.Database.ExecuteSqlRawAsync("DELETE FROM \"SyncState\" WHERE \"Key\" = 'sync.retried-unique'");
            });
            Assert.False(await phone.ReadAsync(db => db.Accounts.AnyAsync(a => a.Id == savings)));

            await phone.SyncAsync();

            Assert.True(await phone.ReadAsync(db => db.Accounts.AnyAsync(a => a.Id == savings)));
        }
    }

    /// <summary>Enough rounds that what one device decides on receiving reaches the other too.</summary>
    private static async Task EveryoneSyncsAsync(params Computer[] devices)
    {
        for (var round = 0; round < 3; round++)
        {
            foreach (var device in devices)
            {
                await device.SyncAsync();
            }
        }
    }
}
