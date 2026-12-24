using FamilyFinance.Application.Sync;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Sync;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>A device that joins late reads rows logged before some of today's columns existed.</summary>
public sealed class SyncNewDeviceTests : IAsyncLifetime
{
    private static readonly Currency Eur = new("EUR");
    private readonly SqliteConnection _old = new("Data Source=:memory:");
    private readonly SqliteConnection _new = new("Data Source=:memory:");
    private readonly SyncClock _oldClock = new(TimeProvider.System);
    private readonly SyncClock _newClock = new(TimeProvider.System);

    public async Task InitializeAsync()
    {
        foreach (var (connection, clock) in new[] { (_old, _oldClock), (_new, _newClock) })
        {
            await connection.OpenAsync();
            await using var db = Context(connection, clock);
            await db.Database.MigrateAsync(); // as in the app: the defaults of added columns come from the migrations
        }
    }

    public async Task DisposeAsync()
    {
        await _old.DisposeAsync();
        await _new.DisposeAsync();
        _oldClock.Dispose();
        _newClock.Dispose();
    }

    [Fact]
    public async Task RowsLoggedBeforeARequiredColumnWasAdded_ArriveWithItsDefault()
    {
        await AddReceiptWithPaymentAndGoalAsync();
        var log = (await UnpublishedAsync()).Where(e => (e.Table, e.Column) is not (("Receipts", "PaymentsChecked") or ("Goals", "SetAsides") or ("Accounts", "IsPrivate"))).ToList();

        await using (var db = Context(_new, _newClock))
        {
            var result = await new EfSyncStore(db, _newClock).ApplyAsync(log, default);
            Assert.Equal((0, 0), (result.Pending, result.Rejected));
        }

        await using var check = Context(_new, _newClock);
        var receipt = await check.Receipts.Include(r => r.Lines).SingleAsync();
        Assert.False(receipt.PaymentsChecked);
        Assert.Single(receipt.Lines);
        Assert.Equal(receipt.Id, (await check.Transactions.SingleAsync()).ReceiptId);
        Assert.Empty((await check.Goals.SingleAsync()).SetAsides);
        Assert.Empty(await new EfSyncStore(check, _newClock).UnpublishedAsync(default)); // nothing goes back to the others
    }

    [Fact]
    public async Task RowsAlreadyWaitingForTheColumn_AreWrittenByTheNextSync()
    {
        await AddReceiptWithPaymentAndGoalAsync();
        await using var db = Context(_new, _newClock);
        var store = new EfSyncStore(db, _newClock);
        await store.ApplyAsync((await UnpublishedAsync()).Where(e => e is not { Table: "Receipts", Column: "PaymentsChecked" or "StoreName" }).ToList(), default);
        Assert.Equal(3, await db.Set<SyncPendingRow>().CountAsync()); // the receipt, its line and its payment

        await store.ApplyAsync((await UnpublishedAsync()).Where(e => e is { Table: "Receipts", Column: "StoreName" }).ToList(), default);

        Assert.Empty(await db.Set<SyncPendingRow>().ToListAsync());
        Assert.NotNull((await db.Transactions.SingleAsync()).ReceiptId);
    }

    [Fact]
    public async Task AnEditArrivingBeforeTheCreation_StillWaits()
    {
        await AddReceiptWithPaymentAndGoalAsync();
        var edit = (await UnpublishedAsync()).Where(e => (e.Table, e.Column) is ("Receipts", "Id" or "StoreName")).ToList();

        await using var db = Context(_new, _newClock);
        Assert.Equal(1, (await new EfSyncStore(db, _newClock).ApplyAsync(edit, default)).Pending);
        Assert.Empty(await db.Receipts.ToListAsync());
    }

    [Fact]
    public async Task EveryRequiredColumnAddedToASyncedTable_IsAmongTheLateColumns()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = Context(connection, _oldClock);
        var migrator = db.GetService<IMigrator>();
        var migrations = db.Database.GetMigrations().ToList();
        var syncStarts = migrations.FindIndex(m => m.EndsWith("_PayslipLineIdsRandom", StringComparison.Ordinal)); // the last change made for sync itself

        await migrator.MigrateAsync(migrations[syncStarts]);
        var before = await RequiredColumnsAsync(connection);
        var late = new List<string>();
        foreach (var migration in migrations.Skip(syncStarts + 1))
        {
            await migrator.MigrateAsync(migration);
            var after = await RequiredColumnsAsync(connection);
            late.AddRange(after.Where(c => before.Any(b => b.Table == c.Table) && !before.Contains(c)).Select(c => $"{c.Table}.{c.Column}"));
            before = after;
        }

        var stillThere = late.Intersect(before.Select(c => $"{c.Table}.{c.Column}"));
        var known = before.Select(c => c.Table).Distinct().SelectMany(t => LateColumns.Of(t).Select(c => $"{t}.{c.Column}"));
        Assert.Equal(stillThere.Order(StringComparer.Ordinal), known.Order(StringComparer.Ordinal));
    }

    private static async Task<List<(string Table, string Column)>> RequiredColumnsAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT m.name, c.name FROM sqlite_master m, pragma_table_info(m.name) c WHERE m.type = 'table' AND c.\"notnull\" = 1";
        var columns = new List<(string, string)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add((reader.GetString(0), reader.GetString(1)));
        }

        return columns;
    }

    private async Task AddReceiptWithPaymentAndGoalAsync()
    {
        await using var db = Context(_old, _oldClock);
        var account = new Account(Guid.NewGuid(), "Сметка", AccountType.BankCurrent, Eur, Ownership.Shared, Money.Zero(Eur));
        var category = new Category(Guid.NewGuid(), "Пробна", CategoryKind.Expense);
        var receipt = new Receipt(Guid.NewGuid(), "Пример", new DateTimeOffset(2026, 10, 5, 12, 0, 0, TimeSpan.FromHours(3)), new Money(2m, Eur), Ownership.Shared);
        receipt.AddLine("Хляб", 1m, QuantityUnit.Piece, new Money(2m, Eur), new Money(2m, Eur));
        var payment = Transaction.Expense(Guid.NewGuid(), receipt.IssuedAt, new Money(2m, Eur), account.Id, category.Id, Ownership.Shared, "Хляб");
        payment.AttachReceipt(receipt.Id);
        db.AddRange(account, category, receipt, payment, new Goal(Guid.NewGuid(), "Море", new Money(1000m, Eur), new DateOnly(2027, 7, 1), Ownership.Shared, DateTimeOffset.UnixEpoch));
        await db.SaveChangesAsync();
    }

    private async Task<IReadOnlyList<ChangeEvent>> UnpublishedAsync()
    {
        await using var db = Context(_old, _oldClock);
        return await new EfSyncStore(db, _oldClock).UnpublishedAsync(default);
    }

    private static FinanceDbContext Context(SqliteConnection connection, SyncClock clock) =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(connection).AddInterceptors(new ChangeCaptureInterceptor(clock)).Options);
}
