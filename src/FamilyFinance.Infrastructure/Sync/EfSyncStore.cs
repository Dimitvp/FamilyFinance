using System.Data.Common;
using FamilyFinance.Application.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using FamilyFinance.Infrastructure.Persistence;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// The change log in the local database, and applying other devices' changes to it.
/// Rules: per field the latest clock wins; a deletion wins over any edit (deleted money records must not come
/// back); everything received is kept in the log, so receiving it again or out of order gives the same result.
/// Foreign changes are written with plain SQL, past the change tracker, so they are not logged as new local changes.
/// </summary>
public sealed class EfSyncStore(FinanceDbContext db, SyncClock clocks) : ISyncStore
{
    public async Task<string> DeviceAsync(CancellationToken cancellationToken) =>
        (await clocks.GetAsync(db, cancellationToken).ConfigureAwait(false)).Device;

    public async Task<IReadOnlyList<ChangeEvent>> UnpublishedAsync(CancellationToken cancellationToken)
    {
        var device = await DeviceAsync(cancellationToken).ConfigureAwait(false);
        var records = await db.Set<SyncEventRecord>().AsNoTracking()
            .Where(e => e.Device == device && !e.Published)
            .OrderBy(e => e.Sequence)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. records.Select(ToEvent)];
    }

    public async Task MarkPublishedAsync(IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        var device = await DeviceAsync(cancellationToken).ConfigureAwait(false);
        var clocksSent = events.Select(e => e.Clock.ToString()).Distinct().ToList();
        await db.Set<SyncEventRecord>()
            .Where(e => e.Device == device && !e.Published && clocksSent.Contains(e.Clock))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Published, true), cancellationToken).ConfigureAwait(false);
    }

    public async Task<ApplyResult> ApplyAsync(IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        var clock = await clocks.GetAsync(db, cancellationToken).ConfigureAwait(false);
        var model = SyncModel.For(db.Model);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA defer_foreign_keys = ON", cancellationToken).ConfigureAwait(false);
        }

        var fresh = await NewEventsAsync(events, clock.Device, cancellationToken).ConfigureAwait(false);
        foreach (var e in fresh)
        {
            clock.Observe(e.Clock);
        }

        db.Set<SyncEventRecord>().AddRange(fresh.Select(e => new SyncEventRecord
        {
            TableName = e.Table,
            RowKey = e.RowKey,
            ColumnName = e.Column,
            Value = e.Value,
            Clock = e.Clock.ToString(),
            Device = e.Clock.Device,
            Published = true,
        }));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var pendingSet = db.Set<SyncPendingRow>();
        var waiting = await pendingSet.ToListAsync(cancellationToken).ConfigureAwait(false);
        var rows = fresh.Select(e => (e.Table, e.RowKey))
            .Concat(waiting.Select(p => (Table: p.TableName, p.RowKey)))
            .Concat(await RefusedBeforeAsync(cancellationToken).ConfigureAwait(false))
            .Distinct()
            .ToList();
        var freshClocks = fresh.Select(e => (e.Table, e.RowKey, e.Column, e.Clock)).ToHashSet();
        var writer = new RowWriter(db, model, freshClocks);

        // Parents before children: keep passing over the rows while any of them could be written.
        var outcome = new Dictionary<(string, string), RowOutcome>();
        var open = rows;
        while (open.Count > 0)
        {
            var stillWaiting = new List<(string Table, string RowKey)>();
            foreach (var row in open)
            {
                var result = await writer.WriteAsync(row.Table, row.RowKey, cancellationToken).ConfigureAwait(false);
                if (result.Kind == RowOutcomeKind.Waiting)
                {
                    stillWaiting.Add(row);
                }

                outcome[row] = result;
            }

            if (stillWaiting.Count == open.Count)
            {
                break;
            }

            open = stillWaiting;
        }

        var caughtUp = await CatchUpNewColumnsAsync(model, writer, cancellationToken).ConfigureAwait(false);

        pendingSet.RemoveRange(waiting);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        pendingSet.AddRange(outcome.Where(o => o.Value.Kind == RowOutcomeKind.Waiting).Select(o => new SyncPendingRow { TableName = o.Key.Item1, RowKey = o.Key.Item2 }));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();

        // What two devices made apart as the same thing (the rate of a currency, a month's budget…) becomes one.
        await new TwinRows(db).MergeAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();

        return new ApplyResult(
            fresh.Count,
            outcome.Values.Sum(o => o.FieldsWritten) + caughtUp,
            outcome.Values.Count(o => o.Kind == RowOutcomeKind.Deleted),
            outcome.Values.Count(o => o.Kind == RowOutcomeKind.Waiting),
            outcome.Values.Count(o => o.Kind == RowOutcomeKind.Rejected));
    }

    /// <summary>The rows received but not written yet, each with what it waits for.</summary>
    public async Task<IReadOnlyList<WaitingRecord>> WaitingAsync(CancellationToken cancellationToken)
    {
        await using var open = await KeepOpenAsync(cancellationToken).ConfigureAwait(false);
        var writer = new RowWriter(db, SyncModel.For(db.Model), []);
        var waiting = await db.Set<SyncPendingRow>().AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var explained = new List<WaitingRecord>(waiting.Count);
        foreach (var row in waiting)
        {
            explained.Add(await writer.ExplainAsync(row.TableName, row.RowKey, cancellationToken).ConfigureAwait(false));
        }

        return explained;
    }

    /// <summary>
    /// Rows the log says are here (created, never deleted) but are not: removed while this device's sync was off, so no
    /// deletion was ever logged, and no later sync writes them again. They are put among the waiting rows, so the next
    /// sync writes them as it would any row that arrived. Rows whose parent was deleted stay away, as they would on arrival.
    /// </summary>
    /// <returns>The rows queued.</returns>
    public async Task<IReadOnlyList<SyncRecord>> QueueMissingAsync(CancellationToken cancellationToken)
    {
        await using var open = await KeepOpenAsync(cancellationToken).ConfigureAwait(false);
        var model = SyncModel.For(db.Model);
        var writer = new RowWriter(db, model, []);
        var queued = new List<SyncRecord>();
        foreach (var (table, rowKey) in await AbsentAsync(model, cancellationToken).ConfigureAwait(false))
        {
            if (await writer.CanComeBackAsync(table, rowKey, cancellationToken).ConfigureAwait(false))
            {
                db.Set<SyncPendingRow>().Add(new SyncPendingRow { TableName = table.Name, RowKey = rowKey });
                queued.Add(new SyncRecord(table.Name, await writer.DescribeAsync(table, rowKey, cancellationToken).ConfigureAwait(false)));
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return queued;
    }

    /// <summary>
    /// Rows the log says are here (created, never deleted) but are not, and that cannot come back yet: their creation
    /// never arrived, or a record they point to was deleted. Each with the reason, as for a waiting row.
    /// </summary>
    public async Task<IReadOnlyList<WaitingRecord>> KeptAwayAsync(CancellationToken cancellationToken)
    {
        await using var open = await KeepOpenAsync(cancellationToken).ConfigureAwait(false);
        var model = SyncModel.For(db.Model);
        var writer = new RowWriter(db, model, []);
        var kept = new List<WaitingRecord>();
        foreach (var (table, rowKey) in await AbsentAsync(model, cancellationToken).ConfigureAwait(false))
        {
            if (!await writer.CanComeBackAsync(table, rowKey, cancellationToken).ConfigureAwait(false)
                && !await writer.ExistsAsync(table, rowKey, cancellationToken).ConfigureAwait(false))
            {
                kept.Add(await writer.ExplainAsync(table.Name, rowKey, cancellationToken).ConfigureAwait(false));
            }
        }

        return kept;
    }

    /// <summary>The logged rows of known tables with no deletion logged and not among the waiting rows; some may be here.</summary>
    private async Task<List<(SyncTable Table, string RowKey)>> AbsentAsync(SyncModel model, CancellationToken cancellationToken)
    {
        var pending = (await db.Set<SyncPendingRow>().AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(p => (p.TableName, p.RowKey)).ToHashSet();
        var rows = await db.Set<SyncEventRecord>().AsNoTracking()
            .GroupBy(e => new { e.TableName, e.RowKey })
            .Select(g => new { g.Key.TableName, g.Key.RowKey, Deleted = g.Max(e => e.ColumnName == ChangeEvent.Deleted ? 1 : 0) })
            .Where(r => r.Deleted == 0)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows
            .Where(r => !pending.Contains((r.TableName, r.RowKey)))
            .Select(r => (Table: model.Find(r.TableName), r.RowKey))
            .Where(r => r.Table is not null)
            .Select(r => (r.Table!, r.RowKey))];
    }

    /// <summary>The rows deleted since <paramref name="since"/>, here or on another device, newest first, as they were before.</summary>
    public async Task<IReadOnlyList<DeletedRecord>> DeletedAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var open = await KeepOpenAsync(cancellationToken).ConfigureAwait(false);
        var device = await DeviceAsync(cancellationToken).ConfigureAwait(false);
        var model = SyncModel.For(db.Model);
        var writer = new RowWriter(db, model, []);
        var tombstones = await db.Set<SyncEventRecord>().AsNoTracking()
            .Where(e => e.ColumnName == ChangeEvent.Deleted)
            .Select(e => new { e.TableName, e.RowKey, e.Clock, e.Device })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var deleted = new List<DeletedRecord>();
        foreach (var t in tombstones
            .Select(t => (t.TableName, t.RowKey, t.Device, At: DateTimeOffset.FromUnixTimeMilliseconds(HlcTimestamp.Parse(t.Clock).WallMilliseconds)))
            .Where(t => t.At >= since)
            .OrderByDescending(t => t.At))
        {
            var row = model.Find(t.TableName) is { } table ? await writer.DescribeAsync(table, t.RowKey, cancellationToken).ConfigureAwait(false) : t.RowKey;
            deleted.Add(new DeletedRecord(t.TableName, row, t.At, t.Device == device));
        }

        return deleted;
    }

    /// <summary>
    /// The row writer talks to the database through its connection directly. Inside <see cref="ApplyAsync"/> the
    /// transaction keeps it open; anywhere else it is opened here and closed again when the returned handle is disposed.
    /// </summary>
    private async Task<IAsyncDisposable> KeepOpenAsync(CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return new ConnectionCloser(db.Database);
    }

    private sealed class ConnectionCloser(DatabaseFacade database) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(database.CloseConnectionAsync());
    }

    /// <summary>Set once the rows refused for a name or key that is no longer unique were given another try.</summary>
    internal const string RetriedKey = "sync.retried-unique";

    /// <summary>
    /// Until 09.12.2026 an account name, the rate of a currency, a month's budget, an instrument's symbol, a position
    /// and an imported payment had to be unique, so the same one made on two devices apart was refused on the other
    /// and missed there. It is kept in the log: once, those rows are written again (and their twins merged after).
    /// </summary>
    private async Task<List<(string Table, string RowKey)>> RefusedBeforeAsync(CancellationToken cancellationToken)
    {
        if (await db.Set<SyncStateRecord>().AnyAsync(r => r.Key == RetriedKey, cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        db.Set<SyncStateRecord>().Add(new SyncStateRecord { Key = RetriedKey, Value = "1" });
        Type[] once = [typeof(Domain.Accounts.Account), typeof(Domain.Currencies.CurrencyRate), typeof(Domain.Law.StatutoryRates), typeof(Domain.Budgets.MonthlyBudget),
            typeof(Domain.Investments.Instrument), typeof(Domain.Investments.Holding), typeof(Domain.Transactions.Transaction)];
        var tables = once.Select(t => db.Model.FindEntityType(t)?.GetTableName()).OfType<string>().ToList();
        var logged = await db.Set<SyncEventRecord>().AsNoTracking()
            .Where(e => tables.Contains(e.TableName))
            .Select(e => new { e.TableName, e.RowKey }).Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. logged.Select(l => (l.TableName, l.RowKey))];
    }

    /// <summary>The synced tables and columns this version knows, as last seen by <see cref="CatchUpNewColumnsAsync"/>.</summary>
    internal const string SchemaKey = "sync.schema";

    /// <summary>
    /// A version that did not have a column yet keeps the changes of that column in the log but cannot write them
    /// (an item put in a shopping group on the phone, received by a computer not yet updated). Once the column is known
    /// - the first sync after an update - the row gets the logged value back. Only empty (NULL) fields are filled, so a
    /// value written here since is never overwritten.
    /// </summary>
    /// <returns>Fields filled.</returns>
    private async Task<int> CatchUpNewColumnsAsync(SyncModel model, RowWriter writer, CancellationToken cancellationToken)
    {
        var schema = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n',
            model.Tables.SelectMany(t => t.Columns.Keys.Select(c => $"{t.Name}.{c}")).Order(StringComparer.Ordinal)))))[..32];
        var state = await db.Set<SyncStateRecord>().FirstOrDefaultAsync(r => r.Key == SchemaKey, cancellationToken).ConfigureAwait(false);
        if (state?.Value == schema)
        {
            return 0;
        }

        var filled = 0;
        foreach (var table in model.Tables)
        {
            filled += await writer.FillEmptyFromLogAsync(table, cancellationToken).ConfigureAwait(false);
        }

        if (state is null)
        {
            db.Set<SyncStateRecord>().Add(new SyncStateRecord { Key = SchemaKey, Value = schema });
        }
        else
        {
            state.Value = schema;
        }

        return filled;
    }

    private async Task<List<ChangeEvent>> NewEventsAsync(IReadOnlyList<ChangeEvent> events, string device, CancellationToken cancellationToken)
    {
        var candidates = events
            .Where(e => e.Clock.Device != device)
            .DistinctBy(e => (e.Clock, e.Table, e.RowKey, e.Column))
            .ToList();
        var stamps = candidates.Select(e => e.Clock.ToString()).Distinct().ToList();
        var known = new HashSet<(string, string, string, string)>();
        foreach (var chunk in stamps.Chunk(500))
        {
            var found = await db.Set<SyncEventRecord>().AsNoTracking()
                .Where(e => chunk.Contains(e.Clock))
                .Select(e => new { e.Clock, e.TableName, e.RowKey, e.ColumnName })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            known.UnionWith(found.Select(f => (f.Clock, f.TableName, f.RowKey, f.ColumnName)));
        }

        return [.. candidates.Where(e => !known.Contains((e.Clock.ToString(), e.Table, e.RowKey, e.Column)))];
    }

    private static ChangeEvent ToEvent(SyncEventRecord r) => new(r.TableName, r.RowKey, r.ColumnName, r.Value, HlcTimestamp.Parse(r.Clock));

    private enum RowOutcomeKind
    {
        Written,
        Deleted,
        Waiting,
        Rejected,
        Unchanged,
    }

    private sealed record RowOutcome(RowOutcomeKind Kind, int FieldsWritten = 0);

    /// <summary>Brings one row in line with the log: deleted, inserted or updated with each field's winning value.</summary>
    private sealed class RowWriter(FinanceDbContext db, SyncModel model, HashSet<(string Table, string RowKey, string Column, HlcTimestamp Clock)> fresh)
    {
        private readonly IRelationalTypeMappingSource _mappings = db.GetService<IRelationalTypeMappingSource>();

        public async Task<RowOutcome> WriteAsync(string tableName, string rowKey, CancellationToken cancellationToken)
        {
            if (model.Find(tableName) is not { } table)
            {
                return new RowOutcome(RowOutcomeKind.Waiting); // a table this version does not know yet
            }

            var key = SyncModel.ParseRowKey(rowKey, table.Key);
            if (await IsTombstonedAsync(tableName, rowKey, cancellationToken).ConfigureAwait(false))
            {
                var removed = await ExecuteAsync($"DELETE FROM {Quote(table.Name)} WHERE {KeyFilter(table)}", KeyParameters(table, key), cancellationToken).ConfigureAwait(false);
                return new RowOutcome(removed > 0 ? RowOutcomeKind.Deleted : RowOutcomeKind.Unchanged);
            }

            var winners = await WinnersAsync(table, rowKey, cancellationToken).ConfigureAwait(false);
            var exists = await ExistsAsync(table, key, cancellationToken).ConfigureAwait(false);
            try
            {
                if (exists)
                {
                    var changed = winners.Where(w => fresh.Contains((tableName, rowKey, w.Key, w.Value.Clock))).ToList();
                    if (changed.Count == 0)
                    {
                        return new RowOutcome(RowOutcomeKind.Unchanged);
                    }

                    var set = string.Join(", ", changed.Select((w, i) => $"{Quote(w.Key)} = @v{i}"));
                    var values = changed.Select((w, i) => Parameter($"@v{i}", table.Columns[w.Key], w.Value.Value));
                    await ExecuteAsync($"UPDATE {Quote(table.Name)} SET {set} WHERE {KeyFilter(table)}", [.. values, .. KeyParameters(table, key)], cancellationToken).ConfigureAwait(false);
                    return new RowOutcome(RowOutcomeKind.Written, changed.Count);
                }

                if (table.Required.Any(c => !winners.ContainsKey(c.Name)))
                {
                    return new RowOutcome(RowOutcomeKind.Waiting); // its creation has not arrived
                }

                switch ((await ParentsAsync(table, winners, cancellationToken).ConfigureAwait(false)).State)
                {
                    case ParentState.Deleted:
                        return new RowOutcome(RowOutcomeKind.Unchanged); // its parent is gone; so is it
                    case ParentState.Missing:
                        return new RowOutcome(RowOutcomeKind.Waiting);
                }

                var columns = winners.Keys.ToList();
                var insert = $"INSERT INTO {Quote(table.Name)} ({string.Join(", ", columns.Select(Quote))}) VALUES ({string.Join(", ", columns.Select((_, i) => $"@v{i}"))})";
                await ExecuteAsync(insert, [.. columns.Select((c, i) => Parameter($"@v{i}", table.Columns[c], winners[c].Value))], cancellationToken).ConfigureAwait(false);
                return new RowOutcome(RowOutcomeKind.Written, columns.Count);
            }
            catch (DbException) when (db.Database.IsSqlite())
            {
                // SQLite keeps the transaction usable after a failed statement; the row stays as it was.
                return new RowOutcome(RowOutcomeKind.Rejected);
            }
        }

        /// <summary>Why a row that is waiting cannot be written, and what it says about itself.</summary>
        public async Task<WaitingRecord> ExplainAsync(string tableName, string rowKey, CancellationToken cancellationToken)
        {
            if (model.Find(tableName) is not { } table)
            {
                return new WaitingRecord(tableName, rowKey, "таблица, която тази версия не познава; ще се запише след обновяване");
            }

            var winners = await WinnersAsync(table, rowKey, cancellationToken).ConfigureAwait(false);
            var row = Describe(winners) ?? rowKey;
            if (await IsTombstonedAsync(tableName, rowKey, cancellationToken).ConfigureAwait(false))
            {
                return new WaitingRecord(tableName, row, "изтрит е, но още стои в списъка на чакащите");
            }

            var missing = table.Required.Where(c => !winners.ContainsKey(c.Name)).Select(c => c.Name).ToList();
            if (missing.Count > 0)
            {
                return new WaitingRecord(tableName, row, $"създаването му не е пристигнало (липсва {string.Join(", ", missing)})");
            }

            var (state, parent) = await ParentsAsync(table, winners, cancellationToken).ConfigureAwait(false);
            return new WaitingRecord(tableName, row, state switch
            {
                ParentState.Deleted => $"записът, към който сочи, е изтрит: {parent}",
                ParentState.Missing => $"записът, към който сочи, не е тук: {parent}",
                _ => "нищо не липсва; ще се запише при следващата синхронизация",
            });
        }

        /// <summary>What the log says about the row, in the fields a person recognises it by; its key when it says nothing.</summary>
        public async Task<string> DescribeAsync(SyncTable table, string rowKey, CancellationToken cancellationToken) =>
            Describe(await WinnersAsync(table, rowKey, cancellationToken).ConfigureAwait(false)) ?? rowKey;

        /// <summary>The row is not here, but all it needs to be written again is: its creation and its parents.</summary>
        public async Task<bool> CanComeBackAsync(SyncTable table, string rowKey, CancellationToken cancellationToken)
        {
            if (await ExistsAsync(table, SyncModel.ParseRowKey(rowKey, table.Key), cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            var winners = await WinnersAsync(table, rowKey, cancellationToken).ConfigureAwait(false);
            return table.Required.All(c => winners.TryGetValue(c.Name, out var w) && w.Value is not null)
                && (await ParentsAsync(table, winners, cancellationToken).ConfigureAwait(false)).State != ParentState.Deleted;
        }

        /// <summary>The fields a person recognises a row by, as far as the log has them.</summary>
        private static string? Describe(Dictionary<string, (object? Value, HlcTimestamp Clock)> winners)
        {
            string[] telling = ["Name", "Amount", "Currency", "Description", "Note"];
            var parts = telling
                .Select(c => winners.TryGetValue(c, out var w) ? Convert.ToString(w.Value, System.Globalization.CultureInfo.InvariantCulture) : null)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }

        /// <summary>Fills the empty fields of <paramref name="table"/> whose latest logged value is not empty.</summary>
        public async Task<int> FillEmptyFromLogAsync(SyncTable table, CancellationToken cancellationToken)
        {
            if (table.Key.Count != 1)
            {
                return 0; // rows keyed by several columns: none so far gained a column after sync started
            }

            var key = table.Key[0];
            var filled = 0;
            foreach (var column in table.Columns.Values.Where(c => c.IsNullable && c.Name != key.Name))
            {
                // The logged changes of this column for the rows where it is empty now.
                // Guids are stored as upper-case text but logged as lower-case JSON; upper() keeps the key's index in use.
                var logKey = $"json_extract(e.{Quote("RowKey")}, '$[0]')";
                var sql = $"SELECT e.{Quote("RowKey")}, e.{Quote("Value")}, e.{Quote("Clock")} FROM {Quote("SyncEvents")} e "
                    + $"JOIN {Quote(table.Name)} t ON t.{Quote(key.Name)} = {(key.ProviderType == typeof(Guid) ? $"upper({logKey})" : logKey)} "
                    + $"WHERE e.{Quote("TableName")} = @table AND e.{Quote("ColumnName")} = @column AND t.{Quote(column.Name)} IS NULL";
                var logged = new List<(string RowKey, string? Value, HlcTimestamp Clock)>();
                await using (var command = Command(sql, [Text("@table", table.Name), Text("@column", column.Name)]))
                await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        logged.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), HlcTimestamp.Parse(reader.GetString(2))));
                    }
                }

                foreach (var latest in logged.GroupBy(l => l.RowKey).Select(g => g.MaxBy(l => l.Clock)))
                {
                    if (SyncModel.Deserialize(latest.Value, column.ProviderType) is not { } value
                        || await IsTombstonedAsync(table.Name, latest.RowKey, cancellationToken).ConfigureAwait(false))
                    {
                        continue;
                    }

                    if (!await ParentExistsAsync(table, column, value, cancellationToken).ConfigureAwait(false))
                    {
                        continue; // foreign keys are checked only when the whole sync is saved: a missing parent would undo it all
                    }

                    var rowKey = SyncModel.ParseRowKey(latest.RowKey, table.Key);
                    try
                    {
                        filled += await ExecuteAsync(
                            $"UPDATE {Quote(table.Name)} SET {Quote(column.Name)} = @v WHERE {KeyFilter(table)} AND {Quote(column.Name)} IS NULL",
                            [Parameter("@v", column, value), .. KeyParameters(table, rowKey)],
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (DbException) when (db.Database.IsSqlite())
                    {
                        // a value the row cannot take (its parent is gone): left empty, as it was
                    }
                }
            }

            return filled;
        }

        private async Task<bool> ParentExistsAsync(SyncTable table, SyncColumn column, object value, CancellationToken cancellationToken)
        {
            foreach (var fk in table.ForeignKeys.Where(f => f.Columns.Count == 1 && f.Columns[0] == column.Name))
            {
                if (model.Find(fk.PrincipalTable) is not { } parent || !parent.Columns.TryGetValue(fk.PrincipalColumns[0], out var principal))
                {
                    return false;
                }

                if (await ScalarAsync($"SELECT COUNT(*) FROM {Quote(parent.Name)} WHERE {Quote(principal.Name)} = @p", [Parameter("@p", principal, value)], cancellationToken).ConfigureAwait(false) == 0)
                {
                    return false;
                }
            }

            return !table.ForeignKeys.Any(f => f.Columns.Count > 1 && f.Columns.Contains(column.Name));
        }

        private DbParameter Text(string name, string value)
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            var parameter = command.CreateParameter();
            (parameter.ParameterName, parameter.Value) = (name, value);
            return parameter;
        }

        private enum ParentState
        {
            Present,
            Missing,
            Deleted,
        }

        /// <returns>The state of the first parent that is not there, with its table and key; or Present.</returns>
        private async Task<(ParentState State, string? Parent)> ParentsAsync(SyncTable table, Dictionary<string, (object? Value, HlcTimestamp Clock)> winners, CancellationToken cancellationToken)
        {
            foreach (var fk in table.ForeignKeys)
            {
                if (model.Find(fk.PrincipalTable) is not { } parent || fk.Columns.Any(c => !winners.TryGetValue(c, out var w) || w.Value is null))
                {
                    continue;
                }

                var parentKey = fk.Columns.Select(c => winners[c].Value).ToArray();
                if (parent.Key.Select(k => k.Name).SequenceEqual(fk.PrincipalColumns)
                    && await IsTombstonedAsync(parent.Name, SyncModel.RowKey(parentKey), cancellationToken).ConfigureAwait(false))
                {
                    return (ParentState.Deleted, $"{parent.Name} {SyncModel.RowKey(parentKey)}");
                }

                var filter = string.Join(" AND ", fk.PrincipalColumns.Select((c, i) => $"{Quote(c)} = @k{i}"));
                var parameters = fk.PrincipalColumns.Select((c, i) => Parameter($"@k{i}", parent.Columns[c], parentKey[i]));
                if (await ScalarAsync($"SELECT COUNT(*) FROM {Quote(parent.Name)} WHERE {filter}", [.. parameters], cancellationToken).ConfigureAwait(false) == 0)
                {
                    return (ParentState.Missing, $"{parent.Name} {SyncModel.RowKey(parentKey)}");
                }
            }

            return (ParentState.Present, null);
        }

        private Task<bool> IsTombstonedAsync(string table, string rowKey, CancellationToken cancellationToken) =>
            db.Set<SyncEventRecord>().AnyAsync(e => e.TableName == table && e.RowKey == rowKey && e.ColumnName == ChangeEvent.Deleted, cancellationToken);

        /// <summary>
        /// Each field's latest value; a key to a deleted parent that only lets go of its rows is emptied, as deleting
        /// the parent did on the device where it was deleted. A column added after the row was logged has its default.
        /// </summary>
        private async Task<Dictionary<string, (object? Value, HlcTimestamp Clock)>> WinnersAsync(SyncTable table, string rowKey, CancellationToken cancellationToken)
        {
            var winners = await LoggedWinnersAsync(table, rowKey, cancellationToken).ConfigureAwait(false);
            foreach (var fk in table.ForeignKeys.Where(f => f.LetsGo && f.Columns.All(c => winners.TryGetValue(c, out var w) && w.Value is not null)))
            {
                var parentKey = SyncModel.RowKey([.. fk.Columns.Select(c => winners[c].Value)]);
                if (model.Find(fk.PrincipalTable) is { } parent
                    && parent.Key.Select(k => k.Name).SequenceEqual(fk.PrincipalColumns)
                    && await IsTombstonedAsync(parent.Name, parentKey, cancellationToken).ConfigureAwait(false))
                {
                    foreach (var column in fk.Columns)
                    {
                        winners[column] = (null, winners[column].Clock);
                    }
                }
            }

            foreach (var (column, value) in LateColumns.Of(table.Name).Where(c => !winners.ContainsKey(c.Column)))
            {
                winners[column] = (value, default); // the oldest clock: any logged value is later
            }

            return winners;
        }

        private async Task<Dictionary<string, (object? Value, HlcTimestamp Clock)>> LoggedWinnersAsync(SyncTable table, string rowKey, CancellationToken cancellationToken)
        {
            var logged = await db.Set<SyncEventRecord>().AsNoTracking()
                .Where(e => e.TableName == table.Name && e.RowKey == rowKey)
                .Select(e => new { e.ColumnName, e.Value, e.Clock })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return logged
                .Where(e => table.Columns.ContainsKey(e.ColumnName)) // a column this version does not have is skipped
                .GroupBy(e => e.ColumnName)
                .Select(g => g.MaxBy(e => HlcTimestamp.Parse(e.Clock))!)
                .ToDictionary(e => e.ColumnName, e => (SyncModel.Deserialize(e.Value, table.Columns[e.ColumnName].ProviderType), HlcTimestamp.Parse(e.Clock)), StringComparer.Ordinal);
        }

        public Task<bool> ExistsAsync(SyncTable table, string rowKey, CancellationToken cancellationToken) =>
            ExistsAsync(table, SyncModel.ParseRowKey(rowKey, table.Key), cancellationToken);

        private async Task<bool> ExistsAsync(SyncTable table, object?[] key, CancellationToken cancellationToken) =>
            await ScalarAsync($"SELECT COUNT(*) FROM {Quote(table.Name)} WHERE {KeyFilter(table)}", KeyParameters(table, key), cancellationToken).ConfigureAwait(false) > 0;

        private static string KeyFilter(SyncTable table) => string.Join(" AND ", table.Key.Select((c, i) => $"{Quote(c.Name)} = @key{i}"));

        private DbParameter[] KeyParameters(SyncTable table, object?[] key) => [.. table.Key.Select((c, i) => Parameter($"@key{i}", c, key[i]))];

        private DbParameter Parameter(string name, SyncColumn column, object? value)
        {
            var mapping = _mappings.FindMapping(column.ProviderType, column.StoreType) ?? _mappings.FindMapping(column.ProviderType)
                ?? throw new InvalidOperationException($"No database mapping for {column.ProviderType.Name}.");
            using var command = db.Database.GetDbConnection().CreateCommand();
            return mapping.CreateParameter(command, name, value, column.IsNullable);
        }

        private async Task<int> ExecuteAsync(string sql, DbParameter[] parameters, CancellationToken cancellationToken)
        {
            await using var command = Command(sql, parameters);
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        private async Task<long> ScalarAsync(string sql, DbParameter[] parameters, CancellationToken cancellationToken)
        {
            await using var command = Command(sql, parameters);
            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        }

        private DbCommand Command(string sql, DbParameter[] parameters)
        {
            var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.Parameters.AddRange(parameters);
            return command;
        }

        private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
