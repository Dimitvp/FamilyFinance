using FamilyFinance.Domain.Accounts;

namespace FamilyFinance.Application.Import;

public interface IAccountTypeClassifier
{
    AccountClassification Classify(string accountName);
}

public sealed record AccountClassification(AccountType Type, bool IsEmergencyFund = false);

/// <summary>
/// Guesses the type of an account from its Money Manager name. Rules are evaluated in order;
/// the first keyword found wins. The user can change the type in the app afterwards.
/// </summary>
public sealed class KeywordAccountTypeClassifier : IAccountTypeClassifier
{
    private static readonly (string Keyword, AccountClassification Result)[] Rules =
    [
        ("авариен", new(AccountType.SavingsPot, IsEmergencyFund: true)),
        ("кредит", new(AccountType.Loan)),
        ("bulstrad", new(AccountType.InsuranceInvestment)),
        ("булстрад", new(AccountType.InsuranceInvestment)),
        ("ваканция", new(AccountType.SavingsPot)),
        ("каско", new(AccountType.SavingsPot)),
        ("за плащания", new(AccountType.SavingsPot)),
        ("спестявания", new(AccountType.Savings)),
        ("savings", new(AccountType.Savings)),
        ("interactive brokers", new(AccountType.Brokerage)),
        ("ibkr", new(AccountType.Brokerage)),
        ("edenred", new(AccountType.Voucher)),
        ("cash", new(AccountType.Cash)),
        ("кеш", new(AccountType.Cash)),
        ("card", new(AccountType.BankCurrent)),
        ("revolut", new(AccountType.BankCurrent)),

        // A labelled TBI pot ("TBI bank ваканция") is caught above; the plain TBI account is a normal bank account.
        ("tbi", new(AccountType.BankCurrent)),
    ];

    private readonly HashSet<string> _knownInstrumentTickers;

    /// <param name="knownInstrumentTickers">Tickers Money Manager used as pseudo-accounts (SXR8, XSX6...), treated as brokerage.</param>
    public KeywordAccountTypeClassifier(IEnumerable<string> knownInstrumentTickers) =>
        _knownInstrumentTickers = knownInstrumentTickers.ToHashSet(StringComparer.OrdinalIgnoreCase);

    public AccountClassification Classify(string accountName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);
        if (_knownInstrumentTickers.Contains(accountName.Trim()))
        {
            return new(AccountType.Brokerage);
        }

        foreach (var (keyword, result) in Rules)
        {
            if (accountName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return result;
            }
        }

        return new(AccountType.BankCurrent);
    }
}
