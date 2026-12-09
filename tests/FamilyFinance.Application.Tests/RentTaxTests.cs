using FamilyFinance.Application.Assets;

namespace FamilyFinance.Application.Tests;

public sealed class RentTaxTests
{
    [Theory]
    [InlineData(4_320, 388.80)] // 360 a month for a year: 10 % on 90 % of the rent
    [InlineData(0, 0)]
    public void Rent_IsTaxedAtTenPercentAfterTenPercentCosts(decimal rent, decimal tax) =>
        Assert.Equal(tax, RentTax.On(rent));
}
