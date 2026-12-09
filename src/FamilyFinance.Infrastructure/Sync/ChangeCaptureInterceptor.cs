using FamilyFinance.Application.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// Writes every saved change into the change log, field by field, in the same save (so the log and the data
/// cannot disagree). Works from EF's change tracker: the domain model knows nothing about sync.
/// A new row logs all its columns, an edit only the changed ones, a deletion a tombstone.
/// </summary>
public sealed class ChangeCaptureInterceptor(SyncClock clocks, SyncSwitch? sync = null) : SaveChangesInterceptor
{
    private readonly SyncSwitch _sync = sync ?? SyncSwitch.AlwaysOn;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context)
        {
            CaptureAsync(context, CancellationToken.None).GetAwaiter().GetResult();
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context)
        {
            await CaptureAsync(context, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private async Task CaptureAsync(DbContext context, CancellationToken cancellationToken)
    {
        if (!_sync.IsOn)
        {
            return; // not connected: nothing to tell other devices, and the first sync sends a full copy anyway
        }

        context.ChangeTracker.DetectChanges();
        var changed = Tracked(context, e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
        if (changed.Count == 0)
        {
            return;
        }

        var clock = await clocks.GetAsync(context, cancellationToken).ConfigureAwait(false);
        var stamp = clock.Tick(); // one tick per save: its fields belong together
        var events = changed.SelectMany(x => Events(x.Entry, x.Table, stamp)).ToList();
        context.Set<SyncEventRecord>().AddRange(events.Select(e => new SyncEventRecord
        {
            TableName = e.Table,
            RowKey = e.RowKey,
            ColumnName = e.Column,
            Value = e.Value,
            Clock = e.Clock.ToString(),
            Device = e.Clock.Device,
        }));
        if (events.Count > 0)
        {
            _sync.NotifyLogged();
        }
    }

    /// <summary>The entries the change log covers, with their table.</summary>
    internal static List<(EntityEntry Entry, SyncTable Table)> Tracked(DbContext context, Func<EntityEntry, bool> include)
    {
        var model = SyncModel.For(context.Model);
        return [.. context.ChangeTracker.Entries()
            .Where(e => include(e) && !SyncModel.IsOwn(e.Metadata.ClrType))
            .Select(e => (Entry: e, Table: e.Metadata.GetTableName() is { } name ? model.Find(name) : null))
            .Where(x => x.Table is not null)
            .Select(x => (x.Entry, x.Table!))];
    }

    /// <summary>A deletion is a tombstone; an edit gives its changed columns; anything else (new, or unchanged for a full copy) all columns.</summary>
    internal static IEnumerable<ChangeEvent> Events(EntityEntry entry, SyncTable table, HlcTimestamp stamp)
    {
        var store = StoreObjectIdentifier.Table(table.Name, entry.Metadata.GetSchema());
        var key = SyncModel.RowKey(entry.Metadata.FindPrimaryKey()!.Properties.Select(p => SyncModel.ToProvider(p, KeyValue(entry, p))));
        if (entry.State == EntityState.Deleted)
        {
            yield return new ChangeEvent(table.Name, key, ChangeEvent.Deleted, null, stamp);
            yield break;
        }

        foreach (var (property, value, isModified) in Flatten(entry))
        {
            if (entry.State == EntityState.Modified && !isModified)
            {
                continue;
            }

            if (property.GetColumnName(store) is { } column)
            {
                yield return new ChangeEvent(table.Name, key, column, SyncModel.Serialize(SyncModel.ToProvider(property, value)), stamp);
            }
        }
    }

    private static object? KeyValue(EntityEntry entry, IProperty property) =>
        entry.State == EntityState.Deleted ? entry.Property(property).OriginalValue : entry.Property(property).CurrentValue;

    private static IEnumerable<(IProperty Property, object? Value, bool IsModified)> Flatten(EntityEntry entry) =>
        entry.Properties.Select(p => (p.Metadata, p.CurrentValue, p.IsModified))
            .Concat(entry.ComplexProperties.SelectMany(c => Flatten(c, isNull: false)));

    /// <summary>An optional value object that is not there is stored as NULL in all its columns.</summary>
    private static IEnumerable<(IProperty Property, object? Value, bool IsModified)> Flatten(ComplexPropertyEntry complex, bool isNull)
    {
        var absent = isNull || complex.CurrentValue is null;
        return complex.Properties.Select(p => (p.Metadata, absent ? null : p.CurrentValue, complex.IsModified || p.IsModified))
            .Concat(complex.ComplexProperties.SelectMany(c => Flatten(c, absent)));
    }
}
