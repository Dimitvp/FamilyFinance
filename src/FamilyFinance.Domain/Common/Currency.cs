namespace FamilyFinance.Domain.Common;

/// <summary>ISO 4217 currency code value object.</summary>
public readonly record struct Currency
{
    public static readonly Currency Eur = new("EUR");
    public static readonly Currency Bgn = new("BGN");
    public static readonly Currency Ron = new("RON");
    public static readonly Currency Usd = new("USD");

    public string Code { get; }

    public Currency(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length != 3)
        {
            throw new DomainException($"'{code}' is not a valid ISO 4217 currency code.");
        }

        Code = code.Trim().ToUpperInvariant();
    }

    public override string ToString() => Code;
}
