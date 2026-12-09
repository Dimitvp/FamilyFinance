namespace FamilyFinance.Domain.Household;

/// <summary>
/// Who a record belongs to: one member (мой / на жена ми / на детето) or the whole household (общо).
/// Modelled as a value object so every entity expresses ownership the same way.
/// </summary>
public readonly record struct Ownership
{
    private Ownership(Guid? memberId) => MemberId = memberId;

    /// <summary>Null means the record is shared by the household.</summary>
    public Guid? MemberId { get; }

    public bool IsShared => MemberId is null;

    public static Ownership Shared => new(null);

    public static Ownership Of(Guid memberId) =>
        memberId == Guid.Empty
            ? throw new Common.DomainException("Member id must not be empty.")
            : new Ownership(memberId);

    public static Ownership FromNullable(Guid? memberId) =>
        memberId is null ? Shared : Of(memberId.Value);

    public bool IsVisibleTo(Guid memberId) => IsShared || MemberId == memberId;
}
