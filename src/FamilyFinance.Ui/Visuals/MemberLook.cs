using FamilyFinance.Domain.Household;
using Material.Icons;

namespace FamilyFinance.Ui.Visuals;

/// <summary>One icon per role wherever a member is shown; neutral, since a role says nothing about gender.</summary>
public static class MemberLook
{
    public static MaterialIconKind Icon(MemberRole role) => role switch
    {
        MemberRole.Child => MaterialIconKind.HumanChild,
        MemberRole.Spouse => MaterialIconKind.AccountHeart,
        MemberRole.Other => MaterialIconKind.Account,
        _ => MaterialIconKind.AccountCircle,
    };

    public static MaterialIconKind Shared => MaterialIconKind.AccountGroup;
}
