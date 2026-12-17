using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Relay;

/// <summary>
/// Adds batches to a family's stream so that a device reading it never skips one.
/// PostgreSQL gives a batch its position when the row is inserted, but other readers see it only once it is committed.
/// Two devices sending at once could get 101 and 102 with 102 committed first: a device reading in between saw 102,
/// went on from there and never came back for 101. Sends to one family therefore take turns (a lock held until
/// commit), so a family's positions become visible in their own order. Other families are not held up.
/// </summary>
internal static class FamilyStream
{
    public static async Task AppendAsync(RelayDbContext db, BatchRecord batch, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey(batch.FamilyId)})", cancellationToken).ConfigureAwait(false);
        }

        db.Batches.Add(batch);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The family's lock number: its id folded into 64 bits. Two families sharing one only wait for each other.</summary>
    internal static long LockKey(Guid familyId)
    {
        Span<byte> bytes = stackalloc byte[16];
        familyId.TryWriteBytes(bytes);
        return BitConverter.ToInt64(bytes[..8]) ^ BitConverter.ToInt64(bytes[8..]);
    }
}
