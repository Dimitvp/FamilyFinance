using FamilyFinance.Application.Investments;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class BrokerImportTests : IAsyncLifetime
{
    private const string Statement = """
        Trades,Header,DataDiscriminator,Asset Category,Currency,Symbol,Date/Time,Quantity,T. Price,C. Price,Proceeds,Comm/Fee,Basis,Realized P/L,MTM P/L,Code
        Trades,Data,Order,Stocks,EUR,SXR8,"2026-05-14, 04:42:36",0.5,600,601,-300,-1.25,301.25,0,0.5,FP;O
        Trades,Data,Order,Stocks,EUR,SXR8,"2026-06-11, 06:29:28",0.25,620.5,621,-155.13,-1.25,156.38,0,0.12,FP;O
        Trades,Data,Order,Stocks,EUR,DEFS,"2026-07-06, 06:42:07",40,6.1,6.2,-244,-1.25,245.25,0,4,O
        Trades,Data,Order,Stocks,EUR,DEFS,"2026-08-01, 10:00:00",-10,6.5,6.5,65,-1.25,-61.31,2.44,0,C
        Trades,Data,Order,Stocks,EUR,ZZZ,"2026-08-01, 10:00:00",1,10,10,-10,0,10,0,0,O
        Financial Instrument Information,Header,Asset Category,Symbol,Description,Conid,Security ID,Listing Exch,Multiplier,Type,Code
        Financial Instrument Information,Data,Stocks,DEFS,AMUNDI STOXX EUROPE DEFENSE,123,LU3038520774,SBF,1,ETF,
        Financial Instrument Information,Data,Stocks,SXR8,ISHARES CORE S&P 500,456,IE00B5BMR087,IBIS2,1,ETF,
        """;

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _ibkr = null!;
    private Account _sxr8 = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _ibkr = new Account(Guid.NewGuid(), "Interactive brokers IBRK", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _sxr8 = new Account(Guid.NewGuid(), "SXR8 ", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _db.AddRange(_ibkr, _sxr8);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Preview_SuggestsYahooSymbol_AndTheAccountNamedLikeTheTicker()
    {
        var rows = await Service().PreviewAsync(Parse(), default);

        var sxr8 = rows.Single(r => r.Symbol == "SXR8");
        var defs = rows.Single(r => r.Symbol == "DEFS");
        Assert.Equal(("SXR8.DE", _sxr8.Id, 2, 0.75m), (sxr8.QuoteSymbol, sxr8.AccountId!.Value, sxr8.NewTrades, sxr8.Quantity));
        Assert.Equal(("DEFS.PA", _ibkr.Id, "LU3038520774", 30m), (defs.QuoteSymbol, defs.AccountId!.Value, defs.Isin, defs.Quantity));
        Assert.Equal(string.Empty, rows.Single(r => r.Symbol == "ZZZ").QuoteSymbol);
    }

    [Fact]
    public async Task Import_AddsTradesOnce_AndHandlesSales()
    {
        BrokerImportChoice[] choices = [new("SXR8", "SXR8.DE", _sxr8.Id), new("DEFS", "DEFS.PA", _ibkr.Id)];

        var first = await Service().ImportAsync(Parse(), choices, default);
        _db.ChangeTracker.Clear();
        var second = await Service().ImportAsync(Parse(), choices, default);

        Assert.Equal((4, 0), (first.Added, first.AlreadyThere));
        Assert.Equal((0, 4), (second.Added, second.AlreadyThere));
        var holdings = await _db.Holdings.AsNoTracking().ToListAsync();
        Assert.Equal([0.75m, 30m], holdings.Select(h => h.Quantity).Order());
        Assert.Equal(0, (await Service().PreviewAsync(Parse(), default)).Where(r => r.Symbol != "ZZZ").Sum(r => r.NewTrades));
    }

    [Fact]
    public async Task Import_WithoutQuoteSymbol_AsksForIt()
    {
        await Assert.ThrowsAsync<DomainException>(() => Service().ImportAsync(Parse(), [new("ZZZ", "", _ibkr.Id)], default));
    }

    [Fact]
    public async Task TheSameFundInAnotherCurrency_GetsItsOwnPosition()
    {
        await Service().ImportAsync(Parse(), [new("SXR8", "SXR8.DE", _sxr8.Id)], default);
        _db.ChangeTracker.Clear();
        const string history = """
            Action,Time,ISIN,Ticker,Name,No. of shares,Price / share,Currency (Price / share)
            Market buy,2026-09-01 15:00:00,IE00B5BMR087,CSPX,iShares Core S&P 500,1,650.00,USD
            """;
        var t212 = Trading212StatementParser.Parse(new StringReader(history));

        var row = Assert.Single(await Service().PreviewAsync(t212, default));
        Assert.False(row.InstrumentExists); // not SXR8.DE: that one is in EUR
        await Service().ImportAsync(t212, [new("CSPX", "CSPX.L", _ibkr.Id)], default);

        var instruments = await _db.Instruments.AsNoTracking().ToListAsync();
        Assert.Equal(["EUR", "USD"], instruments.Select(i => i.Currency.Code).Order());
    }

    private static BrokerStatement Parse() =>
        IbkrStatementParser.Parse(new StringReader(Statement), TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));

    private BrokerImportService Service() =>
        new(new InstrumentRepository(_db), new HoldingRepository(_db), new AccountRepository(_db), _db);
}
