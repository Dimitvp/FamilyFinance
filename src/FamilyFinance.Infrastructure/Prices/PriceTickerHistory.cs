using FamilyFinance.Application.Investments;
using FamilyFinance.Domain.Investments;
using PriceTicker.Core.History;

namespace FamilyFinance.Infrastructure.Prices;

/// <summary>
/// Prices through the PriceTicker history providers: for months, the last price of each day; within a day or a week,
/// every point as the source gives it (Yahoo: 5 or 30 minutes apart).
/// </summary>
internal sealed class PriceTickerHistory(IPriceHistoryService service, TimeZoneInfo timeZone) : IPriceHistory, IIntradayPrices
{
    async Task<IReadOnlyList<IntradaySeries>> IIntradayPrices.GetAsync(IReadOnlyList<Instrument> instruments, HistoryRange range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instruments);
        var requests = instruments.Where(i => i.Source is PriceSource.Yahoo or PriceSource.TwelveData).Select(TickerInstruments.From).ToList();
        if (requests.Count == 0)
        {
            return [];
        }

        var results = await service.GetHistoryAsync(requests, ToChartRange(range), cancellationToken).ConfigureAwait(false);
        return results.Select(r =>
        {
            var id = Guid.ParseExact(r.Instrument.Id, "N");
            return r switch
            {
                HistoryAvailable a => new IntradaySeries(id, [.. a.History.Points.Select(p => (p.Time, p.Price))], null),
                HistoryUnavailable u => new IntradaySeries(id, [], u.Reason),
                _ => new IntradaySeries(id, [], "Няма история."),
            };
        }).ToList();
    }

    public async Task<IReadOnlyList<PriceSeries>> GetAsync(IReadOnlyList<Instrument> instruments, HistoryRange range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instruments);
        var requests = instruments.Where(i => i.Source is PriceSource.Yahoo or PriceSource.TwelveData).Select(TickerInstruments.From).ToList();
        if (requests.Count == 0)
        {
            return [];
        }

        var results = await service.GetHistoryAsync(requests, ToChartRange(range), cancellationToken).ConfigureAwait(false);
        return results.Select(r =>
        {
            var id = Guid.ParseExact(r.Instrument.Id, "N");
            return r switch
            {
                HistoryAvailable a => new PriceSeries(id, DailyCloses(a.History.Points), null),
                HistoryUnavailable u => new PriceSeries(id, [], u.Reason),
                _ => new PriceSeries(id, [], "Няма история."),
            };
        }).ToList();
    }

    internal static ChartRange ToChartRange(HistoryRange range) => range switch
    {
        HistoryRange.Day => ChartRange.Day,
        HistoryRange.Week => ChartRange.Week,
        HistoryRange.ThreeMonths => ChartRange.ThreeMonths,
        HistoryRange.SixMonths => ChartRange.SixMonths,
        _ => ChartRange.Year,
    };

    private List<(DateOnly Day, decimal Close)> DailyCloses(IEnumerable<PricePoint> points) =>
        points
            .GroupBy(p => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(p.Time, timeZone).DateTime))
            .Select(g => (g.Key, g.OrderBy(p => p.Time).Last().Price))
            .OrderBy(p => p.Key)
            .ToList();
}
