using CommunityToolkit.Mvvm.ComponentModel;

namespace FamilyFinance.Ui.ViewModels.Pages;

public sealed class InviteToggle(Guid memberId, string name, bool isInvited, Func<InviteToggle, Task> changed) : ObservableObject
{
    private bool _isInvited = isInvited;

    public Guid MemberId { get; } = memberId;

    public string Name { get; } = name;

    public bool IsInvited
    {
        get => _isInvited;
        set
        {
            if (SetProperty(ref _isInvited, value))
            {
                _ = changed(this);
            }
        }
    }
}
