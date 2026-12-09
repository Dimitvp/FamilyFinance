using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class CakeServiceTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Guid _thematic = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
        var broker = new Account(Guid.NewGuid(), "IBKR", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var index = new Instrument(Guid.NewGuid(), "SXR8.DE", "S&P 500", Currency.Eur, InstrumentType.Etf);
        var theme = new Instrument(_thematic, "SMH.MI", "Semiconductor", Currency.Eur, InstrumentType.Etf);
        var share = new Instrument(Guid.NewGuid(), "NOKIA.HE", "Nokia", Currency.Eur, InstrumentType.Stock);
        db.AddRange(broker, index, theme, share);
        db.Holdings.AddRange(Held(broker.Id, index.Id, 600m), Held(broker.Id, theme.Id, 100m), Held(broker.Id, share.Id, 100m));
        db.PersonalAssets.Add(new PersonalAsset(Guid.NewGuid(), "Гарсониера", AssetKind.RealEstate, Money.Eur(200m), new DateOnly(2026, 1, 1), Ownership.Shared));
        db.PersonalAssets.Add(new PersonalAsset(Guid.NewGuid(), "Жилище", AssetKind.Home, Money.Eur(9_000m), new DateOnly(2026, 1, 1), Ownership.Shared));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task TheCake_SplitsByLayer_LeavesTheHomeOut_AndFlagsAHeavyCherry()
    {
        await Run(async s => { await s.AimAsync(new CakeTargets(10m, 10m, 60m, 15m, 5m), default); return 0; });
        await Run(async s => { await s.PlaceAsync(_thematic, CakeLayer.Glaze, default); return 0; });

        var cake = await Run(s => s.GetAsync(OwnerFilter.Everyone, default));

        Assert.Equal(1_000m, cake.Total); // the home is not an investment
        Assert.Equal(
            [(CakeLayer.RealEstate, 20m), (CakeLayer.Gold, 0m), (CakeLayer.BroadIndex, 60m), (CakeLayer.Glaze, 10m), (CakeLayer.Cherry, 10m)],
            cake.Slices.Select(s => (s.Layer, s.Percent)));
        Assert.Equal(-5m, cake.Slices.Single(s => s.Layer == CakeLayer.Glaze).Off);
        Assert.Equal(["NOKIA.HE"], cake.HeavyCherries.Select(c => c.Name)); // 10 % in one share, over the 5 % limit
    }

    private static Holding Held(Guid account, Guid instrument, decimal cost)
    {
        var holding = new Holding(Guid.NewGuid(), account, instrument);
        holding.Buy(new DateTimeOffset(2026, 1, 5, 10, 0, 0, TimeSpan.Zero), 1m, cost, Money.Eur(0m));
        return holding;
    }

    private async Task<T> Run<T>(Func<CakeService, Task<T>> work)
    {
        await using var db = Context();
        var portfolio = new PortfolioService(new HoldingRepository(db), new InstrumentRepository(db), new AccountRepository(db), new NoPrices(), db, TimeProvider.System);
        var service = new CakeService(portfolio, new InstrumentRepository(db), new PersonalAssetRepository(db), new HouseholdSettingsRepository(db),
            new CurrencyRateRepository(db), new BaseCurrency(), db);
        return await work(service);
    }

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);

    private sealed class NoPrices : IMarketPrices
    {
        public Task<IReadOnlyList<MarketQuote>> GetAsync(IReadOnlyList<Instrument> instruments, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MarketQuote>>([]);
    }
}
