using FamilyFinance.Application.Investments;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Tests;

/// <summary>Invented prices: a bar bought on 20.11, the dealer's buyback first read on 01.12.</summary>
public sealed class BullionHistoryTests
{
    private static Instrument Bar()
    {
        var bar = new Instrument(Guid.NewGuid(), "BAR10G", "Кюлче", Currency.Eur, InstrumentType.PhysicalGold, null, PriceSource.BullionBuyback);
        bar.UsePricePages(["https://igold.bg/bar"]);
        return bar;
    }

    [Fact]
    public void BeforeTheFirstBuyback_ThePriceFollowsTheMetal_ScaledToThatBuyback()
    {
        var bar = Bar();
        bar.RecordDailyPrice(new DateOnly(2026, 12, 1), 1100m);
        IReadOnlyList<(DateOnly, decimal)> spot = [(new DateOnly(2026, 11, 20), 3600m), (new DateOnly(2026, 11, 28), 3700m), (new DateOnly(2026, 12, 1), 4000m)];

        var (series, estimatedBefore) = BullionHistory.Build(bar, spot, new DateOnly(2026, 12, 1))!.Value;

        Assert.Equal(new DateOnly(2026, 12, 1), estimatedBefore);
        Assert.Equal([990m, 1017.5m, 1100m], series.Closes.Select(c => c.Close)); // 1100 / 4000 = 0.275 × spot
    }

    [Fact]
    public void WithoutTheMetalsPrice_OnlyRealBuybacksAreShown()
    {
        var bar = Bar();
        bar.RecordDailyPrice(new DateOnly(2026, 12, 1), 1100m);
        bar.RecordDailyPrice(new DateOnly(2026, 12, 1), 1105m);
        bar.RecordDailyPrice(new DateOnly(2026, 12, 2), 1110m);

        var (series, estimatedBefore) = BullionHistory.Build(bar, [], new DateOnly(2026, 12, 2))!.Value;

        Assert.Null(estimatedBefore);
        Assert.Equal([1105m, 1110m], series.Closes.Select(c => c.Close));
    }

    [Fact]
    public void MetalInEuro_DividesByTheRateOfThatDay_CarryingItOverGaps()
    {
        var euro = BullionHistory.InEuro(
            [(new DateOnly(2026, 11, 27), 4200m), (new DateOnly(2026, 11, 28), 4300m)],
            [(new DateOnly(2026, 11, 27), 1.05m)]);

        Assert.Equal([4000m, 4095.2381m], euro.Select(e => e.Close));
    }

    [Fact]
    public void OnlyBullionKeepsDailyPrices()
    {
        var etf = new Instrument(Guid.NewGuid(), "SXR8.DE", "S&P 500", Currency.Eur, InstrumentType.Etf);
        etf.RecordDailyPrice(new DateOnly(2026, 12, 1), 600m);

        Assert.Empty(etf.DailyPrices);
    }
}
