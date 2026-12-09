using FamilyFinance.Domain.Budgets;
using FamilyFinance.Domain.Currencies;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Domain.Law;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// Rows that are "the same thing" made separately on two devices while they were apart: two rates for USD, two
/// budgets for one month, two instruments for one symbol, two positions in one ETF on one account, one imported
/// payment twice. Each device gets both after syncing and merges them the same way, so all end up alike:
/// <list type="bullet">
/// <item>the twin with the smaller id stays, the other is deleted (a fixed rule: devices never delete different
/// twins, which would lose both);</item>
/// <item>what was in the deleted twin is kept: the values of the twin changed last, the budget lines and the
/// purchases of both, and whatever pointed at the deleted twin now points at the one that stays.</item>
/// </list>
/// The merge is saved as an ordinary local change, so it is logged and sent like any other.
/// </summary>
internal sealed class TwinRows(FinanceDbContext db)
{
    /// <returns>Twins merged away.</returns>
    public async Task<int> MergeAsync(CancellationToken cancellationToken)
    {
        var merged = 0;
        merged += await MergeAsync(await db.CurrencyRates.ToListAsync(cancellationToken).ConfigureAwait(false), r => r.Currency, TakeLaterAsync, cancellationToken).ConfigureAwait(false);
        merged += await MergeAsync(await db.StatutoryRates.ToListAsync(cancellationToken).ConfigureAwait(false), r => r.ValidFrom, TakeLaterAsync, cancellationToken).ConfigureAwait(false);
        merged += await MergeAsync(await db.Set<MonthlyBudget>().ToListAsync(cancellationToken).ConfigureAwait(false), b => (b.Year, b.Month), MergeBudgetsAsync, cancellationToken).ConfigureAwait(false);

        // Instruments first: their twins' positions then meet on one instrument and merge in turn.
        merged += await MergeAsync(await db.Set<Instrument>().ToListAsync(cancellationToken).ConfigureAwait(false), i => i.QuoteSymbol, MergeInstrumentsAsync, cancellationToken).ConfigureAwait(false);
        merged += await MergeAsync(await db.Set<Holding>().ToListAsync(cancellationToken).ConfigureAwait(false), h => (h.AccountId, h.InstrumentId), MergeHoldingsAsync, cancellationToken).ConfigureAwait(false);

        var imported = await db.Transactions.Where(t => t.ExternalReference != null)
            .GroupBy(t => t.ExternalReference).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (imported.Count > 0)
        {
            var twins = await db.Transactions.Where(t => imported.Contains(t.ExternalReference)).ToListAsync(cancellationToken).ConfigureAwait(false);
            merged += await MergeAsync(twins, t => t.ExternalReference, MergeTransactionsAsync, cancellationToken).ConfigureAwait(false);
        }

        return merged;
    }

    private async Task<int> MergeAsync<T, TKey>(List<T> rows, Func<T, TKey> sameThing, Func<T, T, CancellationToken, Task> mergeInto, CancellationToken cancellationToken)
        where T : class
    {
        var merged = 0;
        foreach (var group in rows.GroupBy(sameThing).Where(g => g.Count() > 1))
        {
            var ordered = group.OrderBy(Id).ToList();
            foreach (var twin in ordered.Skip(1))
            {
                await mergeInto(ordered[0], twin, cancellationToken).ConfigureAwait(false);
                db.Remove(twin);
                merged++;
            }
        }

        if (merged > 0)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return merged;
    }

    /// <summary>The values of the twin changed last; with them the row says what was decided last.</summary>
    private async Task TakeLaterAsync<T>(T stays, T goes, CancellationToken cancellationToken)
        where T : class
    {
        if (await ChangedLaterAsync(goes, stays, cancellationToken).ConfigureAwait(false))
        {
            var values = db.Entry(goes).CurrentValues.Clone();
            foreach (var key in db.Entry(stays).Metadata.FindPrimaryKey()!.Properties)
            {
                values[key] = db.Entry(stays).Property(key.Name).CurrentValue;
            }

            db.Entry(stays).CurrentValues.SetValues(values);
        }
    }

    /// <summary>Lines planned on one device only stay; a line planned on both takes the later plan.</summary>
    private async Task MergeBudgetsAsync(MonthlyBudget stays, MonthlyBudget goes, CancellationToken cancellationToken)
    {
        var later = await ChangedLaterAsync(goes, stays, cancellationToken).ConfigureAwait(false);
        foreach (var line in goes.Lines.Where(l => later || stays.Lines.All(s => s.Group != l.Group)).ToList())
        {
            stays.Plan(line.Group, line.Amount);
        }
    }

    private async Task MergeInstrumentsAsync(Instrument stays, Instrument goes, CancellationToken cancellationToken)
    {
        await TakeLaterAsync(stays, goes, cancellationToken).ConfigureAwait(false);
        var positions = await db.Set<Holding>().Where(h => h.InstrumentId == goes.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var position in positions)
        {
            db.Entry(position).Property(h => h.InstrumentId).CurrentValue = stays.Id;
        }
    }

    /// <summary>Both devices' purchases and sales; the same trade (as from the same transfer) once.</summary>
    private Task MergeHoldingsAsync(Holding stays, Holding goes, CancellationToken cancellationToken)
    {
        var lots = stays.Lots.Union(goes.Lots).OrderBy(l => l.TradedAt).ToList();
        db.Entry(stays).Property<List<Lot>>("_lots").CurrentValue = lots;
        return Task.CompletedTask;
    }

    /// <summary>The same payment imported twice: one stays, with the later edits; a purchase linked to the other moves to it.</summary>
    private async Task MergeTransactionsAsync(Transaction stays, Transaction goes, CancellationToken cancellationToken)
    {
        await TakeLaterAsync(stays, goes, cancellationToken).ConfigureAwait(false);
        foreach (var position in await db.Set<Holding>().ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (position.Lots.Any(l => l.TransactionId == goes.Id))
            {
                db.Entry(position).Property<List<Lot>>("_lots").CurrentValue =
                    [.. position.Lots.Select(l => l.TransactionId == goes.Id ? l with { TransactionId = stays.Id } : l)];
            }
        }
    }

    private async Task<bool> ChangedLaterAsync(object row, object than, CancellationToken cancellationToken) =>
        string.CompareOrdinal(await LastChangeAsync(row, cancellationToken).ConfigureAwait(false), await LastChangeAsync(than, cancellationToken).ConfigureAwait(false)) > 0;

    /// <summary>The clock of the row's latest logged change (clocks sort as text); empty if never logged.</summary>
    private async Task<string> LastChangeAsync(object row, CancellationToken cancellationToken)
    {
        var entry = db.Entry(row);
        var table = entry.Metadata.GetTableName();
        var key = RowKey(entry);
        return await db.Set<SyncEventRecord>().AsNoTracking()
            .Where(e => e.TableName == table && e.RowKey == key)
            .OrderByDescending(e => e.Clock).Select(e => e.Clock)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? string.Empty;
    }

    private static string RowKey(EntityEntry entry) =>
        SyncModel.RowKey(entry.Metadata.FindPrimaryKey()!.Properties.Select(p => SyncModel.ToProvider(p, entry.Property(p.Name).CurrentValue)));

    private Guid Id<T>(T row)
        where T : class => (Guid)db.Entry(row).Property("Id").CurrentValue!;
}
