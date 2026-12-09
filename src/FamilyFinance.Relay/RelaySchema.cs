using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FamilyFinance.Relay;

/// <summary>The relay's PostgreSQL schema, kept with EF Core migrations.</summary>
public static class RelaySchema
{
    /// <summary>
    /// Applies the migrations. The first deployment (03.12.2026) made its tables with EnsureCreated, which records no
    /// history: such a database is marked as having the first migration, which made exactly those tables.
    /// </summary>
    public static async Task MigrateAsync(RelayDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false)
            && !await TableExistsAsync(db, HistoryRepository.DefaultTableName, cancellationToken).ConfigureAwait(false)
            && await TableExistsAsync(db, "Families", cancellationToken).ConfigureAwait(false))
        {
            var history = db.GetService<IHistoryRepository>();
            await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript(), cancellationToken).ConfigureAwait(false);
            var first = db.Database.GetMigrations().First();
            await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(first, ProductInfo.GetVersion())), cancellationToken).ConfigureAwait(false);
        }

        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> TableExistsAsync(RelayDbContext db, string table, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<bool>($"SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = {table}) AS \"Value\"")
            .SingleAsync(cancellationToken).ConfigureAwait(false);
}

/// <summary>Used only by <c>dotnet ef migrations add</c>.</summary>
public sealed class RelayDesignTimeFactory : IDesignTimeDbContextFactory<RelayDbContext>
{
    public RelayDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<RelayDbContext>().UseNpgsql("Host=localhost;Database=relay_design").Options);
}
