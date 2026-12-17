using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>Deleting takes two taps: the first only asks.</summary>
public sealed class DeleteConfirmationTests
{
    [Fact]
    public void TheFirstTap_OnlyAsks_TheSecondConfirms()
    {
        var guard = new DeleteConfirmation();
        Assert.Equal("Изтрий", guard.Label);

        Assert.True(guard.AskFirst());
        Assert.Equal("Потвърди изтриването", guard.Label);

        Assert.False(guard.AskFirst());
    }
}
