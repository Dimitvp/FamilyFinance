using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Domain.Tests;

public sealed class InvestmentCakeTests
{
    [Fact]
    public void Targets_MustAddUpToAHundred()
    {
        Assert.Throws<DomainException>(() => CakeTargets.Checked(new CakeTargets(20m, 10m, 50m, 10m, 5m)));
        Assert.Equal(60m, CakeTargets.Checked(new CakeTargets(10m, 10m, 60m, 15m, 5m)).BroadIndex);
    }

    [Theory]
    [InlineData(InstrumentType.Etf, CakeLayer.BroadIndex)]
    [InlineData(InstrumentType.Stock, CakeLayer.Cherry)]
    [InlineData(InstrumentType.Crypto, CakeLayer.Cherry)]
    [InlineData(InstrumentType.PhysicalGold, CakeLayer.Gold)]
    public void ALayer_FollowsTheType_UntilChosen(InstrumentType type, CakeLayer expected)
    {
        var instrument = new Instrument(Guid.NewGuid(), "X.DE", "X", Currency.Eur, type);
        Assert.Equal(expected, instrument.CakeLayerOrDefault);

        instrument.PlaceInCake(CakeLayer.Glaze);
        Assert.Equal(CakeLayer.Glaze, instrument.CakeLayerOrDefault);
    }
}
