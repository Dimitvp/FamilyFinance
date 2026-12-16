using FamilyFinance.Domain.Household;

namespace FamilyFinance.Ui.ViewModels.Pages;

public sealed record OwnerChoice(string Label, Ownership Owner)
{
    public override string ToString() => Label;
}
