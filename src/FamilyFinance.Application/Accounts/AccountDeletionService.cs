using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Accounts;

/// <summary>What deleting an account takes with it; shown before the user confirms.</summary>
/// <param name="TransfersWith">Other accounts with transfers to or from this one: their balances change too.</param>
public sealed record AccountDeletionPreview(
    Guid AccountId,
    string Name,
    int Records,
    int Positions,
    IReadOnlyList<TransferPartner> TransfersWith);

/// <summary>Another account and how many transfers it shares with the deleted one.</summary>
public sealed record TransferPartner(string Name, int Transfers);

/// <summary>Deletes an account for good, after showing what goes with it.</summary>
public interface IAccountDeletionService
{
    Task<AccountDeletionPreview> PreviewAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Deletes only when <paramref name="confirmedName"/> is the account's name, as typed by the person.</summary>
    Task DeleteAsync(Guid id, string confirmedName, CancellationToken cancellationToken);
}

/// <summary>
/// Deletes an account for good with every record on it: its own records, the transfers to and from it and its
/// investment positions and dividends. Archiving only hides an account; this is for one that should not exist at all.
/// </summary>
public sealed class AccountDeletionService(
    IAccountRepository accounts,
    ITransactionRepository transactions,
    IHoldingRepository holdings,
    IDividendRepository dividends,
    IUnitOfWork unitOfWork) : IAccountDeletionService
{
    public async Task<AccountDeletionPreview> PreviewAsync(Guid id, CancellationToken cancellationToken)
    {
        var account = await accounts.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Account", id);
        var records = await transactions.ForAccountAsync(id, cancellationToken).ConfigureAwait(false);
        var names = (await accounts.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Id, a => a.Name);
        var partners = records
            .Where(t => t.Kind == TransactionKind.Transfer)
            .Select(t => t.AccountId == id ? t.TargetAccountId : t.AccountId)
            .OfType<Guid>()
            .Where(other => other != id)
            .GroupBy(other => other)
            .Select(g => new TransferPartner(names.GetValueOrDefault(g.Key, "?"), g.Count()))
            .OrderByDescending(p => p.Transfers)
            .ToList();
        var positions = (await holdings.ListAsync(cancellationToken).ConfigureAwait(false)).Count(h => h.AccountId == id);
        return new AccountDeletionPreview(id, account.Name, records.Count, positions, partners);
    }

    /// <summary>
    /// Deletes the account. <paramref name="confirmedName"/> must be the account's name, typed by the user, so a
    /// slip of the mouse cannot delete it.
    /// </summary>
    public async Task DeleteAsync(Guid id, string confirmedName, CancellationToken cancellationToken)
    {
        var account = await accounts.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Account", id);
        if (!string.Equals(confirmedName?.Trim(), account.Name.Trim(), StringComparison.Ordinal))
        {
            throw new DomainException($"Напиши точно името на сметката: {account.Name}");
        }

        foreach (var t in await transactions.ForAccountAsync(id, cancellationToken).ConfigureAwait(false))
        {
            transactions.Remove(t);
        }

        foreach (var h in (await holdings.ListAsync(cancellationToken).ConfigureAwait(false)).Where(h => h.AccountId == id))
        {
            holdings.Remove(h);
        }

        foreach (var d in (await dividends.ListAsync(cancellationToken).ConfigureAwait(false)).Where(d => d.AccountId == id))
        {
            dividends.Remove(d);
        }

        accounts.Remove(account);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
