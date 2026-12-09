using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Goals;

/// <summary>How far a goal is, as „Умни пари“ splits them: up to 3 years, over 10 years, and between.</summary>
public enum GoalHorizon
{
    ShortTerm,
    MediumTerm,
    LongTerm,
    NoDate,
}

/// <summary>
/// A financial goal as „Умни пари“ asks for one: concrete (an amount), with a date, and in line with one's values
/// (<see cref="Why"/>). It is filled by the money in the chosen accounts, plus what was put aside elsewhere
/// (<see cref="SavedElsewhere"/>); money that is invested may grow by <see cref="ExpectedReturnPercent"/> a year.
/// </summary>
public sealed class Goal : Entity
{
    public const int MaxNameLength = 100;
    public const int MaxWhyLength = 1000;
    public const int ShortTermYears = 3;
    public const int LongTermYears = 10;

    private List<Guid> _accountIds = [];

    public Goal(Guid id, string name, Money target, DateOnly? by, Ownership owner, DateTimeOffset createdAt)
        : base(id)
    {
        Name = CheckedName(name);
        Target = CheckedTarget(target);
        By = by;
        Owner = owner;
        CreatedAt = createdAt;
        Why = string.Empty;
        SavedElsewhere = new Money(0m, target.Currency);
    }

    private Goal()
    {
        Name = string.Empty;
        Why = string.Empty;
        Owner = Ownership.Shared;
    }

    public string Name { get; private set; }

    /// <summary>Why it matters — the value behind it.</summary>
    public string Why { get; private set; }

    public Money Target { get; private set; }

    /// <summary>The deadline; null only for goals moved from accounts that had none.</summary>
    public DateOnly? By { get; private set; }

    public Ownership Owner { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Accounts whose money counts towards the goal.</summary>
    public IReadOnlyList<Guid> AccountIds => _accountIds;

    /// <summary>Money for the goal kept outside the app's accounts (cash at home, a relative's account).</summary>
    public Money SavedElsewhere { get; private set; }

    /// <summary>Yearly return expected on the money in the goal; null when it is not invested.</summary>
    public decimal? ExpectedReturnPercent { get; private set; }

    public DateOnly? AchievedOn { get; private set; }

    public bool IsAchieved => AchievedOn is not null;

    public GoalHorizon HorizonOn(DateOnly today)
    {
        if (By is not { } by)
        {
            return GoalHorizon.NoDate;
        }

        return by <= today.AddYears(ShortTermYears) ? GoalHorizon.ShortTerm
            : by > today.AddYears(LongTermYears) ? GoalHorizon.LongTerm
            : GoalHorizon.MediumTerm;
    }

    public void Describe(string name, string? why)
    {
        Name = CheckedName(name);
        var text = (why ?? string.Empty).Trim();
        Why = text.Length <= MaxWhyLength ? text : throw new DomainException($"„Защо“ е твърде дълго (до {MaxWhyLength} знака).");
    }

    public void Retarget(Money target, DateOnly? by)
    {
        Target = CheckedTarget(target);
        if (SavedElsewhere.Currency != target.Currency)
        {
            SavedElsewhere = new Money(0m, target.Currency);
        }

        By = by;
    }

    public void ChangeOwner(Ownership owner) => Owner = owner;

    public void FundFrom(IEnumerable<Guid> accountIds) => _accountIds = [.. accountIds.Distinct()];

    public void SetSavedElsewhere(Money amount)
    {
        if (amount.Currency != Target.Currency)
        {
            throw new CurrencyMismatchException(Target.Currency, amount.Currency);
        }

        SavedElsewhere = amount.Amount >= 0m ? amount : throw new DomainException("Сумата не може да е отрицателна.");
    }

    public void ExpectReturn(decimal? percent) =>
        ExpectedReturnPercent = percent is null or (>= 0m and <= 50m) ? percent : throw new DomainException("Доходността е процент между 0 и 50.");

    public void MarkAchieved(DateOnly on) => AchievedOn = on;

    public void Reopen() => AchievedOn = null;

    private static string CheckedName(string name)
    {
        var value = Guard.NotBlank(name, nameof(name));
        return value.Length <= MaxNameLength ? value : throw new DomainException($"Името е твърде дълго (до {MaxNameLength} знака).");
    }

    private static Money CheckedTarget(Money target) =>
        target.Amount > 0m ? target : throw new DomainException("Целта трябва да е положителна сума.");
}
