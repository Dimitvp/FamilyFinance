using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>One name per store: invented shops, each step in a context of its own as in the app.</summary>
public sealed class StoreNameServiceTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Noon = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Open();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    private FinanceDbContext Open() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);

    private static ReceiptInput Input(string store, int day = 0) =>
        new(store, Noon.AddDays(day), null, null, [new ReceiptLineInput("Домати", 1m, QuantityUnit.Kilogram, 3.20m)], []);

    private async Task<Guid> SaveReceiptAsync(ReceiptInput input, Guid? id = null)
    {
        await using var db = Open();
        var service = new ReceiptEntryService(
            new ReceiptRepository(db), new ProductRepository(db), new MerchantRepository(db), new TransactionRepository(db), new BaseCurrency(), new KeyOnlyAttachments(), db);
        return await service.SaveAsync(id, input, CancellationToken.None);
    }

    private async Task<IReadOnlyList<StoreSummary>> StoresAsync()
    {
        await using var db = Open();
        return await new EfStoreQueries(db, TimeZoneInfo.Utc).ListAsync(CancellationToken.None);
    }

    private async Task UseNameAsync(string name, params string[] stores)
    {
        var all = await StoresAsync();
        await using var db = Open();
        await new StoreNameService(new MerchantRepository(db), new ReceiptRepository(db), db)
            .UseNameAsync([.. stores.Select(s => all.Single(x => x.Name == s).Id)], name, CancellationToken.None);
    }

    [Fact]
    public async Task List_CountsReceipts_AndShowsTheLastVisit()
    {
        await SaveReceiptAsync(Input("Ябълка"));
        await SaveReceiptAsync(Input("Ябълка", day: 3));

        var store = Assert.Single(await StoresAsync());

        Assert.Equal(("Ябълка", 2, new DateOnly(2026, 11, 13)), (store.Name, store.Receipts, store.LastVisit));
        Assert.Empty(store.OtherNames);
    }

    [Fact]
    public async Task UseName_OnOneStore_CorrectsIt_AndTheOldNameStillMeansIt()
    {
        await SaveReceiptAsync(Input("Ябалка"));

        await UseNameAsync(" Ябълка ", "Ябалка");
        await SaveReceiptAsync(Input("Ябалка", day: 1));

        var store = Assert.Single(await StoresAsync());
        Assert.Equal(("Ябълка", 2), (store.Name, store.Receipts));
        Assert.Equal(["Ябалка"], store.OtherNames);
    }

    [Fact]
    public async Task UseName_OnSeveral_LeavesOneStore_WithEveryReceipt_EachWithItsOwnText()
    {
        await SaveReceiptAsync(Input("Ябълка"));
        await SaveReceiptAsync(Input("При Мими", day: 1));
        await SaveReceiptAsync(Input("Круша", day: 2));

        await UseNameAsync("Плод и зеленчук", "Ябълка", "При Мими");

        Assert.Equal([("Круша", 1), ("Плод и зеленчук", 2)], (await StoresAsync()).Select(s => (s.Name, s.Receipts)));
        await using var db = Open();
        Assert.Equal(["Круша", "При Мими", "Ябълка"], (await db.Receipts.Select(r => r.StoreName).ToListAsync()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task UseName_OfAStoreThatWasNotChosen_JoinsIt()
    {
        await SaveReceiptAsync(Input("Ябалка"));
        await SaveReceiptAsync(Input("Ябълка"));
        var existing = (await StoresAsync()).Single(s => s.Name == "Ябълка").Id;

        await UseNameAsync("ябълка", "Ябалка");

        var store = Assert.Single(await StoresAsync());
        Assert.Equal((existing, 2), (store.Id, store.Receipts));
    }

    [Fact]
    public async Task EditingAReceipt_AfterTheMerge_KeepsItInTheMergedStore()
    {
        await SaveReceiptAsync(Input("Ябълка"));
        var id = await SaveReceiptAsync(Input("При Мими"));
        await UseNameAsync("Ябълка", "Ябълка", "При Мими");

        await SaveReceiptAsync(Input("При Мими", day: 5), id);

        Assert.Equal(2, Assert.Single(await StoresAsync()).Receipts);
    }

    [Fact]
    public async Task UseName_Blank_IsRefused()
    {
        await SaveReceiptAsync(Input("Ябълка"));

        await Assert.ThrowsAsync<DomainException>(() => UseNameAsync("  ", "Ябълка"));
    }
}
