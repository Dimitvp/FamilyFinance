using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Household;

/// <summary>
/// Household-wide choices stored with the data (so a backup carries them): the base currency every report totals in
/// and every other currency converts to, and the settlement whose shop prices (KZP open data) are compared.
/// There is one row.
/// </summary>
public sealed class HouseholdSettings : Entity
{
    public static readonly Guid SingletonId = new("3b9e6f0c-6a51-4d1c-8f43-6f1c0f2a0001");

    public HouseholdSettings(Currency baseCurrency)
        : base(SingletonId)
    {
        BaseCurrency = baseCurrency;
    }

    private HouseholdSettings()
        : base(SingletonId)
    {
    }

    /// <summary>Sofia, where the app started; KZP identifies settlements by their EKATTE code.</summary>
    public const string DefaultSettlementCode = "68134";

    public const string DefaultSettlementName = "София";

    public Currency BaseCurrency { get; private set; }

    /// <summary>EKATTE code of the settlement whose shops are compared (KZP open data).</summary>
    public string ShopSettlementCode { get; private set; } = DefaultSettlementCode;

    public string ShopSettlementName { get; private set; } = DefaultSettlementName;

    /// <summary>The shares of the investment cake aimed for; null until set.</summary>
    public Investments.CakeTargets? CakeTargets { get; private set; }

    public void ChangeBaseCurrency(Currency currency) => BaseCurrency = currency;

    public void AimCake(Investments.CakeTargets targets) => CakeTargets = Investments.CakeTargets.Checked(targets);

    public void ChooseShopSettlement(string code, string name)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length != 5 || !code.Trim().All(char.IsAsciiDigit))
        {
            throw new DomainException($"„{code}“ не е код по ЕКАТТЕ (пет цифри).");
        }

        ShopSettlementCode = code.Trim();
        ShopSettlementName = Guard.NotBlank(name, nameof(name)).Trim();
    }
}
