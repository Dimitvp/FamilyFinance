using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class DatabaseInitializerTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task NewDatabase_GetsAllMigrations()
    {
        await DatabaseInitializer.MigrateAsync(_db, default);

        Assert.Empty(await _db.Database.GetPendingMigrationsAsync());
        Assert.Equal(0, await _db.Payslips.CountAsync());
    }

    [Fact]
    public async Task LegacyDatabaseWithoutHistory_KeepsDataAndGainsNewTables()
    {
        // Simulate a database made by EnsureCreated before migrations: InitialCreate schema, no history table.
        var initial = _db.Database.GetMigrations().First();
        await _db.GetService<IMigrator>().MigrateAsync(initial);
        await _db.Database.ExecuteSqlRawAsync("DROP TABLE \"__EFMigrationsHistory\"");
        await _db.Database.ExecuteSqlRawAsync("INSERT INTO \"Members\" (\"Id\", \"Name\", \"Role\") VALUES ('3f2504e0-4f89-11d3-9a0c-0305e82c3301', 'Аз', 'Self')");

        await DatabaseInitializer.MigrateAsync(_db, default);

        Assert.Equal(1, await _db.Members.CountAsync());
        Assert.Equal(0, await _db.Payslips.CountAsync());
        Assert.Empty(await _db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task AGoalOnAnAccount_BecomesAGoalFilledByThatAccount()
    {
        var beforeGoals = _db.Database.GetMigrations().Last(m => m.EndsWith("_MonthlyReview", StringComparison.Ordinal));
        await _db.GetService<IMigrator>().MigrateAsync(beforeGoals);
        const string id = "3F2504E0-4F89-11D3-9A0C-0305E82C3301";
        await _db.Database.ExecuteSqlRawAsync($"""
            INSERT INTO "Accounts" ("Id", "Name", "Type", "Currency", "OwnerMemberId", "OpeningBalanceAmount", "OpeningBalanceCurrency",
                                    "GoalAmount", "GoalCurrency", "GoalDate", "IsArchived", "IsEmergencyFund", "IsPrivate")
            VALUES ('{id}', 'Почивка', 'Savings', 'EUR', NULL, '600.0', 'EUR', '1200.0', 'EUR', '2027-06-30', 0, 0, 0)
            """);

        await DatabaseInitializer.MigrateAsync(_db, default);

        var goal = Assert.Single(await _db.Goals.AsNoTracking().ToListAsync());
        Assert.Equal((Guid.Parse(id), "Почивка", 1200m, new DateOnly(2027, 6, 30)), (goal.Id, goal.Name, goal.Target.Amount, goal.By));
        Assert.Equal([Guid.Parse(id)], goal.AccountIds);
        Assert.Equal(0m, goal.SavedElsewhere.Amount);
    }

    [Fact]
    public async Task AHomesValueToday_StartsItsHistory()
    {
        var beforeProperties = _db.Database.GetMigrations().Last(m => m.EndsWith("_Dividends", StringComparison.Ordinal));
        await _db.GetService<IMigrator>().MigrateAsync(beforeProperties);
        await _db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "PersonalAssets" ("Id", "Name", "Kind", "ValuedOn", "ValueAmount", "ValueCurrency", "PricePages")
            VALUES ('3F2504E0-4F89-11D3-9A0C-0305E82C3302', 'Жилище', 'Home', '2026-11-01', '150000.0', 'EUR', '[]'),
                   ('3F2504E0-4F89-11D3-9A0C-0305E82C3303', 'Кола', 'Car', '2026-11-01', '9000.0', 'EUR', '[]')
            """);

        await DatabaseInitializer.MigrateAsync(_db, default);

        var history = Assert.Single(await _db.AssetValuations.AsNoTracking().ToListAsync());
        Assert.Equal((150_000m, new DateOnly(2026, 11, 1)), (history.Value.Amount, history.ValuedOn));
    }
}
