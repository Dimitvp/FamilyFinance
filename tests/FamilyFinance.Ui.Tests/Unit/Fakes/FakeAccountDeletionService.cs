using FamilyFinance.Application.Accounts;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Shows the preview it was given and remembers what it was asked to delete.</summary>
internal sealed class FakeAccountDeletionService(AccountDeletionPreview preview) : IAccountDeletionService
{
    public List<Guid> Deleted { get; } = [];

    public Task<AccountDeletionPreview> PreviewAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(preview);

    public Task DeleteAsync(Guid id, string confirmedName, CancellationToken cancellationToken)
    {
        Deleted.Add(id);
        return Task.CompletedTask;
    }
}
