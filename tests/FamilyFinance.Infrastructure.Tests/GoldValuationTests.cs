using FamilyFinance.Application.Assets;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Invented dealer prices for a bar and a silver coin, each read from its own product pages.</summary>
public sealed class GoldValuationTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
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
    }

    private const string TavexBar = "https://tavex.bg/zlato/bar/";
    private const string IgoldBar = "https://igold.bg/bar";
    private const string IgoldCoin = "https://igold.bg/srebarna-moneta";

    internal sealed class FixedPrices(params DealerPrice[] prices) : IBullionPrices
    {
        public List<string> Read { get; } = [];

        public string? DealerOf(string page) => prices.FirstOrDefault(p => p.Page == page)?.Dealer;

        public Task<IReadOnlyList<DealerPrice>> PricesAsync(IEnumerable<string> pages, CancellationToken cancellationToken)
        {
            var distinct = pages.Distinct().ToList();
            Read.AddRange(distinct);
            return Task.FromResult<IReadOnlyList<DealerPrice>>([.. distinct.Select(p => prices.Single(x => x.Page == p))]);
        }
    }

    private sealed class Now : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private GoldValuationService Service(params DealerPrice[] prices) => new(new FixedPrices(prices), new PersonalAssetRepository(_db), _db, new Now());

    [Fact]
    public async Task Refresh_ValuesEachAssetAtTheBestBuybackOfItsOwnPages_AndLeavesTheRest()
    {
        var bar = new PersonalAsset(Guid.NewGuid(), "Кюлче за детето", AssetKind.Gold, Money.Eur(1000m), new DateOnly(2026, 11, 1), Ownership.Shared);
        bar.TrackBuyback(2, [TavexBar, IgoldBar]);
        var silver = new PersonalAsset(Guid.NewGuid(), "Сребърни монети", AssetKind.Gold, Money.Eur(100m), new DateOnly(2026, 11, 1), Ownership.Shared);
        silver.TrackBuyback(5, [IgoldCoin]);
        var byHand = new PersonalAsset(Guid.NewGuid(), "Монети", AssetKind.Gold, Money.Eur(300m), new DateOnly(2026, 1, 1), Ownership.Shared);
        _db.AddRange(bar, silver, byHand);
        await _db.SaveChangesAsync();

        var result = await Service(
            new DealerPrice(TavexBar, "Tavex", 1300m, 1210m, null, null),
            new DealerPrice(IgoldBar, "igold", 1295m, 1225.50m, null, null),
            new DealerPrice(IgoldCoin, "igold", 45m, 40.20m, null, null)).RefreshAsync(default);

        Assert.Equal(2, result.Updated);
        Assert.Equal("igold", result.Assets.Single(a => a.Asset == bar.Name).Best?.Dealer);
        var stored = await _db.PersonalAssets.AsNoTracking().SingleAsync(a => a.Id == bar.Id);
        Assert.Equal((2451m, new DateOnly(2026, 11, 28)), (stored.Value.Amount, stored.ValuedOn));
        Assert.StartsWith("изкупуване igold", stored.Note, StringComparison.Ordinal);
        Assert.Equal(201m, (await _db.PersonalAssets.AsNoTracking().SingleAsync(a => a.Id == silver.Id)).Value.Amount);
        Assert.Equal(300m, (await _db.PersonalAssets.AsNoTracking().SingleAsync(a => a.Id == byHand.Id)).Value.Amount);
    }

    [Fact]
    public async Task Refresh_WithoutPrices_ChangesNothing()
    {
        var bar = new PersonalAsset(Guid.NewGuid(), "Кюлче", AssetKind.Gold, Money.Eur(1000m), new DateOnly(2026, 11, 1), Ownership.Shared);
        bar.TrackBuyback(1, [TavexBar]);
        _db.Add(bar);
        await _db.SaveChangesAsync();

        var result = await Service(new DealerPrice(TavexBar, "Tavex", null, null, null, "няма цени")).RefreshAsync(default);

        Assert.Equal(0, result.Updated);
        Assert.Equal(1000m, (await _db.PersonalAssets.AsNoTracking().SingleAsync()).Value.Amount);
    }

    [Fact]
    public void Tracking_NeedsGold_AndAPage()
    {
        Assert.Throws<DomainException>(() => new PersonalAsset(Guid.NewGuid(), "Кола", AssetKind.Car, Money.Eur(1m), default, Ownership.Shared).TrackBuyback(1, [TavexBar]));
        Assert.Throws<DomainException>(() => new PersonalAsset(Guid.NewGuid(), "Кюлче", AssetKind.Gold, Money.Eur(1m), default, Ownership.Shared).TrackBuyback(1, []));
        Assert.Throws<DomainException>(() => PricePages.Parse("igold.bg/bar"));
        Assert.Equal([IgoldBar, TavexBar], PricePages.Parse($"{IgoldBar}\n{TavexBar}, {IgoldBar}"));
    }
}
