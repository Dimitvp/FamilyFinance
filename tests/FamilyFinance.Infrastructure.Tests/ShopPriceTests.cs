using System.IO.Compression;
using System.Net;
using System.Text;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.ShopPrices;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using FamilyFinance.Infrastructure.ShopPrices;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Invented receipts and an invented KZP archive: our water and bread priced in two chains.</summary>
public sealed class ShopPriceTests : IAsyncLifetime
{
    private const string Header = "\"Населено място\",\"Търговски обект\",\"Наименование на продукта\",\"Код на продукта\",\"Категория\",\"Цена на дребно\",\"Цена в промоция\"\n";

    private static readonly string Lidl = Header
        + "\"68134\",\"106 - София/ул. Хан Кубрат 67\",\"Минерална вода Devin 1,5 л\",\"1\",\"1\",\"0.65\",\"0.49\"\n"
        + "\"68134\",\"106 - София/ул. Хан Кубрат 67\",\"Хляб Добруджа 500 г\",\"2\",\"2\",\"1.10\",\"\"\n";

    private static readonly string Billa = Header
        + "\"68134\",\"Билла 101 СОФИЯ БУЛ.БЪЛГАРИЯ 55\",\"1.5Л ВОДА МИНЕРАЛНА ДЕВИН\",\"A1\",\"1\",\"0.69\",\"\"\n"
        + "\"68134\",\"Билла 102 СОФИЯ ЛЮЛИН\",\"1.5Л ВОДА МИНЕРАЛНА ДЕВИН\",\"A1\",\"1\",\"0.62\",\"\"\n";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "kzp-tests-" + Guid.NewGuid().ToString("N"));
    private FinanceDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }
    }

    private static byte[] Archive()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (file, csv) in new[] { ("Лидл България_131071587.csv", Lidl), ("Билла (Билла България ЕООД)_130007884.csv", Billa) })
            {
                using var writer = new StreamWriter(zip.CreateEntry(file).Open(), new UTF8Encoding(true));
                writer.Write(csv);
            }
        }

        return stream.ToArray();
    }

    private (KzpShopPriceSource Source, Handler Handler) Source(string publishedDay)
    {
        var handler = new Handler(publishedDay, Archive());
        var time = new FixedTime(new DateTimeOffset(2026, 11, 27, 9, 0, 0, TimeSpan.Zero));
        return (new KzpShopPriceSource(new HttpClient(handler), new KzpOptions(_cache, BaseUrl: "https://kzp.test/files/"), time, new FamilyFinance.Application.ShopPrices.ShopSettlement()), handler);
    }

    private ShopPriceService Service(IShopPriceSource source) =>
        new(source, new ProductRepository(_db), new EfReceiptQueries(_db, TimeZoneInfo.Utc, new PersonalInflationCalculator(), new StorePriceComparer(), new FamilyFinance.Application.Currencies.BaseCurrency()), _db);

    [Fact]
    public async Task Source_FallsBackToTheNewestPublishedDay_AndCachesIt()
    {
        var (source, handler) = Source("2026-11-26");

        var snapshot = await source.LatestAsync(refresh: false, default);
        var again = await source.LatestAsync(refresh: false, default);

        Assert.NotNull(snapshot);
        Assert.Equal(new DateOnly(2026, 11, 26), snapshot.Date);
        Assert.Equal(["/files/2026-11-27.zip", "/files/2026-11-26.zip"], handler.Requested);
        Assert.Same(snapshot, again);
        Assert.True(File.Exists(Path.Combine(_cache, "2026-11-26.zip")));
        source.Dispose();
    }

    [Fact]
    public async Task Source_KeepsTheOffersRead_SoANewStartDoesNotReadTheArchiveAgain()
    {
        var (first, _) = Source("2026-11-26");
        var read = await first.LatestAsync(refresh: false, default);
        first.Dispose();
        var archive = Path.Combine(_cache, "2026-11-26.zip");
        var kept = Path.Combine(_cache, "2026-11-26.68134.offers");
        Assert.True(File.Exists(kept));

        // The archive is no longer readable (and older than what was kept): only the kept offers can give the prices.
        await File.WriteAllBytesAsync(archive, [1, 2, 3]);
        File.SetLastWriteTimeUtc(archive, File.GetLastWriteTimeUtc(kept).AddMinutes(-1));
        var (again, _) = Source("2026-11-26");
        var restarted = await again.LatestAsync(refresh: false, default);
        again.Dispose();

        Assert.NotNull(read);
        Assert.NotNull(restarted);
        Assert.Equal(read.Offers, restarted.Offers);
    }

    [Fact]
    public async Task Source_ReadsTheArchiveAgain_WhenTheKeptOffersAreDamaged()
    {
        var (first, _) = Source("2026-11-26");
        var read = await first.LatestAsync(refresh: false, default);
        first.Dispose();
        await File.WriteAllBytesAsync(Path.Combine(_cache, "2026-11-26.68134.offers"), [5, 70, 70]);

        var (again, _) = Source("2026-11-26");
        var restarted = await again.LatestAsync(refresh: false, default);
        again.Dispose();

        Assert.NotNull(read);
        Assert.Equal(read.Offers, restarted!.Offers);
    }

    [Fact]
    public void OfferCache_WritesAndReadsBack_PromotionsAndRepeatedStores()
    {
        Directory.CreateDirectory(_cache);
        var archive = Path.Combine(_cache, "2026-11-26.zip");
        File.WriteAllBytes(archive, []);
        File.SetLastWriteTimeUtc(archive, DateTime.UtcNow.AddMinutes(-1));
        ShopOffer[] offers =
        [
            new("Лидл", "106 - София/ул. Хан Кубрат 67", "Минерална вода Devin 1,5 л", 1, 0.65m, 0.49m),
            new("Лидл", "106 - София/ул. Хан Кубрат 67", "Хляб Добруджа 500 г", 2, 1.10m, null),
            new("Билла", "Билла 101 СОФИЯ", "1.5Л ВОДА МИНЕРАЛНА ДЕВИН", 1, 0.69m, null),
        ];
        var path = ShopOfferCache.PathFor(archive, "68134");

        ShopOfferCache.Write(path, offers);

        Assert.Equal(offers, ShopOfferCache.TryRead(path, archive));
    }

    [Fact]
    public async Task Cheapest_PricesLinkedProductsPerUnit_AgainstWhatWePaid()
    {
        await new ReceiptImportService(
            new ReceiptRepository(_db), new ProductRepository(_db), new MerchantRepository(_db), new TransactionRepository(_db),
            new AccountRepository(_db), new MemberRepository(_db), TimeZoneInfo.Utc, _db)
            .ImportAsync(new ReceiptsData([], [new ReceiptData(
                "a.jpg", "fantastico", "Фантастико", new DateOnly(2026, 11, 20), "12:00:00", "EUR", 1.79m, false, [],
                [new("ВОДА", "Минерална вода Девин 1.5 л", "напитки", 1, "бр", 0.79m, 0.79m), new("ХЛЯБ", "Хляб Добруджа 500 г", "хляб", 1, "бр", 1.00m, 1.00m)])]), default);
        var (source, _) = Source("2026-11-27");
        var service = Service(source);
        var snapshot = (await service.SnapshotAsync(refresh: false, default))!;
        var water = (await service.ProductsAsync(OwnerFilter.Everyone, default)).Single(p => p.Name.StartsWith("Минерална", StringComparison.Ordinal));

        var suggestions = await service.SuggestAsync(water.ProductId, snapshot, default);
        Assert.Equal(["Лидл", "Билла"], suggestions.Select(s => s.Item.Chain));
        foreach (var s in suggestions)
        {
            await service.LinkAsync(water.ProductId, s.Item, default);
        }

        var today = await service.CheapestAsync(snapshot, OwnerFilter.Everyone, default);

        var row = Assert.Single(today); // bread isn't linked, so it isn't priced
        Assert.Equal(["Лидл", "Билла"], row.Chains.Select(c => c.Chain));
        var best = row.Best!;
        Assert.True(best.IsPromo);
        Assert.Equal(0.49m, best.Price);
        Assert.Equal(0.3267m, best.PricePerUnit);
        Assert.Equal("Билла 102 СОФИЯ ЛЮЛИН", row.Chains[1].Store);
        Assert.Equal(1, row.Chains[1].Stores); // the other Billa store asks 0.69
        Assert.Equal(0.5267m, row.LastPaid);
        Assert.Equal(0.2m, row.SavingPerUnit);
        Assert.Empty(await service.SuggestAsync(water.ProductId, snapshot, default));
        Assert.Equal(2, (await service.ProductsAsync(OwnerFilter.Everyone, default))[0].Linked.Count);
        source.Dispose();
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class Handler(string publishedDay, byte[] archive) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(request.RequestUri.AbsolutePath.EndsWith(publishedDay + ".zip", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
