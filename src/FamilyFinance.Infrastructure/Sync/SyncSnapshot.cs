using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>Whether this database's changes are logged for other devices: on once it is connected to a family.</summary>
public sealed class SyncSwitch : Application.Sync.ILocalChangeNotifier
{
    public static SyncSwitch AlwaysOn { get; } = new() { IsOn = true };

    public bool IsOn { get; set; }

    /// <summary>Raised when a save logged changes for other devices (on the saving thread).</summary>
    public event EventHandler? ChangesLogged;

    internal void NotifyLogged() => ChangesLogged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// The first copy: everything already in the database, as change events, once, when the first device connects.
/// After that only changes travel.
/// </summary>
public sealed class SyncSnapshot(FinanceDbContext db, SyncClock clocks)
{
    internal const string TakenKey = "snapshot";

    /// <returns>The number of events logged; 0 when the copy was made before.</returns>
    public async Task<int> TakeOnceAsync(CancellationToken cancellationToken)
    {
        if (await db.Set<SyncStateRecord>().AnyAsync(s => s.Key == TakenKey, cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        foreach (var type in db.Model.GetEntityTypes().Where(t => t.BaseType is null && !t.IsOwned() && t.FindPrimaryKey() is not null && !SyncModel.IsOwn(t.ClrType) && !t.HasSharedClrType))
        {
            var set = (IQueryable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(type.ClrType).Invoke(db, null)!;
            await set.AsTracking().LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        var stamp = (await clocks.GetAsync(db, cancellationToken).ConfigureAwait(false)).Tick();
        var events = ChangeCaptureInterceptor.Tracked(db, e => e.State == EntityState.Unchanged)
            .SelectMany(x => ChangeCaptureInterceptor.Events(x.Entry, x.Table, stamp))
            .ToList();
        db.ChangeTracker.Clear();
        db.Set<SyncEventRecord>().AddRange(events.Select(e => new SyncEventRecord
        {
            TableName = e.Table,
            RowKey = e.RowKey,
            ColumnName = e.Column,
            Value = e.Value,
            Clock = e.Clock.ToString(),
            Device = e.Clock.Device,
        }));
        db.Set<SyncStateRecord>().Add(new SyncStateRecord { Key = TakenKey, Value = stamp.ToString() });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return events.Count;
    }

    /// <summary>A device that joined gets everything from the relay; it has nothing of its own to copy.</summary>
    public async Task MarkTakenAsync(CancellationToken cancellationToken)
    {
        if (!await db.Set<SyncStateRecord>().AnyAsync(s => s.Key == TakenKey, cancellationToken).ConfigureAwait(false))
        {
            db.Set<SyncStateRecord>().Add(new SyncStateRecord { Key = TakenKey, Value = "joined" });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>True when nothing but the built-in rows is here: the only kind of database that may join a family.</summary>
    public async Task<bool> IsEmptyAsync(CancellationToken cancellationToken)
    {
        var designModel = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model; // seed data is kept only there
        foreach (var type in db.Model.GetEntityTypes().Where(t => t.BaseType is null && !t.IsOwned() && t.FindPrimaryKey() is not null && !SyncModel.IsOwn(t.ClrType) && !t.HasSharedClrType
            && designModel.FindEntityType(t.Name)?.GetSeedData().Any() != true))
        {
            var set = (IQueryable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(type.ClrType).Invoke(db, null)!;
            if (await set.AnyAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }
}
