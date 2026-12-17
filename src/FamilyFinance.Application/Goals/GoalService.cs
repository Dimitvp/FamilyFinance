using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Application.Goals;

/// <param name="Why">Why it matters - the value behind it.</param>
/// <param name="SavedElsewhere">Money for it kept outside the app's accounts.</param>
/// <param name="ExpectedReturnPercent">Yearly return on the money in it, when invested.</param>
public sealed record GoalInput(
    string Name,
    string? Why,
    decimal Target,
    DateOnly? By,
    Guid? OwnerMemberId,
    IReadOnlyList<Guid> AccountIds,
    decimal SavedElsewhere = 0m,
    decimal? ExpectedReturnPercent = null);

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
    IReadOnlyList<string>? SharedAccountNames = null)
{
    public bool IsAchieved => AchievedOn is not null;

    /// <summary>Accounts that fill another open goal too: their money is counted for both.</summary>
    public IReadOnlyList<string> SharedAccounts => SharedAccountNames ?? [];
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
                var saved = linked.Sum(b => InBase(b.Value, b.Currency)) + InBase(g.SavedElsewhere.Amount, g.SavedElsewhere.Currency.Code);
                var monthlyPace = linked.Sum(b => InBase(pace.GetValueOrDefault(b.Id), b.Currency));
                var target = InBase(g.Target.Amount, g.Target.Currency.Code);
                var plan = GoalPlanner.Plan(new GoalFigures(target, saved, g.By, monthlyPace, g.ExpectedReturnPercent), today);
                return new GoalView(
                    g.Id, g.Name, g.Why, g.HorizonOn(today), g.Owner.MemberId, target, saved, g.By, monthlyPace, g.ExpectedReturnPercent,
                    g.AccountIds, [.. linked.Select(b => b.Name)], g.SavedElsewhere.Amount, g.AchievedOn, plan);
            })
            .OrderBy(g => g.IsAchieved)
            .ThenBy(g => g.By ?? DateOnly.MaxValue)
            .ToList();
        var used = views.Where(v => !v.IsAchieved).SelectMany(v => v.AccountIds).GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        views = [.. views.Select(v => v.IsAchieved ? v : v with
        {
            SharedAccountNames = [.. v.AccountIds.Where(used.Contains).Where(balances.ContainsKey).Select(id => balances[id].Name)],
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

    private static void Apply(Goal goal, GoalInput input)
    {
        goal.Describe(input.Name, input.Why);
        goal.FundFrom(input.AccountIds);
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
