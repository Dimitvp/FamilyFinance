using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>Deleting an account on its own: it asks for the exact name, and hiding is offered as the safer choice.</summary>
public sealed class AccountDeleteViewModelTests
{
    private static readonly AccountDeletionPreview Preview = new(Guid.NewGuid(), "Стара карта", Records: 12, Positions: 0, TransfersWith: [new TransferPartner("Разплащателна", 3)]);

    private readonly AppState _state = new();
    private readonly FakeAccounts _accounts = new();
    private readonly FakeAccountDeletionService _deletion = new(Preview);
    private readonly FakeDialogHost _host = new();
    private readonly AccountDeleteViewModel _dialog;

    public AccountDeleteViewModelTests()
    {
        _dialog = new AccountDeleteViewModel(
            new InlineScoped<IAccountDeletionService>(_deletion),
            new InlineScoped<IAccountService>(_accounts),
            new InlineScoped<IDataArchive>(new NoArchive()),
            _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task Initialize_SaysWhatGoesWithTheAccount()
    {
        await _dialog.InitializeAsync(Preview.AccountId);

        Assert.Contains("12 записа", _dialog.What, StringComparison.Ordinal);
        Assert.True(_dialog.HasPartners);
    }

    [Fact]
    public async Task Delete_WithoutTheExactName_DeletesNothing()
    {
        await _dialog.InitializeAsync(Preview.AccountId);
        _dialog.TypedName = "стара карта";

        await _dialog.DeleteCommand.ExecuteAsync(null);

        Assert.NotNull(_dialog.Error);
        Assert.Empty(_deletion.Deleted);
    }

    [Fact]
    public async Task HideInstead_ArchivesTheAccount_AndDeletesNothing()
    {
        await _dialog.InitializeAsync(Preview.AccountId);

        await _dialog.HideInsteadCommand.ExecuteAsync(null);

        Assert.Equal([Preview.AccountId], _accounts.Archived);
        Assert.Empty(_deletion.Deleted);
        Assert.True(_host.WasClosed);
    }

    private sealed class NoArchive : IDataArchive
    {
        public Task<ArchiveSummary> CreateAsync(Stream destination, CancellationToken cancellationToken) =>
            throw new NotSupportedException("These tests never get as far as the backup.");

        public Task<ArchiveSummary> StageRestoreAsync(Stream archive, CancellationToken cancellationToken) =>
            throw new NotSupportedException("These tests never restore.");

        public void CancelRestore() => throw new NotSupportedException("These tests never restore.");
    }
}
