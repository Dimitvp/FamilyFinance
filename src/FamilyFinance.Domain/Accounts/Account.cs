using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Accounts;

public enum AccountType
{
    BankCurrent,
    Cash,
    Card,
    Savings,

    /// <summary>A labelled savings pot such as TBI "сейф" (авариен фонд, ваканция, кола).</summary>
    SavingsPot,
    Brokerage,

    /// <summary>Meal vouchers (Edenred) — money that can only be spent on food.</summary>
    Voucher,
    Loan,

    /// <summary>Life insurance with an investment fund (Булстрад Живот unit-linked): premiums buy fund units.</summary>
    InsuranceInvestment,
}

public sealed class Account : Entity
{
    public Account(Guid id, string name, AccountType type, Currency currency, Ownership owner, Money openingBalance)
        : base(id)
    {
        if (openingBalance.Currency != currency)
        {
            throw new CurrencyMismatchException(currency, openingBalance.Currency);
        }

        Name = Guard.NotBlank(name, nameof(name));
        Type = type;
        Currency = currency;
        Owner = owner;
        OpeningBalance = openingBalance;
    }

    private Account()
    {
        Name = string.Empty;
    }

    public string Name { get; private set; }

    public AccountType Type { get; private set; }

    public Currency Currency { get; private set; }

    public Ownership Owner { get; private set; }

    public Money OpeningBalance { get; private set; }

    /// <summary>Yearly interest in percent (for a loan, as in the contract); null when not entered.</summary>
    public decimal? InterestRate { get; private set; }

    public bool IsArchived { get; private set; }

    public bool IsEmergencyFund { get; private set; }

    /// <summary>
    /// "Само моя": with sync, the account and what happens only in it reach this member's own devices, not the rest
    /// of the family. Without sync it changes nothing.
    /// </summary>
    public bool IsPrivate { get; private set; }

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name));

    public void ChangeOwner(Ownership owner) => Owner = owner;

    public void SetInterestRate(decimal? percent)
    {
        if (percent is < 0m or > 100m)
        {
            throw new DomainException("Лихвата е процент между 0 и 100.");
        }

        InterestRate = percent;
    }

    public void MarkAsEmergencyFund(bool isEmergencyFund) => IsEmergencyFund = isEmergencyFund;

    public void MarkAsPrivate(bool isPrivate) => IsPrivate = isPrivate;

    /// <summary>
    /// Sets the opening balance so the computed balance equals what the bank shows today.
    /// Needed because imports start at some date and older history is unknown.
    /// </summary>
    public void ReconcileTo(Money actualBalance, Money computedBalance)
    {
        if (actualBalance.Currency != Currency || computedBalance.Currency != Currency)
        {
            throw new CurrencyMismatchException(Currency, actualBalance.Currency);
        }

        OpeningBalance = OpeningBalance + (actualBalance - computedBalance);
    }

    public void ChangeType(AccountType type) => Type = type;

    public bool IsLiability => Type == AccountType.Loan;

    public void Archive() => IsArchived = true;

    public void Restore() => IsArchived = false;
}
