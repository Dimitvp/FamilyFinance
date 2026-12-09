namespace FamilyFinance.Application.Reports;

/// <summary>A loan as the payoff plan needs it.</summary>
/// <param name="AnnualRatePercent">Yearly interest in percent, as in the contract.</param>
/// <param name="Payment">The monthly installment.</param>
public sealed record Debt(string Name, decimal Balance, decimal AnnualRatePercent, decimal Payment);

public enum PayoffOrder
{
    /// <summary>Everyone pays only their own installment; nothing extra.</summary>
    AsScheduled,

    /// <summary>Extra money to the highest interest first ("лавина") — the least interest overall.</summary>
    HighestRateFirst,

    /// <summary>Extra money to the smallest balance first ("снежна топка") — the first loan is gone soonest.</summary>
    SmallestFirst,
}

/// <param name="Months">Months until the last loan is paid; null when it would take more than the horizon.</param>
/// <param name="PaidOff">Each loan and the month (1-based) it is paid off, in that order.</param>
public sealed record PayoffPlan(PayoffOrder Order, int? Months, decimal TotalInterest, IReadOnlyList<(string Name, int Month)> PaidOff);

/// <summary>
/// Which loan to pay off first (Finance Hub idea, ROADMAP 7). Month by month: interest is added, every loan gets
/// its installment, and the extra money — plus the installments of loans already paid off — goes to one loan in the
/// chosen order. A simplified model (fixed rate, interest monthly on the balance); the bank's plan is exact.
/// </summary>
public static class DebtPayoff
{
    public const int HorizonMonths = 600;

    public static PayoffPlan Simulate(IReadOnlyList<Debt> debts, decimal extraPerMonth, PayoffOrder order)
    {
        ArgumentNullException.ThrowIfNull(debts);
        ArgumentOutOfRangeException.ThrowIfNegative(extraPerMonth);
        var balances = debts.Select(d => d.Balance).ToArray();
        var queue = order switch
        {
            PayoffOrder.HighestRateFirst => debts.Select((d, i) => i).OrderByDescending(i => debts[i].AnnualRatePercent).ThenBy(i => debts[i].Balance).ToList(),
            PayoffOrder.SmallestFirst => debts.Select((d, i) => i).OrderBy(i => debts[i].Balance).ThenByDescending(i => debts[i].AnnualRatePercent).ToList(),
            _ => [],
        };
        var budget = order == PayoffOrder.AsScheduled ? 0m : debts.Sum(d => d.Payment) + extraPerMonth;
        var interest = 0m;
        var paidOff = new List<(string, int)>();
        var finished = new HashSet<int>();

        for (var month = 1; month <= HorizonMonths && balances.Any(b => b > 0m); month++)
        {
            var left = budget;
            for (var i = 0; i < debts.Count; i++)
            {
                if (balances[i] <= 0m)
                {
                    continue;
                }

                var charged = decimal.Round(balances[i] * debts[i].AnnualRatePercent / 1200m, 2);
                interest += charged;
                var pay = Math.Min(debts[i].Payment, balances[i] + charged);
                balances[i] += charged - pay;
                left -= pay;
            }

            foreach (var i in queue)
            {
                if (left <= 0m)
                {
                    break;
                }

                var pay = Math.Min(left, Math.Max(0m, balances[i]));
                balances[i] -= pay;
                left -= pay;
            }

            for (var i = 0; i < debts.Count; i++)
            {
                if (balances[i] <= 0m && finished.Add(i))
                {
                    paidOff.Add((debts[i].Name, month));
                }
            }
        }

        var done = balances.All(b => b <= 0m);
        return new PayoffPlan(order, done ? paidOff.Max(p => p.Item2) : null, interest, paidOff);
    }
}
