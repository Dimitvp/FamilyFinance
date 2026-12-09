using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Investments;

/// <summary>
/// A dividend paid into an investment account: the gross amount and the tax the paying country kept („удържан данък
/// при източника“). It is a record for the yearly return and the tax return; the cash itself stays in the account.
/// </summary>
public sealed class Dividend : Entity
{
    public const int MaxSymbolLength = 30;
    public const int MaxNoteLength = 200;

    public Dividend(Guid id, Guid accountId, string symbol, string? isin, DateOnly paidOn, Money gross, Money withheldAbroad, string? note = null)
        : base(id)
    {
        AccountId = accountId;
        Symbol = Checked(Guard.NotBlank(symbol, nameof(symbol)).ToUpperInvariant(), MaxSymbolLength, "Символът");
        Isin = string.IsNullOrWhiteSpace(isin) ? null : isin.Trim().ToUpperInvariant();
        PaidOn = paidOn;
        Gross = gross.IsPositive ? gross : throw new DomainException("Брутният дивидент трябва да е положителна сума.");
        if (withheldAbroad.Currency != gross.Currency)
        {
            throw new CurrencyMismatchException(gross.Currency, withheldAbroad.Currency);
        }

        WithheldAbroad = withheldAbroad.Amount >= 0m && withheldAbroad.Amount <= gross.Amount
            ? withheldAbroad
            : throw new DomainException("Удържаният данък трябва да е между нула и брутния дивидент.");
        Note = string.IsNullOrWhiteSpace(note) ? null : Checked(note.Trim(), MaxNoteLength, "Бележката");
    }

    private Dividend()
    {
        Symbol = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public string Symbol { get; private set; }

    public string? Isin { get; private set; }

    public DateOnly PaidOn { get; private set; }

    public Money Gross { get; private set; }

    public Money WithheldAbroad { get; private set; }

    public string? Note { get; private set; }

    public Money Net => Gross - WithheldAbroad;

    /// <summary>The ISIN's country (IE, US, DE…) — where the fund or company is registered, usually the paying country.</summary>
    public string? IsinCountry => Isin is { Length: >= 2 } isin ? isin[..2] : null;

    /// <summary>The same payment: the account, symbol, day and gross amount match.</summary>
    public bool IsSameAs(Guid accountId, string symbol, DateOnly paidOn, Money gross) =>
        AccountId == accountId && string.Equals(Symbol, symbol, StringComparison.OrdinalIgnoreCase) && PaidOn == paidOn && Gross == gross;

    private static string Checked(string value, int max, string what) =>
        value.Length <= max ? value : throw new DomainException($"{what} е твърде дълъг (до {max} знака).");
}
