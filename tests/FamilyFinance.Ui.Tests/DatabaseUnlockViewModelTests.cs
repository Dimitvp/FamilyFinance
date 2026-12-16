using FamilyFinance.Application.Abstractions;
using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Tests;

/// <summary>The window at start when this computer has no key that opens the database.</summary>
public sealed class DatabaseUnlockViewModelTests
{
    [Fact]
    public void NothingTyped_CannotBeTried()
    {
        var viewModel = new DatabaseUnlockViewModel(new FakeUnlocker(DatabaseUnlockResult.Opened), () => { });

        Assert.False(viewModel.UnlockCommand.CanExecute(null));
        viewModel.KeyText = "FFDB1-…";
        Assert.True(viewModel.UnlockCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(DatabaseUnlockResult.NotAKey, "Това не е ключ за базата")]
    [InlineData(DatabaseUnlockResult.WrongKey, "Този ключ не отваря базата")]
    public void AKeyThatDoesNotOpen_SaysWhy(DatabaseUnlockResult result, string expected)
    {
        var unlocker = new FakeUnlocker(result);
        var viewModel = new DatabaseUnlockViewModel(unlocker, () => { }) { KeyText = "FFDB1-typed" };

        viewModel.UnlockCommand.Execute(null);

        Assert.Equal(["FFDB1-typed"], unlocker.Tried);
        Assert.StartsWith(expected, viewModel.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void AKeyThatOpens_ClearsTheLastError()
    {
        var unlocker = new FakeUnlocker(DatabaseUnlockResult.WrongKey);
        var viewModel = new DatabaseUnlockViewModel(unlocker, () => { }) { KeyText = "FFDB1-wrong" };
        viewModel.UnlockCommand.Execute(null);

        unlocker.Result = DatabaseUnlockResult.Opened;
        viewModel.KeyText = "FFDB1-right";
        viewModel.UnlockCommand.Execute(null);

        Assert.Null(viewModel.Error);
    }

    [Fact]
    public void Quit_Quits()
    {
        var quit = false;
        var viewModel = new DatabaseUnlockViewModel(new FakeUnlocker(DatabaseUnlockResult.Opened), () => quit = true);

        viewModel.QuitCommand.Execute(null);

        Assert.True(quit);
    }

    private sealed class FakeUnlocker(DatabaseUnlockResult result) : IDatabaseUnlocker
    {
        public DatabaseUnlockResult Result { get; set; } = result;

        public List<string> Tried { get; } = [];

        public DatabaseUnlockResult UnlockWith(string keyText)
        {
            Tried.Add(keyText);
            return Result;
        }
    }
}
