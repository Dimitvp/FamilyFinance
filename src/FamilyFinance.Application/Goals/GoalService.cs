using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Application.Goals;

/// <param name="Why">Why it matters - the value behind it.</param>
/// <param name="AccountIds">Accounts kept only for the goal, counted in full.</param>
/// <param name="SavedElsewhere">Money for it kept outside the app's accounts.</param>
/// <param name="ExpectedReturnPercent">Yearly return on the money in it, when invested.</param>
/// <param name="SetAsides">What was set aside for it from accounts that hold other money too; null leaves them as they are.</param>
public sealed record GoalInput(
    string Name,
    string? Why,
    decimal Target,
    DateOnly? By,
    Guid? OwnerMemberId,
    IReadOnlyList<Guid> AccountIds,
    decimal SavedElsewhere = 0m,
    decimal? ExpectedReturnPercent = null,
    IReadOnlyList<GoalSetAside>? SetAsides = null);

/// <summary>One amount set aside for a goal, with the account's name, in the goal's currency.</summary>
public sealed record GoalSetAsideView(Guid Id, DateOnly On, Guid AccountId, string AccountName, decimal Amount);

/// <summary>A goal with where it stands, in the base currency.</summary>
public sealed record GoalView(
    Guid Id,
    string Name,
    string Why,
    GoalHorizon Horizon,
    Guid? OwnerMemberId,
    decimal Target,
    decimal Saved,
    DateOnly? By,
    decimal MonthlyPace,
    decimal? ExpectedReturnPercent,
    IReadOnlyList<Guid> AccountIds,
    IReadOnlyList<string> AccountNames,
    decimal SavedElsewhere,
    DateOnly? AchievedOn,
    GoalPlan Plan,
    IReadOnlyList<string>? SharedAccountNames = null,
    IReadOnlyList<GoalSetAsideView>? SetAsideEntries = null,
    IReadOnlyList<string>? OverdrawnAccountNames = null)
{
    public bool IsAchieved => AchievedOn is not null;

    /// <summary>Accounts kept for another open goal too: their money is counted for both.</summary>
    public IReadOnlyList<string> SharedAccounts => SharedAccountNames ?? [];

    /// <summary>What was set aside for the goal, newest first.</summary>
    public IReadOnlyList<GoalSetAsideView> SetAsides => SetAsideEntries ?? [];

    public decimal SetAsideTotal => SetAsides.Sum(s => s.Amount);

    /// <summary>Accounts where the open goals together set aside more than the account holds.</summary>
    public IReadOnlyList<string> OverdrawnAccounts => OverdrawnAccountNames ?? [];
}

/// <param name="NeededPerMonth">What all open goals with a date need each month, together.</param>
/// <param name="UsualLeftOver">Income minus spending in an average recent month; null without history.</param>
public sealed record GoalsOverview(IReadOnlyList<GoalView> Goals, decimal NeededPerMonth, decimal? UsualLeftOver)
{
    /// <summary>„Да са реалистични“: together the goals ask no more than what usually stays at the month's end.</summary>
    public bool IsRealistic => UsualLeftOver is not { } left || NeededPerMonth <= Math.Max(0m, left);
}

/// <summary>Goals as „Умни пари“ asks for them - concrete, with a date, realistic and in line with one's values.</summary>
public interface IGoalService
{
    Task<GoalsOverview> ListAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken);

    Task<Guid> CreateAsync(GoalInput input, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, GoalInput input, CancellationToken cancellationToken);

    Task MarkAchievedAsync(Guid id, CancellationToken cancellationToken);

    Task ReopenAsync(Guid id, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IGoalService"/>
public sealed class GoalService(
    IGoalRepository goals,
    IAccountQueries accounts,
    ITransactionQueries transactions,
    ICurrencyRateRepository rates,
    BaseCurrency baseCurrency,
    IUnitOfWork unitOfWork,
    TimeProvider time) : IGoalService
{
    public async Task<GoalsOverview> ListAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var currencies = new CurrencyRates(baseCurrency.Value, await rates.ListAsync(cancellationToken).ConfigureAwait(false));
        var balances = (await accounts.GetBalancesAsync(OwnerFilter.Everyone, cancellationToken).ConfigureAwait(false)).ToDictionary(b => b.Id);
        var pace = await accounts.MonthlyPaceAsync(today, GoalPlanner.PaceMonths, cancellationToken).ConfigureAwait(false);
        decimal InBase(decimal amount, string currency) => currencies.ToBase(new Money(amount, new Currency(currency)))?.Amount ?? amount;

        var views = (await goals.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(g => filter.Matches(g.Owner))
            .Select(g =>
            {
                var linked = g.AccountIds.Where(balances.ContainsKey).Select(id => balances[id]).ToList();
                var goalCurrency = g.Target.Currency.Code;
                var saved = linked.Sum(b => InBase(b.Value, b.Currency))
                    + InBase(g.SetAsideTotal, goalCurrency)
                    + InBase(g.SavedElsewhere.Amount, goalCurrency);
                var monthlyPace = linked.Sum(b => InBase(pace.GetValueOrDefault(b.Id), b.Currency)) + InBase(SetAsidePace(g, today), goalCurrency);
                var target = InBase(g.Target.Amount, goalCurrency);
                var plan = GoalPlanner.Plan(new GoalFigures(target, saved, g.By, monthlyPace, g.ExpectedReturnPercent), today);
                var setAsides = g.SetAsides
                    .OrderByDescending(s => s.On)
                    .Select(s => new GoalSetAsideView(s.Id, s.On, s.AccountId, balances.TryGetValue(s.AccountId, out var b) ? b.Name : "изтрита сметка", s.Amount))
                    .ToList();
                return new GoalView(
                    g.Id, g.Name, g.Why, g.HorizonOn(today), g.Owner.MemberId, target, saved, g.By, monthlyPace, g.ExpectedReturnPercent,
                    g.AccountIds, [.. linked.Select(b => b.Name)], g.SavedElsewhere.Amount, g.AchievedOn, plan, SetAsideEntries: setAsides);
            })
            .OrderBy(g => g.IsAchieved)
            .ThenBy(g => g.By ?? DateOnly.MaxValue)
            .ToList();
        var used = views.Where(v => !v.IsAchieved).SelectMany(v => v.AccountIds).GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var overdrawn = Overdrawn(views, balances, InBase);
        views = [.. views.Select(v => v.IsAchieved ? v : v with
        {
            SharedAccountNames = [.. v.AccountIds.Where(used.Contains).Where(balances.ContainsKey).Select(id => balances[id].Name)],
            OverdrawnAccountNames = [.. v.SetAsides.Select(s => s.AccountId).Distinct().Where(overdrawn.Contains).Select(id => balances[id].Name)],
        })];

        var needed = views.Where(v => !v.IsAchieved && !v.Plan.IsReached).Sum(v => v.Plan.NeededPerMonth ?? 0m);
        return new GoalsOverview(views, needed, await UsualLeftOverAsync(filter, today, cancellationToken).ConfigureAwait(false));
    }

    public async Task<Guid> CreateAsync(GoalInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var goal = new Goal(Guid.NewGuid(), input.Name, baseCurrency.Of(input.Target), input.By, Ownership.FromNullable(input.OwnerMemberId), time.GetUtcNow());
        Apply(goal, input);
        goals.Add(goal);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return goal.Id;
    }

    public Task UpdateAsync(Guid id, GoalInput input, CancellationToken cancellationToken) =>
        ChangeAsync(id, g =>
        {
            ArgumentNullException.ThrowIfNull(input);
            g.Retarget(new Money(input.Target, g.Target.Currency), input.By);
            g.ChangeOwner(Ownership.FromNullable(input.OwnerMemberId));
            Apply(g, input);
        }, cancellationToken);

    public Task MarkAchievedAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, g => g.MarkAchieved(DateOnly.FromDateTime(time.GetLocalNow().DateTime)), cancellationToken);

    public Task ReopenAsync(Guid id, CancellationToken cancellationToken) => ChangeAsync(id, g => g.Reopen(), cancellationToken);

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        goals.Remove(await GetAsync(id, cancellationToken).ConfigureAwait(false));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What was set aside per month over the recent months (taken back counted off), in the goal's currency.</summary>
    private static decimal SetAsidePace(Goal goal, DateOnly today)
    {
        var from = today.AddMonths(-GoalPlanner.PaceMonths);
        return decimal.Round(goal.SetAsides.Where(s => s.On > from && s.On <= today).Sum(s => s.Amount) / GoalPlanner.PaceMonths, 2);
    }

    /// <summary>Accounts where the open goals together have set aside more than the account holds now.</summary>
    private static HashSet<Guid> Overdrawn(
        IReadOnlyList<GoalView> views, Dictionary<Guid, AccountBalance> balances, Func<decimal, string, decimal> inBase) =>
        [.. views.Where(v => !v.IsAchieved)
            .SelectMany(v => v.SetAsides)
            .GroupBy(s => s.AccountId)
            .Where(g => balances.TryGetValue(g.Key, out var balance) && g.Sum(s => s.Amount) > inBase(balance.Value, balance.Currency) + 0.005m)
            .Select(g => g.Key)];

    private static void Apply(Goal goal, GoalInput input)
    {
        goal.Describe(input.Name, input.Why);
        goal.FundFrom(input.AccountIds);
        if (input.SetAsides is { } setAsides)
        {
            goal.SetAsideFrom(setAsides);
        }

        goal.SetSavedElsewhere(new Money(input.SavedElsewhere, goal.Target.Currency));
        goal.ExpectReturn(input.ExpectedReturnPercent);
    }

    /// <summary>The average of income minus spending over the last complete months that had any.</summary>
    private async Task<decimal?> UsualLeftOverAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken)
    {
        var last = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var months = (await transactions.GetTrendAsync(last.Year, last.Month, GoalPlanner.PaceMonths, filter, cancellationToken).ConfigureAwait(false))
            .Where(m => m.IncomeEur != 0m || m.ExpenseEur != 0m)
            .ToList();
        return months.Count == 0 ? null : decimal.Round(months.Average(m => m.IncomeEur - m.ExpenseEur), 2);
    }

    private async Task ChangeAsync(Guid id, Action<Goal> change, CancellationToken cancellationToken)
    {
        change(await GetAsync(id, cancellationToken).ConfigureAwait(false));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Goal> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await goals.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Goal", id);
}
