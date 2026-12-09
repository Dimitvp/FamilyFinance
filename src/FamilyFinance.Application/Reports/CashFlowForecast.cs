namespace FamilyFinance.Application.Reports;

/// <summary>One kind of money flow in or out of the everyday accounts, month by month.</summary>
/// <param name="Name">A category ("Храна"), or the other account of a transfer ("→ Авариен фонд").</param>
/// <param name="PastMonths">Net amount in each of the last complete months (positive = in).</param>
/// <param name="ThisMonth">Net amount so far this month.</param>
public sealed record CashFlowHistory(string Name, IReadOnlyList<decimal> PastMonths, decimal ThisMonth);

/// <summary>What is still expected this month for one flow, judged by its usual monthly amount.</summary>
public sealed record CashFlowItem(string Name, decimal Usual, decimal SoFar, decimal Expected);

/// <param name="Liquid">Money in the everyday accounts now (current, cards, cash; not the emergency fund).</param>
/// <param name="Still">The flows still expected, largest first.</param>
public sealed record CashFlowForecast(decimal Liquid, decimal ExpectedIn, decimal ExpectedOut, IReadOnlyList<CashFlowItem> Still, int MonthsUsed)
{
    public decimal ExpectedEnd => Liquid + ExpectedIn + ExpectedOut;
}

/// <summary>
/// Expected money in the everyday accounts at the end of the month: what is there now, plus each regular flow's
/// usual monthly amount minus what of it already happened. Regular means it happened in most of the last months,
/// so a one-off (a holiday, a repair) does not count on happening again. An estimate from the past, not a plan.
/// </summary>
public static class CashFlowForecasting
{
    /// <summary>Complete months the usual amounts are taken from.</summary>
    public const int Months = 3;

    public static CashFlowForecast Build(decimal liquid, IReadOnlyList<CashFlowHistory> flows)
    {
        ArgumentNullException.ThrowIfNull(flows);
        var still = new List<CashFlowItem>();
        foreach (var flow in flows.Where(IsRegular))
        {
            var usual = decimal.Round(flow.PastMonths.Average(), 2);
            var expected = usual >= 0m
                ? Math.Max(0m, usual - flow.ThisMonth)
                : Math.Min(0m, usual - flow.ThisMonth);
            if (expected != 0m)
            {
                still.Add(new CashFlowItem(flow.Name, usual, flow.ThisMonth, expected));
            }
        }

        return new CashFlowForecast(
            liquid,
            still.Where(i => i.Expected > 0m).Sum(i => i.Expected),
            still.Where(i => i.Expected < 0m).Sum(i => i.Expected),
            [.. still.OrderByDescending(i => Math.Abs(i.Expected))],
            flows.Count == 0 ? 0 : flows.Max(f => f.PastMonths.Count));
    }

    /// <summary>Happened in more than half of the past months.</summary>
    public static bool IsRegular(CashFlowHistory flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return flow.PastMonths.Count > 0 && flow.PastMonths.Count(m => m != 0m) * 2 > flow.PastMonths.Count;
    }
}
