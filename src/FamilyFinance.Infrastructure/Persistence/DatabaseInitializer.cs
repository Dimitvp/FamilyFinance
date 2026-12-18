using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace FamilyFinance.Infrastructure.Persistence;

/// <summary>
/// Brings the local database to the current schema with EF migrations, so new sections (payslips, receipts…)
/// appear without losing data.
/// </summary>
public static class DatabaseInitializer
{
    private const string HistoryTable = "__EFMigrationsHistory";

    public static async Task MigrateAsync(FinanceDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        await BaselineLegacyDatabaseAsync(db, cancellationToken).ConfigureAwait(false);

        // Almost every start finds nothing to do: only a read then. Migrate itself takes a lock with writes to the file
        // (slow on a phone) even when there is nothing to apply.
        if (!(await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any())
        {
            return;
        }

        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Databases created by EnsureCreated (before migrations existed) already hold the InitialCreate schema
    /// but no migration history. Record InitialCreate as applied so only the newer migrations run.
    /// </summary>
    private static async Task BaselineLegacyDatabaseAsync(FinanceDbContext db, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(db, "Accounts", cancellationToken).ConfigureAwait(false)
            || await TableExistsAsync(db, HistoryTable, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var initial = db.Database.GetMigrations().First();
        var version = ProductInfo.GetVersion();
        await db.Database.ExecuteSqlRawAsync(
            $"CREATE TABLE \"{HistoryTable}\" (\"MigrationId\" TEXT NOT NULL CONSTRAINT \"PK_{HistoryTable}\" PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL);",
            cancellationToken).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({initial}, {version});",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> TableExistsAsync(FinanceDbContext db, string table, CancellationToken cancellationToken) =>
        await db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = {table}")
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false) > 0;
}
