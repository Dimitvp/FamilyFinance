using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reviews;
using FamilyFinance.Domain.Reviews;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class MonthlyReviewServiceTests : IAsyncLifetime
{
    private static readonly DateOnly October = new(2026, 10, 1);
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly OwnerFilter Everyone = new(OwnerFilterKind.Everyone);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task NotesAndMarks_AreKeptPerMonth()
    {
        var rule = await Run(s => s.AddPrincipleAsync("Не купувам на изплащане", default));
        await Run(s => s.SaveNotesAsync(new DateOnly(2026, 11, 20), "Без заеми", "Повече в копчинките", default));
        await Run(s => s.MarkAsync(November, rule, PrincipleOutcome.Kept, default));

        var november = await Run(s => s.LoadAsync(November, Everyone, default));
        var october = await Run(s => s.LoadAsync(October, Everyone, default));

        Assert.Equal("Без заеми", november.WentWell);
        Assert.Equal(PrincipleOutcome.Kept, november.Principles.Single().Outcome);
        Assert.Equal(string.Empty, october.WentWell);
        Assert.Equal(PrincipleOutcome.NotMarked, october.Principles.Single().Outcome);
    }

    [Fact]
    public async Task EarlierMonths_CountHowOftenAPrincipleWasKept_AndBringBackWhatToChange()
    {
        var rule = await Run(s => s.AddPrincipleAsync("Първо спестявам, после харча", default));
        await Run(s => s.MarkAsync(new DateOnly(2026, 9, 1), rule, PrincipleOutcome.Kept, default));
        await Run(s => s.MarkAsync(October, rule, PrincipleOutcome.Broken, default));
        await Run(s => s.SaveNotesAsync(October, null, "Да спра абонамента", default));

        var november = await Run(s => s.LoadAsync(November, Everyone, default));

        var view = november.Principles.Single();
        Assert.Equal((1, 2), (view.KeptInRecentMonths, view.MarkedInRecentMonths));
        Assert.Equal("Да спра абонамента", november.LastToChange);
    }

    [Fact]
    public async Task ARetiredPrinciple_StaysOnlyWhereItWasMarked()
    {
        var rule = await Run(s => s.AddPrincipleAsync("Без кафе навън", default));
        await Run(s => s.MarkAsync(October, rule, PrincipleOutcome.Kept, default));
        await Run(s => s.RetirePrincipleAsync(rule, default));

        Assert.True((await Run(s => s.LoadAsync(October, Everyone, default))).Principles.Single().IsRetired);
        Assert.Empty((await Run(s => s.LoadAsync(November, Everyone, default))).Principles);
    }

    private async Task<T> Run<T>(Func<MonthlyReviewService, Task<T>> work)
    {
        await using var db = Context();
        var queries = new EfTransactionQueries(db, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency());
        return await work(new MonthlyReviewService(new MonthlyReviewRepository(db), new PrincipleRepository(db), queries, db, TimeProvider.System));
    }

    private async Task Run(Func<MonthlyReviewService, Task> work) => await Run(async s => { await work(s); return 0; });

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
}
