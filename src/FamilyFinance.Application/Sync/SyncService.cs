namespace FamilyFinance.Application.Sync;

/// <summary>
/// One change to one field of one row, as the devices exchange it. <paramref name="Value"/> is the stored
/// (database) value as JSON; a tombstone has <see cref="Deleted"/> as its column and no value.
/// </summary>
/// <param name="RowKey">The row's primary key values as a JSON array.</param>
public sealed record ChangeEvent(string Table, string RowKey, string Column, string? Value, HlcTimestamp Clock)
{
    /// <summary>Column name used for "the row was deleted". No real column starts with '~'.</summary>
    public const string Deleted = "~deleted";

    public bool IsTombstone => Column == Deleted;
}

/// <param name="Received">Events seen for the first time.</param>
/// <param name="Applied">Field values that won and were written.</param>
/// <param name="Pending">Rows whose creation (or parent) has not arrived yet — kept in the log, applied when it does.</param>
/// <param name="Rejected">Rows the database refused (e.g. a duplicate name made offline on two devices); kept in the log.</param>
public sealed record ApplyResult(int Received, int Applied, int Deleted, int Pending, int Rejected);

public sealed record SyncReport(int Published, ApplyResult Pulled);

/// <summary>The local side: this device's change log and the database the foreign changes are applied to.</summary>
public interface ISyncStore
{
    Task<string> DeviceAsync(CancellationToken cancellationToken);

    /// <summary>This device's own changes not yet handed to the channel, oldest first.</summary>
    Task<IReadOnlyList<ChangeEvent>> UnpublishedAsync(CancellationToken cancellationToken);

    Task MarkPublishedAsync(IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken);

    /// <summary>Applies changes from other devices; idempotent and independent of arrival order.</summary>
    Task<ApplyResult> ApplyAsync(IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken);
}

/// <summary>How the changes travel between devices: a shared folder now, the encrypted relay later.</summary>
public interface ISyncChannel
{
    Task PublishAsync(string device, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken);

    /// <summary>Changes published by every device except <paramref name="device"/>; may repeat ones seen before.</summary>
    Task<IReadOnlyList<ChangeEvent>> ReceiveAsync(string device, CancellationToken cancellationToken);

    /// <summary>The changes last received are applied and kept: the channel need not send them again.</summary>
    Task AcknowledgeAsync(CancellationToken cancellationToken);
}

/// <summary>Publishes this device's changes, then applies everyone else's.</summary>
public sealed class SyncService(ISyncStore store, ISyncChannel channel)
{
    public async Task<SyncReport> SyncAsync(CancellationToken cancellationToken)
    {
        var device = await store.DeviceAsync(cancellationToken).ConfigureAwait(false);
        var outgoing = await store.UnpublishedAsync(cancellationToken).ConfigureAwait(false);
        if (outgoing.Count > 0)
        {
            await channel.PublishAsync(device, outgoing, cancellationToken).ConfigureAwait(false);
            await store.MarkPublishedAsync(outgoing, cancellationToken).ConfigureAwait(false);
        }

        var incoming = await channel.ReceiveAsync(device, cancellationToken).ConfigureAwait(false);
        var applied = await store.ApplyAsync(incoming, cancellationToken).ConfigureAwait(false);
        await channel.AcknowledgeAsync(cancellationToken).ConfigureAwait(false);
        return new SyncReport(outgoing.Count, applied);
    }
}
