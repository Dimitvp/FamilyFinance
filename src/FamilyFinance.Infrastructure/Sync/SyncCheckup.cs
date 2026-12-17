using FamilyFinance.Application.Sync;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// What keeps this device apart from the others: its own changes not sent yet, records received but waiting for
/// something, records that never got into the change log (logged now, so the next sync sends them), records lost here
/// without a trace (queued, so the next sync writes them again) and what was deleted here lately.
/// </summary>
public sealed class SyncCheckup(EfSyncStore store, SyncSnapshot snapshot, SyncConnection connection, TimeProvider time) : ISyncCheckup
{
    public async Task<SyncCheckupResult> RunAsync(CancellationToken cancellationToken)
    {
        if (connection.Identity is null)
        {
            throw new InvalidOperationException("This device is not connected.");
        }

        var resent = await snapshot.LogNeverLoggedAsync(cancellationToken).ConfigureAwait(false);
        var unsent = await store.UnpublishedAsync(cancellationToken).ConfigureAwait(false);
        var waiting = await store.WaitingAsync(cancellationToken).ConfigureAwait(false); // before the lost rows join them
        var deleted = await store.DeletedHereAsync(time.GetUtcNow() - SyncCheckupResult.DeletedLookBack, cancellationToken).ConfigureAwait(false);
        var restored = await store.QueueMissingAsync(cancellationToken).ConfigureAwait(false);
        return new SyncCheckupResult(unsent.DistinctBy(e => (e.Table, e.RowKey)).Count(), waiting, resent, restored, deleted);
    }
}
