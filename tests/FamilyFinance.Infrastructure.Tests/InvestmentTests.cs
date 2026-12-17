using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Investments;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class InvestmentTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Day = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _ibkr = null!;
    private readonly FakePrices _prices = new();

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _ibkr = new Account(Guid.NewGuid(), "IBKR", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _db.Add(_ibkr);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task TwoBuysOfANewSymbol_MakeOnePosition_ValuedAtLivePrice()
    {
        var sxr8 = new NewInstrument("sxr8.de", "iShares Core S&P 500", "EUR", InstrumentType.Etf, "IE00B5BMR087", PriceSource.Yahoo);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, false, Day, 2m, 500m, 1m), default);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, false, Day.AddDays(7), 1m, 530m, 1m), default);
        var instrument = await _db.Instruments.SingleAsync();
        _prices.Set(instrument.Id, 560m, 550m);
        _db.ChangeTracker.Clear(); // read the lots back from the database, as a new screen would

        var portfolio = await Portfolio().GetAsync(withLivePrices: true, default);

        var p = Assert.Single(portfolio.Positions);
        Assert.Equal(("SXR8.DE", "XETRA"), (p.Symbol, instrument.Exchange));
        Assert.Equal((3m, 1532m, 1680m, 148m), (p.Quantity, p.Cost, p.Value, p.Gain));
        Assert.True(p.IsLivePrice);
        Assert.Equal(1.82m, decimal.Round(p.DayChangePercent!.Value, 2));
        Assert.Equal(1680m, Assert.Single(portfolio.Totals).Value);
    }

    [Fact]
    public async Task WithoutAPrice_PositionUsesLastTradePrice_AndSaysWhy()
    {
        var holding = await Investments().RecordTradeAsync(
            new TradeInput(_ibkr.Id, null, new NewInstrument("SMH.MI", "Semis", "EUR", InstrumentType.Etf, null, PriceSource.Yahoo), false, Day, 4m, 50m, 0m), default);
        _prices.Fail("Yahoo: HTTP 429");

        var p = Assert.Single((await Portfolio().GetAsync(true, default)).Positions);

        Assert.Equal((holding, 50m, false, "Yahoo: HTTP 429"), (p.HoldingId, p.Price, p.IsLivePrice, p.PriceProblem));
    }

    [Fact]
    public async Task Sale_And_DeletingTrades()
    {
        var input = new NewInstrument("XSX6.DE", "Stoxx 600", "EUR", InstrumentType.Etf, null, PriceSource.Yahoo);
        var id = await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, input, false, Day, 10m, 100m, 0m), default);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, input, true, Day.AddDays(1), 4m, 120m, 0m), default);
        await Assert.ThrowsAsync<DomainException>(() =>
            Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, input, true, Day.AddDays(2), 7m, 120m, 0m), default));

        var p = Assert.Single((await Portfolio().GetAsync(false, default)).Positions);
        Assert.Equal((6m, 600m, 80m), (p.Quantity, p.Cost, p.Realized));

        var sale = p.Trades.Single(t => t.IsSale).Index;
        await Investments().DeleteTradeAsync(id, sale, default);
        await Investments().DeleteTradeAsync(id, 0, default);
        Assert.Empty(await _db.Holdings.ToListAsync());
    }

    [Fact]
    public async Task LivePriceIsRemembered_AndAccountIsWorthMarketValue()
    {
        var etfAccount = new Account(Guid.NewGuid(), "SXR8", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(1001m));
        _db.Add(etfAccount);
        await _db.SaveChangesAsync();
        await Investments().RecordTradeAsync(
            new TradeInput(etfAccount.Id, null, new NewInstrument("SXR8.DE", "S&P 500", "EUR", InstrumentType.Etf, null, PriceSource.Yahoo), false, Day, 2m, 500m, 1m), default);
        _prices.Set((await _db.Instruments.SingleAsync()).Id, 560m, 550m);

        await Portfolio().GetAsync(withLivePrices: true, default);
        _db.ChangeTracker.Clear();
        _prices.Fail("offline");
        var offline = Assert.Single((await Portfolio().GetAsync(withLivePrices: true, default)).Positions);
        var balance = (await new Queries.EfAccountQueries(_db).GetBalancesAsync(Application.Queries.OwnerFilter.Everyone, default)).Single(b => b.Id == etfAccount.Id);

        Assert.Equal((560m, false), (offline.Price, offline.IsLivePrice));
        Assert.Equal((1001m, 1001m, 1120m, 1120m, 119m), (balance.Balance, balance.HoldingsCost, balance.HoldingsValue, balance.Value, balance.UnrealizedGain));
    }

    [Fact]
    public async Task History_ValuesUnitsHeldEachDay_AndCarriesClosesOverHolidays()
    {
        var sxr8 = new NewInstrument("SXR8.DE", "S&P 500", "EUR", InstrumentType.Etf, null, PriceSource.Yahoo);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, false, At(2), 1m, 100m, 0m), default);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, false, At(4), 1m, 110m, 0m), default);
        var id = (await _db.Instruments.SingleAsync()).Id;
        var history = new FakeHistory(new PriceSeries(id, [(Nov(1), 95m), (Nov(2), 100m), (Nov(3), 105m), (Nov(5), 120m)], null));

        var result = await new PortfolioHistoryService(new HoldingRepository(_db), new InstrumentRepository(_db), new AccountRepository(_db), history, NoIntraday, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency(), TimeProvider.System)
            .GetAsync(HistoryRange.ThreeMonths, default);

        // Nov 1: nothing held yet. Nov 4 (a holiday for the exchange) is not a price day, the buy shows on Nov 5.
        Assert.Equal(
            [new PortfolioDay(Nov(2), 100m, 100m), new PortfolioDay(Nov(3), 105m, 100m), new PortfolioDay(Nov(5), 240m, 210m)],
            result.Days);
        Assert.Empty(result.Missing);
    }

    [Fact]
    public async Task History_IncludesGold_EstimatedFromTheMetalBeforeTheFirstBuyback()
    {
        var bar = new NewInstrument("BAR10G", "Кюлче", "EUR", InstrumentType.PhysicalGold, null, PriceSource.BullionBuyback, "https://igold.bg/bar");
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, bar, false, At(2), 1m, 1100m, 0m), default);
        var instrument = await _db.Instruments.SingleAsync();
        instrument.RecordDailyPrice(Nov(5), 1150m);
        await _db.SaveChangesAsync();
        var history = new SymbolHistory(new()
        {
            ["GC=F"] = [(Nov(2), 4200m), (Nov(3), 4410m), (Nov(5), 4830m)],
            ["EURUSD=X"] = [(Nov(2), 1.05m)],
        });

        var result = await new PortfolioHistoryService(new HoldingRepository(_db), new InstrumentRepository(_db), new AccountRepository(_db), history, NoIntraday, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency(), TimeProvider.System)
            .GetAsync(HistoryRange.ThreeMonths, default);

        // Gold in euro: 4000, 4200, 4600; scaled by 1150 / 4600 = 0.25 before the first real buyback on Nov 5.
        Assert.Equal([1000m, 1050m, 1150m], result.Days.Select(d => d.Value));
        Assert.All(result.Days, d => Assert.Equal(1100m, d.Invested));
        Assert.Equal(Nov(5), result.EstimatedBefore);
    }

    [Fact]
    public async Task History_CountsUnquotedPositionsAtTheirTradePrice_AndNamesOtherCurrencies()
    {
        var fund = new NewInstrument("MYFUND", "Фонд без котировка", "EUR", InstrumentType.Etf, null, PriceSource.None);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, fund, false, At(2), 10m, 10m, 0m), default);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, fund, false, At(5), 10m, 12m, 0m), default);
        var usd = new NewInstrument("AAPL", "Apple", "USD", InstrumentType.Stock, null, PriceSource.Yahoo);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, usd, false, At(2), 1m, 200m, 0m), default);

        var result = await new PortfolioHistoryService(new HoldingRepository(_db), new InstrumentRepository(_db), new AccountRepository(_db), new FakeHistory(), NoIntraday, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency(), TimeProvider.System)
            .GetAsync(HistoryRange.ThreeMonths, default);

        Assert.Equal(new PortfolioDay(Nov(2), 100m, 100m), result.Days[0]);
        Assert.Equal(new PortfolioDay(Nov(5), 240m, 220m), result.Days[1]); // 20 units at the latest trade price
        Assert.Equal(["MYFUND"], result.AtTradePrice);
        Assert.Equal(["AAPL (USD)"], result.OtherCurrency);
    }

    [Fact]
    public async Task ChangingThePriceSource_ConnectsAnInstrument_KeepingItsTrades()
    {
        var fund = new NewInstrument("IWDA", "MSCI World", "EUR", InstrumentType.Etf, null, PriceSource.None);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, fund, false, At(2), 3m, 100m, 0m), default);

        await Investments().ChangePriceSourceAsync("IWDA", new PriceSourceInput(PriceSource.Yahoo, "iwda.as", null), default);

        var instrument = await _db.Instruments.AsNoTracking().SingleAsync();
        Assert.Equal((PriceSource.Yahoo, "IWDA.AS", "EURONEXT AMSTERDAM"), (instrument.Source, instrument.QuoteSymbol, instrument.Exchange));
        Assert.Equal(3m, (await _db.Holdings.AsNoTracking().SingleAsync()).Quantity);
        await Assert.ThrowsAsync<DomainException>(() => Investments().ChangePriceSourceAsync("IWDA.AS", new PriceSourceInput(PriceSource.BullionBuyback, "IWDA.AS", null), default));
    }

    [Fact]
    public async Task YahooSymbolWithoutExchange_ForAEuroPosition_IsRejected_UntilTheExchangeIsAdded()
    {
        var adidas = new NewInstrument("ADS", "Adidas", "EUR", InstrumentType.Stock, null, PriceSource.Yahoo);
        await Assert.ThrowsAsync<DomainException>(() =>
            Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, adidas, false, At(2), 1m, 160m, 0m), default));
        Assert.Empty(await _db.Instruments.AsNoTracking().ToListAsync());

        var unquoted = adidas with { Source = PriceSource.None };
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, unquoted, false, At(2), 1m, 160m, 0m), default);
        await Assert.ThrowsAsync<DomainException>(() =>
            Investments().ChangePriceSourceAsync("ADS", new PriceSourceInput(PriceSource.Yahoo, "ADS", null), default));

        await Investments().ChangePriceSourceAsync("ADS", new PriceSourceInput(PriceSource.Yahoo, "ads.de", null), default);
        Assert.Equal("ADS.DE", (await _db.Instruments.AsNoTracking().SingleAsync()).QuoteSymbol);
    }

    private sealed class SymbolHistory(Dictionary<string, List<(DateOnly, decimal)>> bySymbol) : IPriceHistory
    {
        public Task<IReadOnlyList<PriceSeries>> GetAsync(IReadOnlyList<Instrument> instruments, HistoryRange range, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PriceSeries>>([.. instruments.Where(i => bySymbol.ContainsKey(i.QuoteSymbol)).Select(i => new PriceSeries(i.Id, bySymbol[i.QuoteSymbol], null))]);
    }

    private static DateOnly Nov(int d) => new(2026, 11, d);

    private static DateTimeOffset At(int d) => new(2026, 11, d, 10, 0, 0, TimeSpan.Zero);

    private sealed class FakeHistory(params PriceSeries[] series) : IPriceHistory
    {
        public Task<IReadOnlyList<PriceSeries>> GetAsync(IReadOnlyList<Instrument> instruments, HistoryRange range, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PriceSeries>>(series);
    }

    private static readonly FakeIntraday NoIntraday = new();

    private sealed class FakeIntraday(params IntradaySeries[] series) : IIntradayPrices
    {
        public Task<IReadOnlyList<IntradaySeries>> GetAsync(IReadOnlyList<Instrument> instruments, HistoryRange range, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IntradaySeries>>(series);
    }

    [Fact]
    public async Task TheDay_IsTheLastTradingDay_ComparedWithThePreviousClose_AndAPurchaseIsNotAGain()
    {
        var sxr8 = new NewInstrument("SXR8.DE", "S&P 500", "EUR", InstrumentType.Etf, null, PriceSource.Yahoo);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, false, At(2), 1m, 100m, 1.25m), default);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, false, new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero), 1m, 104m, 0m), default);
        var id = (await _db.Instruments.SingleAsync()).Id;
        DateTimeOffset Nov(int day, int hour) => new(2026, 11, day, hour, 0, 0, TimeSpan.Zero);
        var prices = new FakeIntraday(new IntradaySeries(id, [(Nov(4, 15), 101m), (Nov(4, 16), 102m), (Nov(5, 8), 103m), (Nov(5, 13), 105m), (Nov(5, 16), 106m)], null));

        var day = await new PortfolioHistoryService(new HoldingRepository(_db), new InstrumentRepository(_db), new AccountRepository(_db), new FakeHistory(), prices, TimeZoneInfo.Utc, new FamilyFinance.Application.Currencies.BaseCurrency(), TimeProvider.System)
            .GetAsync(HistoryRange.Day, default);

        // Only Nov 5, against the close of Nov 4 (1 unit × 102). The second unit, bought at 104 at noon, is money put
        // in, not a gain: 2 × 106 − 102 − 104 = 6.
        Assert.Equal([103m, 210m, 212m], day.Days.Select(d => d.Value));
        Assert.All(day.Days, d => Assert.NotNull(d.At));
        Assert.Equal(102m, day.Before!.Value);
        Assert.Equal(6m, day.Change);
        Assert.Equal(6m / (102m + 104m) * 100m, day.ChangePercent);
    }

    [Fact]
    public async Task ThePortfolio_AddsUpTheFeesPaid()
    {
        var sxr8 = new NewInstrument("SXR8.DE", "S&P 500", "EUR", InstrumentType.Etf, null, PriceSource.None);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, false, At(2), 1m, 100m, 1.25m), default);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, false, At(3), 1m, 101m, 1.25m), default);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, sxr8, true, At(4), 1m, 110m, 3m), default);

        var totals = Assert.Single((await Portfolio().GetAsync(withLivePrices: false, default)).Totals);

        Assert.Equal(5.5m, totals.Fees);
    }

    [Fact]
    public async Task Portfolio_ShowsOnlyTheChosenMembersAccounts()
    {
        var wife = Guid.NewGuid();
        var revolut = new Account(Guid.NewGuid(), "Revolut инвестиции", AccountType.Brokerage, Currency.Eur, Ownership.Of(wife), Money.Eur(0m));
        _db.Add(revolut);
        await _db.SaveChangesAsync();
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, new NewInstrument("SXR8.DE", "S&P 500", "EUR", InstrumentType.Etf, null, PriceSource.Yahoo), false, Day, 1m, 500m, 0m), default);
        await Investments().RecordTradeAsync(new TradeInput(revolut.Id, null, new NewInstrument("VUAA.DE", "Vanguard S&P 500", "EUR", InstrumentType.Etf, null, PriceSource.Yahoo), false, Day, 1m, 100m, 0m), default);

        var hers = await Portfolio().GetAsync(withLivePrices: false, default, OwnerFilter.Of(wife));
        var shared = await Portfolio().GetAsync(withLivePrices: false, default, OwnerFilter.Shared);
        var all = await Portfolio().GetAsync(withLivePrices: false, default);

        Assert.Equal(["VUAA.DE"], hers.Positions.Select(p => p.Symbol));
        Assert.Equal(["SXR8.DE"], shared.Positions.Select(p => p.Symbol));
        Assert.Equal(2, all.Positions.Count);
    }

    [Fact]
    public async Task UpdateTrade_CorrectsThePrice_KeepsTheOtherTrades()
    {
        var bar = new NewInstrument("VALCAMBI10G", "Кюлче 10 g", "EUR", InstrumentType.PhysicalGold, null, PriceSource.BullionBuyback, "https://igold.bg/zlatno-kyulche-10-g-valcambi");
        var id = await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, bar, false, Day, 1m, 1100m, 0m), default);

        await Investments().UpdateTradeAsync(id, 0, new TradeChange(Day, 1m, 1110m, 0m, false), default);
        _db.ChangeTracker.Clear();

        var holding = await _db.Holdings.SingleAsync();
        Assert.Equal(1110m, Assert.Single(holding.Lots).UnitPrice);
    }

    [Fact]
    public async Task UpdateTrade_RefusesASaleBiggerThanWhatIsHeld()
    {
        var etf = new NewInstrument("SXR8.DE", "S&P 500", "EUR", InstrumentType.Etf, null, PriceSource.Yahoo);
        var id = await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, etf, false, Day, 2m, 500m, 0m), default);
        await Investments().RecordTradeAsync(new TradeInput(_ibkr.Id, null, etf, true, Day.AddDays(1), 1m, 510m, 0m), default);

        await Assert.ThrowsAsync<DomainException>(() => Investments().UpdateTradeAsync(id, 0, new TradeChange(Day, 0.5m, 500m, 0m, false), default));
    }

    private InvestmentService Investments() =>
        new(new InstrumentRepository(_db), new HoldingRepository(_db), new AccountRepository(_db), _db);

    private PortfolioService Portfolio() =>
        new(new HoldingRepository(_db), new InstrumentRepository(_db), new AccountRepository(_db), _prices, _db, TimeProvider.System);

    private sealed class FakePrices : IMarketPrices
    {
        private readonly Dictionary<Guid, (decimal Price, decimal Close)> _prices = [];
        private string? _failure;

        public void Set(Guid id, decimal price, decimal close) => _prices[id] = (price, close);

        public void Fail(string reason) => _failure = reason;

        public Task<IReadOnlyList<MarketQuote>> GetAsync(IReadOnlyList<Instrument> instruments, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MarketQuote>>(instruments
                .Select(i => _failure is null && _prices.TryGetValue(i.Id, out var p)
                    ? new MarketQuote(i.Id, p.Price, p.Close, "EUR", DateTimeOffset.UtcNow, null)
                    : new MarketQuote(i.Id, null, null, null, null, _failure ?? "unknown"))
                .ToList());
    }
}
