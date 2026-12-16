namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>Whose a record is: a member, or the whole family when <see cref="MemberId"/> is null.</summary>
public sealed record OwnerOption(Guid? MemberId, string Name)
{
    public override string ToString() => Name;
}
