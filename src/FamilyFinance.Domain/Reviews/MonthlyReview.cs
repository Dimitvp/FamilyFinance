using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Reviews;

/// <summary>
/// A personal money rule the household keeps („не купувам на изплащане“). Each month's review marks whether it was
/// kept. A rule that no longer applies is retired, not deleted, so old reviews still name it.
/// </summary>
public sealed class Principle : Entity
{
    public const int MaxLength = 200;

    public Principle(Guid id, string text, DateTimeOffset createdAt)
        : base(id)
    {
        Text = Checked(text);
        CreatedAt = createdAt;
    }

    private Principle()
    {
        Text = string.Empty;
    }

    public string Text { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsRetired { get; private set; }

    public void Reword(string text) => Text = Checked(text);

    public void Retire() => IsRetired = true;

    public void Restore() => IsRetired = false;

    private static string Checked(string text)
    {
        var value = Guard.NotBlank(text, nameof(text));
        return value.Length <= MaxLength ? value : throw new DomainException($"Принципът е твърде дълъг (до {MaxLength} знака).");
    }
}

/// <summary>Whether a principle was kept in a month; not marked yet when the month has no answer for it.</summary>
public enum PrincipleOutcome
{
    NotMarked,
    Kept,
    Broken,
}

/// <summary>
/// The household's look back at one month, as „Умни пари“ asks at each month's end: what worked, what to change,
/// and how the personal principles held. The numbers of the month are not stored here — they come from the
/// transactions, so they stay right when a payment is fixed later.
/// </summary>
public sealed class MonthlyReview : Entity
{
    public const int MaxNoteLength = 4000;

    private List<Guid> _kept = [];
    private List<Guid> _broken = [];

    public MonthlyReview(Guid id, DateOnly month)
        : base(id)
    {
        Month = new DateOnly(month.Year, month.Month, 1);
        WentWell = string.Empty;
        ToChange = string.Empty;
    }

    private MonthlyReview()
    {
        WentWell = string.Empty;
        ToChange = string.Empty;
    }

    /// <summary>The first day of the month looked back at.</summary>
    public DateOnly Month { get; private set; }

    /// <summary>„Какво се получи“.</summary>
    public string WentWell { get; private set; }

    /// <summary>„Какво да променя“.</summary>
    public string ToChange { get; private set; }

    public bool IsEmpty => WentWell.Length == 0 && ToChange.Length == 0 && _kept.Count == 0 && _broken.Count == 0;

    public void Write(string? wentWell, string? toChange)
    {
        WentWell = Note(wentWell);
        ToChange = Note(toChange);
    }

    public PrincipleOutcome OutcomeOf(Guid principleId) =>
        _kept.Contains(principleId) ? PrincipleOutcome.Kept
        : _broken.Contains(principleId) ? PrincipleOutcome.Broken
        : PrincipleOutcome.NotMarked;

    public void Mark(Guid principleId, PrincipleOutcome outcome)
    {
        _kept = [.. _kept.Where(p => p != principleId)];
        _broken = [.. _broken.Where(p => p != principleId)];
        switch (outcome)
        {
            case PrincipleOutcome.Kept:
                _kept = [.. _kept, principleId];
                break;
            case PrincipleOutcome.Broken:
                _broken = [.. _broken, principleId];
                break;
        }
    }

    private static string Note(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        return value.Length <= MaxNoteLength ? value : throw new DomainException($"Бележката е твърде дълга (до {MaxNoteLength} знака).");
    }
}
