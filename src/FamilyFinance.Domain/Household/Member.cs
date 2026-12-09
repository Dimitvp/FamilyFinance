using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Household;

public enum MemberRole
{
    Self,
    Spouse,
    Child,

    /// <summary>Anyone else in the household: a parent, a grandparent, a partner's child.</summary>
    Other,
}

/// <summary>A person in the household. "Общо семейство" is not a member — see <see cref="Ownership"/>.</summary>
public sealed class Member : Entity
{
    public Member(Guid id, string name, MemberRole role)
        : base(id)
    {
        Name = Guard.NotBlank(name, nameof(name));
        Role = role;
    }

    private Member()
    {
        Name = string.Empty;
    }

    public string Name { get; private set; }

    public MemberRole Role { get; private set; }

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name)).Trim();

    public void ChangeRole(MemberRole role) => Role = role;
}
