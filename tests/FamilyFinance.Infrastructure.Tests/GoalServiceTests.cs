using FamilyFinance.Application.Accounts;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Goals;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class GoalServiceTests : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2026, 12, 4);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task Saved_IsTheLinkedAccountsPlusWhatIsKeptElsewhere()
    {
        var pot = await CreateAccountAsync("Почивка", 600m);
        _ = await CreateAccountAsync("Разплащателна", 2_000m);
        await Run(s => s.CreateAsync(new GoalInput("Море", "Време с детето", 1_200m, new DateOnly(2027, 6, 30), null, [pot], SavedElsewhere: 100m), default));

        var overview = await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default));

        var goal = Assert.Single(overview.Goals);
        Assert.Equal((700m, GoalHorizon.ShortTerm, "Време с детето"), (goal.Saved, goal.Horizon, goal.Why));
        Assert.Equal(["Почивка"], goal.AccountNames);
        Assert.Equal(71.43m, goal.Plan.NeededPerMonth); // 500 over 7 months
        Assert.Equal(71.43m, overview.NeededPerMonth);
        Assert.Null(overview.UsualLeftOver); // no history yet, so nothing to judge it by
        Assert.True(overview.IsRealistic);
    }

    [Fact]
    public async Task SetAsideMoney_CountsOnlyWhatWasSetAside_NotTheAccountsWholeBalance()
    {
        var card = await CreateAccountAsync("Allianz Card", 2_000m);
        var cash = await CreateAccountAsync("Кеш", 400m);
        await Run(s => s.CreateAsync(new GoalInput("Плочка", null, 350m, new DateOnly(2027, 3, 8), null, [], SetAsides: [
            new GoalSetAside(Guid.NewGuid(), Today.AddMonths(-1), card, 100m),
            new GoalSetAside(Guid.NewGuid(), Today, cash, 50m),
        ]), default));

        var goal = Assert.Single((await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default))).Goals);

        Assert.Equal(150m, goal.Saved); // not 2 400 - the accounts hold other money too
        Assert.Equal(150m, goal.SetAsideTotal);
        Assert.Equal(25m, goal.MonthlyPace); // 150 over the last 6 months
        Assert.Equal(["Кеш", "Allianz Card"], goal.SetAsides.Select(s => s.AccountName));
        Assert.Empty(goal.AccountNames);
        Assert.Empty(goal.OverdrawnAccounts);
    }

    [Fact]
    public async Task SettingAsideMoreThanAnAccountHolds_IsFlagged()
    {
        var cash = await CreateAccountAsync("Кеш", 100m);
        await Run(s => s.CreateAsync(new GoalInput("Море", null, 2_000m, Today.AddYears(1), null, [], SetAsides: [new GoalSetAside(Guid.NewGuid(), Today, cash, 80m)]), default));
        await Run(s => s.CreateAsync(new GoalInput("Кола", null, 9_000m, Today.AddYears(3), null, [], SetAsides: [new GoalSetAside(Guid.NewGuid(), Today, cash, 70m)]), default));

        var goals = (await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default))).Goals;

        Assert.All(goals, g => Assert.Equal(["Кеш"], g.OverdrawnAccounts));
    }

    [Fact]
    public async Task AnUpdateWithoutSetAsides_KeepsThem()
    {
        var cash = await CreateAccountAsync("Кеш", 400m);
        var id = await Run(s => s.CreateAsync(new GoalInput("Море", null, 2_000m, Today.AddYears(1), null, [], SetAsides: [new GoalSetAside(Guid.NewGuid(), Today, cash, 80m)]), default));
        await Run(s => s.UpdateAsync(id, new GoalInput("Море", "почивка", 2_000m, Today.AddYears(1), null, []), default));

        Assert.Equal(80m, (await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default))).Goals.Single().Saved);
    }

    [Fact]
    public async Task TwoGoalsOnOneAccount_AreFlagged_BecauseItsMoneyCountsForBoth()
    {
        var pot = await CreateAccountAsync("Спестовна", 1_000m);
        await Run(s => s.CreateAsync(new GoalInput("Море", null, 2_000m, Today.AddYears(1), null, [pot]), default));
        await Run(s => s.CreateAsync(new GoalInput("Кола", null, 9_000m, Today.AddYears(3), null, [pot]), default));

        var goals = (await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default))).Goals;

        Assert.All(goals, g => Assert.Equal(["Спестовна"], g.SharedAccounts));
    }

    [Fact]
    public async Task AnAchievedGoal_NoLongerAsksForMoney()
    {
        var id = await Run(s => s.CreateAsync(new GoalInput("Кола", null, 10_000m, Today.AddYears(2), null, []), default));
        await Run(s => s.MarkAchievedAsync(id, default));

        var overview = await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default));

        Assert.True(overview.Goals.Single().IsAchieved);
        Assert.Equal(0m, overview.NeededPerMonth);
    }

    [Fact]
    public async Task Update_ChangesTheGoal_AndDeleteRemovesIt()
    {
        var id = await Run(s => s.CreateAsync(new GoalInput("Кола", null, 10_000m, Today.AddYears(2), null, []), default));
        await Run(s => s.UpdateAsync(id, new GoalInput("По-добра кола", "Безопасност", 15_000m, Today.AddYears(12), null, [], ExpectedReturnPercent: 6m), default));

        var goal = (await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default))).Goals.Single();
        Assert.Equal(("По-добра кола", 15_000m, GoalHorizon.LongTerm, 6m), (goal.Name, goal.Target, goal.Horizon, goal.ExpectedReturnPercent));

        await Run(s => s.DeleteAsync(id, default));
        Assert.Empty((await Run(s => s.ListAsync(OwnerFilter.Everyone, Today, default))).Goals);
    }

    private async Task<Guid> CreateAccountAsync(string name, decimal balance)
    {
        await using var db = Context();
        return await new AccountService(new AccountRepository(db), new TransactionRepository(db), db)
            .CreateAsync(new AccountInput(name, AccountType.Savings, "EUR", null, balance, false), default);
    }

    private async Task<T> Run<T>(Func<GoalService, Task<T>> work)
    {
        await using var db = Context();
        var baseCurrency = new BaseCurrency();
        var service = new GoalService(
            new GoalRepository(db),
            new EfAccountQueries(db),
            new EfTransactionQueries(db, TimeZoneInfo.Utc, baseCurrency),
            new CurrencyRateRepository(db),
            baseCurrency,
            db,
            TimeProvider.System);
        return await work(service);
    }

    private async Task Run(Func<GoalService, Task> work) => await Run(async s => { await work(s); return 0; });

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
}
