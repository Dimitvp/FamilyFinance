namespace FamilyFinance.Domain.Inflation;

/// <summary>One observed purchase: what was paid per comparable unit of a product in a month.</summary>
public sealed record PriceObservation(Guid ProductId, DateOnly Date, decimal PricePerUnit, decimal Spent);

/// <summary>Personal price index for one month (base month = 100).</summary>
public sealed record MonthlyIndexPoint(DateOnly Month, decimal Index, decimal MonthOverMonthChangePercent, int ComparedProducts);

/// <summary>Calculates a personal price index from the household's own purchases.</summary>
public interface IPersonalInflationCalculator
{
    IReadOnlyList<MonthlyIndexPoint> Calculate(IEnumerable<PriceObservation> observations);
}

/// <summary>
/// Computes a chained Laspeyres-type personal price index from the user's own receipts.
/// For each pair of consecutive months it takes the products bought in both months,
/// weights each price relative by what was spent on that product in the earlier month,
/// and chains the results. Products bought only once never distort the index.
/// </summary>
public sealed class PersonalInflationCalculator : IPersonalInflationCalculator
{
    private const decimal BaseIndex = 100m;

    public IReadOnlyList<MonthlyIndexPoint> Calculate(IEnumerable<PriceObservation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);

        var byMonth = observations
            .Where(o => o.PricePerUnit > 0m && o.Spent > 0m)
            .GroupBy(o => new DateOnly(o.Date.Year, o.Date.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => (Month: g.Key, Products: Summarize(g)))
            .ToList();

        var result = new List<MonthlyIndexPoint>(byMonth.Count);
        if (byMonth.Count == 0)
        {
            return result;
        }

        var index = BaseIndex;
        result.Add(new MonthlyIndexPoint(byMonth[0].Month, index, 0m, byMonth[0].Products.Count));

        for (var i = 1; i < byMonth.Count; i++)
        {
            var (relative, compared) = WeightedPriceRelative(byMonth[i - 1].Products, byMonth[i].Products);
            index *= relative;
            result.Add(new MonthlyIndexPoint(
                byMonth[i].Month,
                decimal.Round(index, 2),
                decimal.Round((relative - 1m) * 100m, 2),
                compared));
        }

        return result;
    }

    /// <summary>Average price per unit (spend-weighted) and total spend per product within a month.</summary>
    private static Dictionary<Guid, (decimal AvgPrice, decimal Spent)> Summarize(IEnumerable<PriceObservation> monthObservations) =>
        monthObservations
            .GroupBy(o => o.ProductId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var spent = g.Sum(o => o.Spent);
                    var units = g.Sum(o => o.Spent / o.PricePerUnit);
                    return (spent / units, spent);
                });

    private static (decimal Relative, int Compared) WeightedPriceRelative(
        Dictionary<Guid, (decimal AvgPrice, decimal Spent)> previous,
        Dictionary<Guid, (decimal AvgPrice, decimal Spent)> current)
    {
        var common = previous.Keys.Intersect(current.Keys).ToList();
        if (common.Count == 0)
        {
            // No overlap: carry the index forward unchanged rather than inventing a change.
            return (1m, 0);
        }

        var totalWeight = common.Sum(id => previous[id].Spent);
        var relative = common.Sum(id => previous[id].Spent / totalWeight * (current[id].AvgPrice / previous[id].AvgPrice));
        return (relative, common.Count);
    }
}
