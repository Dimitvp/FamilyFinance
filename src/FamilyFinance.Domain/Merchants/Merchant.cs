using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Merchants;

public enum MerchantAliasSource
{
    /// <summary>Name printed on the fiscal receipt ("Фантастико Ф42").</summary>
    Receipt,

    /// <summary>Descriptor in the bank statement ("FANTASTICO GROUP LTD", "VETCLINIC 7").</summary>
    BankStatement,

    /// <summary>What the user calls it ("Патрончето", "денонощното на Домко").</summary>
    Colloquial,
}

public sealed record MerchantAlias(string Text, MerchantAliasSource Source);

/// <summary>
/// A shop or service provider. The same shop appears under different names on the receipt, in the bank
/// statement and in the user's own notes; all of them are kept as aliases so that matching and reports
/// treat them as one merchant and show the name the user actually uses.
/// </summary>
public sealed class Merchant : Entity
{
    private readonly List<MerchantAlias> _aliases = [];

    public Merchant(Guid id, string displayName, string? legalName = null, string? eik = null)
        : base(id)
    {
        DisplayName = Guard.NotBlank(displayName, nameof(displayName));
        LegalName = legalName?.Trim();
        Eik = eik is null ? null : ValidateEik(eik);
    }

    private Merchant()
    {
        DisplayName = string.Empty;
    }

    /// <summary>Name shown in the app - the colloquial one the user chose.</summary>
    public string DisplayName { get; private set; }

    public string? LegalName { get; private set; }

    /// <summary>Bulgarian company id (ЕИК/БУЛСТАТ), or a foreign tax id for receipts abroad.</summary>
    public string? Eik { get; private set; }

    public Guid? DefaultCategoryId { get; private set; }

    public IReadOnlyList<MerchantAlias> Aliases => _aliases;

    /// <summary>Changes the name shown; the old one stays as an alias, so whoever still types it means this merchant.</summary>
    public void Rename(string displayName)
    {
        var former = DisplayName;
        DisplayName = Guard.NotBlank(displayName, nameof(displayName));
        if (!string.Equals(former, DisplayName, StringComparison.OrdinalIgnoreCase))
        {
            AddAlias(former, MerchantAliasSource.Colloquial);
        }
    }

    /// <summary>Takes over another merchant's names when the two turn out to be the same; what this one lacks comes from it.</summary>
    public void Absorb(Merchant other)
    {
        ArgumentNullException.ThrowIfNull(other);
        AddAlias(other.DisplayName, MerchantAliasSource.Colloquial);
        if (other.LegalName is { Length: > 0 } legalName)
        {
            AddAlias(legalName, MerchantAliasSource.Receipt);
        }

        foreach (var alias in other.Aliases)
        {
            AddAlias(alias.Text, alias.Source);
        }

        LegalName ??= other.LegalName;
        Eik ??= other.Eik;
        DefaultCategoryId ??= other.DefaultCategoryId;
    }

    public void SetDefaultCategory(Guid? categoryId) => DefaultCategoryId = categoryId;

    public void AddAlias(string text, MerchantAliasSource source)
    {
        var alias = new MerchantAlias(Guard.NotBlank(text, nameof(text)), source);
        if (!_aliases.Any(a => a.Source == source && string.Equals(a.Text, alias.Text, StringComparison.OrdinalIgnoreCase)))
        {
            _aliases.Add(alias);
        }
    }

    public void RemoveAlias(MerchantAlias alias) => _aliases.Remove(alias);

    /// <summary>True when the text is exactly the merchant's name or one of its aliases (case aside).</summary>
    public bool IsNamed(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var name = text.Trim();
        return string.Equals(name, DisplayName, StringComparison.OrdinalIgnoreCase)
            || _aliases.Any(a => string.Equals(name, a.Text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when the text names this merchant: same EIK, or contains one of its aliases.</summary>
    public bool IsKnownAs(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return string.Equals(text.Trim(), DisplayName, StringComparison.OrdinalIgnoreCase)
            || (Eik is not null && text.Contains(Eik, StringComparison.Ordinal))
            || _aliases.Any(a => text.Contains(a.Text, StringComparison.OrdinalIgnoreCase));
    }

    private static string ValidateEik(string eik)
    {
        var value = Guard.NotBlank(eik, nameof(eik));
        if (value.Length is < 8 or > 15 || !value.All(char.IsAsciiLetterOrDigit))
        {
            throw new DomainException($"'{eik}' does not look like a company id.");
        }

        return value;
    }
}
