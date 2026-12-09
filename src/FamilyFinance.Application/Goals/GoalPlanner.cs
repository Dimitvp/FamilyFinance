namespace FamilyFinance.Application.Goals;

/// <summary>What a goal's plan is worked out from, all in the base currency.</summary>
/// <param name="Saved">In the goal's accounts (at today's value) plus what is kept elsewhere.</param>
/// <param name="MonthlyPace">What went into the goal's accounts per month lately (deposits minus withdrawals).</param>
/// <param name="ReturnPercent">Expected yearly return on the money in the goal; null when it is not invested.</param>
public sealed record GoalFigures(decimal Target, decimal Saved, DateOnly? By, decimal MonthlyPace, decimal? ReturnPercent = null);

/// <param name="NeededPerMonth">What has to go in each month to make it by the date; null without a date or once reached.</param>
/// <param name="ReachedAround">When it is reached at the recent pace; null when it would not be.</param>
/// <param name="OnTrack">The recent pace reaches it by the date (or, without a date, at all).</param>
public sealed record GoalPlan(decimal Percent, decimal Remaining, int? MonthsLeft, decimal? NeededPerMonth, DateOnly? ReachedAround, bool IsReached, bool OnTrack);

/// <summary>
/// Plans a goal the way „Умни пари“ sets one: an amount, a date, and what to put aside each month. Money that is
/// invested is assumed to grow at its expected return, compounded monthly; the pace is the past, not a promise.
/// </summary>
public static class GoalPlanner
{
    /// <summary>How many months the recent pace is averaged over.</summary>
    public const int PaceMonths = 6;

    /// <summary>Further than this the pace is taken as "never".</summary>
    public const int MaxMonths = 100 * 12;

    public static GoalPlan Plan(GoalFigures goal, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(goal);
        var remaining = Math.Max(0m, goal.Target - goal.Saved);
        var percent = goal.Target <= 0m ? 0m : Math.Min(100m, decimal.Round(goal.Saved / goal.Target * 100m, 1));
        if (remaining == 0m)
        {
            return new GoalPlan(percent, 0m, null, null, today, IsReached: true, OnTrack: true);
        }

        var monthlyRate = (goal.ReturnPercent ?? 0m) / 100m / 12m;
        int? monthsLeft = goal.By is { } by ? Math.Max(1, MonthsBetween(today, by)) : null;
        decimal? needed = monthsLeft is { } months ? decimal.Round(NeededPerMonth(goal.Target, goal.Saved, monthlyRate, months), 2) : null;
        var reached = ReachedAfter(goal.Target, goal.Saved, goal.MonthlyPace, monthlyRate) is { } after ? today.AddMonths(after) : (DateOnly?)null;
        var onTrack = reached is { } at && (goal.By is not { } deadline || at <= deadline);
        return new GoalPlan(percent, remaining, monthsLeft, needed, reached, IsReached: false, onTrack);
    }

    /// <summary>The monthly amount that, with what is saved growing alongside, reaches the target in <paramref name="months"/>.</summary>
    public static decimal NeededPerMonth(decimal target, decimal saved, decimal monthlyRate, int months)
    {
        if (monthlyRate == 0m)
        {
            return Math.Max(0m, (target - saved) / months);
        }

        var growth = Pow(1m + monthlyRate, months);
        var shortfall = target - saved * growth;
        return shortfall <= 0m ? 0m : shortfall * monthlyRate / (growth - 1m);
    }

    /// <summary>Whole months from <paramref name="from"/> to <paramref name="to"/>, counting a started month.</summary>
    public static int MonthsBetween(DateOnly from, DateOnly to)
    {
        var months = ((to.Year - from.Year) * 12) + to.Month - from.Month;
        return to.Day > from.Day ? months + 1 : months;
    }

    private static int? ReachedAfter(decimal target, decimal saved, decimal pace, decimal monthlyRate)
    {
        var value = saved;
        for (var month = 1; month <= MaxMonths; month++)
        {
            value += value * monthlyRate + pace;
            if (value >= target)
            {
                return month;
            }

            if (value <= 0m && pace <= 0m)
            {
                return null;
            }
        }

        return null;
    }

    private static decimal Pow(decimal value, int power)
    {
        var result = 1m;
        for (var i = 0; i < power; i++)
        {
            result *= value;
        }

        return result;
    }
}
