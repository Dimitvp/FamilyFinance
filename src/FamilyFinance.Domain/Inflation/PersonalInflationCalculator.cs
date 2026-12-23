using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Domain.Inflation;

/// <summary>One observed purchase: what was paid per comparable unit of a product in a month.</summary>
public sealed record PriceObservation(PricedProduct Product, DateOnly Date, decimal PricePerUnit, decimal Spent);

/// <summary>Personal price index for one month (base month = 100).</summary>
public sealed record MonthlyIndexPoint(DateOnly Month, decimal Index, decimal MonthOverMonthChangePercent, int ComparedProducts);

/// <summary>Calculates a personal price index from the household's own purchases.</summary>
public interface IPersonalInflationCalculator
{
    IReadOnlyList<MonthlyIndexPoint> Calculate(IEnumerable<PriceObservation> observations);
}

/// <summary>
/// Computes a chained Törnqvist-type personal price index from the user's own receipts.
/// Each product bought in a month is compared with its last known price, from whichever earlier month that is. The
/// changes are averaged geometrically, each weighted by the product's share of the spending both then and now: with
/// only the earlier share, stocking up during a promotion would leave the index too high once the price is back.
/// Products bought only once, or at prices too far apart to be for the same thing, never distort the index.
/// </summary>
public sealed class PersonalInflationCalculator : IPersonalInflationCalculator
{
    private const decimal BaseIndex = 100m;

    public IReadOnlyList<MonthlyIndexPoint> Calculate(IEnumerable<PriceObservation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);

        var months = observations
            .Where(o => o.PricePerUnit > 0m && o.Spent > 0m)
            .GroupBy(o => new DateOnly(o.Date.Year, o.Date.Month, 1))
            .OrderBy(g => g.Key);

        var result = new List<MonthlyIndexPoint>();
        var lastKnown = new Dictionary<PricedProduct, MonthlyPrice>();
        var index = BaseIndex;
        foreach (var month in months)
        {
            var current = Summarize(month);
            var changes = current
                .Where(p => lastKnown.ContainsKey(p.Key))
                .Select(p => new PriceChange(lastKnown[p.Key], p.Value))
                .Where(c => SameGoods.CanCompare(c.Before.AveragePrice, c.Now.AveragePrice))
                .ToList();

            // Nothing to compare: carry the index forward unchanged rather than inventing a change.
            var relative = changes.Count == 0 ? 1m : AverageRelative(changes);
            index *= relative;
            result.Add(new MonthlyIndexPoint(
                month.Key,
                decimal.Round(index, 2),
                decimal.Round((relative - 1m) * 100m, 2),
                result.Count == 0 ? current.Count : changes.Count));

            foreach (var (product, price) in current)
            {
                lastKnown[product] = price;
            }
        }

        return result;
    }

    /// <summary>Average price per unit (spend-weighted) and total spend per product within a month.</summary>
    private static Dictionary<PricedProduct, MonthlyPrice> Summarize(IEnumerable<PriceObservation> monthObservations) =>
        monthObservations
            .GroupBy(o => o.Product)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var spent = g.Sum(o => o.Spent);
                    var units = g.Sum(o => o.Spent / o.PricePerUnit);
                    return new MonthlyPrice(spent / units, spent);
                });

    private static decimal AverageRelative(List<PriceChange> changes)
    {
        var spentBefore = changes.Sum(c => c.Before.Spent);
        var spentNow = changes.Sum(c => c.Now.Spent);
        var logarithm = changes.Sum(c =>
        {
            var weight = ((c.Before.Spent / spentBefore) + (c.Now.Spent / spentNow)) / 2m;
            return (double)weight * Math.Log((double)(c.Now.AveragePrice / c.Before.AveragePrice));
        });
        return (decimal)Math.Exp(logarithm);
    }

    private sealed record MonthlyPrice(decimal AveragePrice, decimal Spent);

    private sealed record PriceChange(MonthlyPrice Before, MonthlyPrice Now);
}
