using CommunityToolkit.Mvvm.ComponentModel;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// Deleting takes two taps: the first only asks, the second deletes. A deleted record is deleted on every device of
/// the family and never comes back, so one slip of the finger on the phone must not be enough.
/// </summary>
public sealed partial class DeleteConfirmation : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private bool _isAsking;

    /// <summary>What the delete button says now.</summary>
    public string Label => IsAsking ? "Потвърди изтриването" : "Изтрий";

    /// <returns>True when this tap only asked, so nothing may be deleted yet; false when it confirmed.</returns>
    public bool AskFirst()
    {
        if (IsAsking)
        {
            return false;
        }

        IsAsking = true;
        return true;
    }
}
