using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.SinkingFunds;

/// <summary>Plan for one payment in one month.</summary>
public sealed record MonthlyAllocation(int Month, Money SetAside, Money Paid, Money FundBalanceAfter)
{
    public bool IsDueMonth => Paid.IsPositive;
}

public sealed record SinkingFundPlan(ScheduledPayment Payment, IReadOnlyList<MonthlyAllocation> Months)
{
    public Money TotalSetAside => Months.Aggregate(Money.Zero(Payment.AmountPerPayment.Currency), (s, m) => s + m.SetAside);

    /// <summary>Lowest fund balance over the year; negative means the saved money did not cover a payment.</summary>
    public Money LowestBalance => Months.Select(m => m.FundBalanceAfter).MinBy(m => m.Amount);

    public bool HasShortfall => LowestBalance.Amount < 0m;
}

/// <summary>Strategy deciding how much to set aside each month for a non-monthly payment.</summary>
public interface IAllocationPolicy
{
    Money SetAsideFor(ScheduledPayment payment, int month);
}

/// <summary>
/// Even monthly saving: every month (including the due month) gets payment / period.
/// Fully funds each payment by the end of its due month.
/// </summary>
public sealed class EvenMonthlyAllocationPolicy : IAllocationPolicy
{
    public Money SetAsideFor(ScheduledPayment payment, int month)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var nextDue = DueMonthMath.NextDueOnOrAfter(payment, month);
        var period = DueMonthMath.PeriodEndingAt(payment, nextDue);
        return payment.AmountDueIn(nextDue).Divide(period);
    }
}

/// <summary>
/// Mirrors the user's spreadsheet: payment / period in every month except the due month, which shows 0.
/// The share of the due month is then paid from that month's income directly.
/// </summary>
public sealed class SkipDueMonthAllocationPolicy : IAllocationPolicy
{
    public Money SetAsideFor(ScheduledPayment payment, int month)
    {
        ArgumentNullException.ThrowIfNull(payment);
        if (payment.DueMonths.Contains(month))
        {
            return Money.Zero(payment.AmountPerPayment.Currency);
        }

        var nextDue = DueMonthMath.NextDueOnOrAfter(payment, month);
        var period = DueMonthMath.PeriodEndingAt(payment, nextDue);
        return payment.AmountDueIn(nextDue).Divide(period);
    }
}

/// <summary>Builds a 12-month set-aside / pay / balance plan for scheduled payments.</summary>
public sealed class SinkingFundPlanner
{
    private readonly IAllocationPolicy _policy;

    public SinkingFundPlanner(IAllocationPolicy policy) =>
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));

    public SinkingFundPlan Plan(ScheduledPayment payment, Money openingBalance, int startMonth = 1)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var balance = openingBalance;
        var months = new List<MonthlyAllocation>(12);

        foreach (var month in Enumerable.Range(0, 12).Select(offset => ((startMonth - 1 + offset) % 12) + 1))
        {
            var setAside = payment.IsMonthly ? Money.Zero(balance.Currency) : _policy.SetAsideFor(payment, month);
            var paid = payment.IsMonthly ? Money.Zero(balance.Currency) : payment.AmountDueIn(month);
            balance = balance + setAside - paid;
            months.Add(new MonthlyAllocation(month, setAside, paid, balance));
        }

        return new SinkingFundPlan(payment, months);
    }
}

internal static class DueMonthMath
{
    public static int NextDueOnOrAfter(ScheduledPayment payment, int month) =>
        Enumerable.Range(0, 12)
            .Select(offset => ((month - 1 + offset) % 12) + 1)
            .First(payment.DueMonths.Contains);

    /// <summary>Number of months since the previous due month, ending with (and including) <paramref name="dueMonth"/>.</summary>
    public static int PeriodEndingAt(ScheduledPayment payment, int dueMonth)
    {
        for (var back = 1; back <= 12; back++)
        {
            var candidate = ((dueMonth - 1 - back + 12) % 12) + 1;
            if (payment.DueMonths.Contains(candidate))
            {
                return back;
            }
        }

        return 12;
    }
}
