using System.Data.Common;
using System.Text.Json;
using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>Changes split by who may read them.</summary>
/// <param name="Family">For the whole family.</param>
/// <param name="Private">Only for this member's own devices ("само моя").</param>
public sealed record RoutedChanges(IReadOnlyList<ChangeEvent> Family, IReadOnlyList<ChangeEvent> Private);

/// <summary>
/// Decides, when changes are sent, which rows belong to the member's "само моя" space:
/// <list type="bullet">
/// <item>an account marked private;</item>
/// <item>every movement that touches a private account — including a transfer to or from a shared one, which is all
/// or nothing so other devices never get a row that points at an account they do not have;</item>
/// <item>its holdings, and receipts used only by private movements (with their lines);</item>
/// <item>where the photos of those are kept and the keys that open them.</item>
/// </list>
/// When an account stops being private, what was kept private is sent again for the family.
/// </summary>
public sealed class SpaceRouter(FinanceDbContext db, SyncClock clocks)
{
    internal const string PrivateAccountsKey = "private.accounts";
    private IReadOnlyList<string>? _current;

    public async Task<RoutedChanges> RouteAsync(IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _current = await ColumnAsync(connection, "SELECT Id FROM Accounts WHERE IsPrivate = 1", cancellationToken).ConfigureAwait(false);
            var current = await RowsAsync(connection, _current, cancellationToken).ConfigureAwait(false);

            var all = events.ToList();
            if (await PreviousAsync(cancellationToken).ConfigureAwait(false) is { } previous)
            {
                var noLongerPrivate = (await RowsAsync(connection, previous, cancellationToken).ConfigureAwait(false)).Except(current).ToHashSet();
                all.AddRange(await AgainAsync(noLongerPrivate, cancellationToken).ConfigureAwait(false));
            }

            return new RoutedChanges(
                [.. all.Where(e => !current.Contains((e.Table, e.RowKey)))],
                [.. all.Where(e => current.Contains((e.Table, e.RowKey)))]);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>After the changes reached the relay: remember which accounts were private this time.</summary>
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_current is null)
        {
            return;
        }

        var text = JsonSerializer.Serialize(_current);
        var state = await db.Set<SyncStateRecord>().FirstOrDefaultAsync(s => s.Key == PrivateAccountsKey, cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            db.Set<SyncStateRecord>().Add(new SyncStateRecord { Key = PrivateAccountsKey, Value = text });
        }
        else
        {
            state.Value = text;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<string>?> PreviousAsync(CancellationToken cancellationToken) =>
        await db.Set<SyncStateRecord>().AsNoTracking().Where(s => s.Key == PrivateAccountsKey).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } text
            ? JsonSerializer.Deserialize<List<string>>(text)
            : null; // first time: nothing was private before

    /// <summary>The rows that are private when <paramref name="accounts"/> (ids as stored) are.</summary>
    private static async Task<HashSet<(string Table, string RowKey)>> RowsAsync(DbConnection connection, IReadOnlyList<string> accounts, CancellationToken cancellationToken)
    {
        var rows = new HashSet<(string, string)>();
        if (accounts.Count == 0)
        {
            return rows;
        }

        var ids = string.Join(",", accounts.Select(Quote));
        void Add(string table, IEnumerable<string> keys)
        {
            foreach (var key in keys)
            {
                // Stored as text; the change log keeps the Guid itself (the model's value), so it is compared as one.
                rows.Add((table, SyncModel.RowKey([Guid.TryParse(key, out var id) ? id : key])));
            }
        }

        Add("Accounts", accounts);
        Add("Transactions", await ColumnAsync(connection, $"SELECT Id FROM Transactions WHERE AccountId IN ({ids}) OR TargetAccountId IN ({ids})", cancellationToken).ConfigureAwait(false));
        Add("Holdings", await ColumnAsync(connection, $"SELECT Id FROM Holdings WHERE AccountId IN ({ids})", cancellationToken).ConfigureAwait(false));
        var receipts = await ColumnAsync(connection,
            $"SELECT ReceiptId FROM Transactions WHERE ReceiptId IS NOT NULL GROUP BY ReceiptId HAVING SUM(CASE WHEN AccountId IN ({ids}) OR TargetAccountId IN ({ids}) THEN 0 ELSE 1 END) = 0",
            cancellationToken).ConfigureAwait(false);
        Add("Receipts", receipts);
        if (receipts.Count > 0)
        {
            Add("ReceiptLines", await ColumnAsync(connection, $"SELECT Id FROM ReceiptLines WHERE ReceiptId IN ({string.Join(",", receipts.Select(Quote))})", cancellationToken).ConfigureAwait(false));
        }

        // Where the photos of those movements and receipts are and their keys: only for the owner's devices.
        var files = await ColumnAsync(connection,
            $"SELECT j.value FROM Transactions t, json_each(t.Attachments) j WHERE t.AccountId IN ({ids}) OR t.TargetAccountId IN ({ids})"
            + (receipts.Count > 0 ? $" UNION SELECT j.value FROM Receipts r, json_each(r.Images) j WHERE r.Id IN ({string.Join(",", receipts.Select(Quote))})" : string.Empty),
            cancellationToken).ConfigureAwait(false);
        foreach (var file in files)
        {
            rows.Add(("AttachmentCopies", SyncModel.RowKey([file]))); // the key is text, never read as a Guid
        }

        return rows;
    }

    /// <summary>Full copies of rows that were private and now are the family's, as of now.</summary>
    private async Task<List<ChangeEvent>> AgainAsync(HashSet<(string Table, string RowKey)> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var tables = rows.Select(r => r.Table).ToHashSet(StringComparer.Ordinal);
        foreach (var type in db.Model.GetEntityTypes().Where(t => t.BaseType is null && !t.IsOwned() && t.GetTableName() is { } name && tables.Contains(name)))
        {
            var set = (IQueryable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(type.ClrType).Invoke(db, null)!;
            await set.AsTracking().LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        var stamp = (await clocks.GetAsync(db, cancellationToken).ConfigureAwait(false)).Tick();
        var events = ChangeCaptureInterceptor.Tracked(db, e => e.State == EntityState.Unchanged)
            .SelectMany(x => ChangeCaptureInterceptor.Events(x.Entry, x.Table, stamp))
            .Where(e => rows.Contains((e.Table, e.RowKey)))
            .ToList();
        db.ChangeTracker.Clear();
        return events;
    }

    private static string Quote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static async Task<List<string>> ColumnAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
