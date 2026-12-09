using FamilyFinance.Application.Investments;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>A transfer and the purchase it paid for, entered as one in „Транзакции“.</summary>
public sealed class LinkedTradeTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Day = new(2026, 12, 4, 14, 10, 0, TimeSpan.Zero);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Guid _transfer = Guid.NewGuid();
    private FinanceDbContext _db = null!;
    private Account _etf = null!;
    private Instrument _sxr8 = null!;
    private Instrument _xsx6 = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _etf = new Account(Guid.NewGuid(), "SXR8", AccountType.Savings, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _sxr8 = new Instrument(Guid.NewGuid(), "SXR8.DE", "iShares Core S&P 500", Currency.Eur, InstrumentType.Etf);
        _xsx6 = new Instrument(Guid.NewGuid(), "XSX6.DE", "Xtrackers Stoxx Europe 600", Currency.Eur, InstrumentType.Etf);
        _db.AddRange(_etf, _sxr8, _xsx6);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task APurchaseSavedWithItsTransfer_IsFoundByTheTransfer_AndCountsAsAPosition()
    {
        await Service().SaveAsync(_transfer, Buy(_sxr8, 0.2039m, 735.50m), default);
        _db.ChangeTracker.Clear(); // read back from the database, as the editor would

        var trade = await Service().FindAsync(_transfer, default);

        Assert.Equal(new LinkedTrade(_etf.Id, _sxr8.Id, false, 0.2039m, 735.50m, 0m), trade);
        var holding = await _db.Holdings.SingleAsync();
        Assert.Equal(149.97m, holding.CostBasis(Currency.Eur).Amount);
        Assert.Equal(_transfer, Assert.Single(holding.Lots).TransactionId);
    }

    [Fact]
    public async Task ChangingTheTransfer_ReplacesItsTrade_AndAMovedTradeLeavesNoEmptyPosition()
    {
        await Service().SaveAsync(_transfer, Buy(_sxr8, 0.2039m, 735.50m), default);

        await Service().SaveAsync(_transfer, Buy(_sxr8, 0.2m, 750m), default);
        Assert.Equal(0.2m, Assert.Single((await _db.Holdings.SingleAsync()).Lots).Quantity);

        await Service().SaveAsync(_transfer, Buy(_xsx6, 0.8398m, 172.64m), default);
        _db.ChangeTracker.Clear();
        var holding = await _db.Holdings.SingleAsync();
        Assert.Equal((_xsx6.Id, 0.8398m), (holding.InstrumentId, holding.Quantity));
    }

    [Fact]
    public async Task RemovingTheLink_TakesTheTradeAway_ButKeepsTradesEnteredOnTheirOwn()
    {
        await Investments().RecordTradeAsync(new TradeInput(_etf.Id, _sxr8.Id, null, false, Day.AddDays(-30), 2m, 700m, 0m), default);
        await Service().SaveAsync(_transfer, Buy(_sxr8, 0.2039m, 735.50m), default);

        await Service().SaveAsync(_transfer, null, default);

        _db.ChangeTracker.Clear();
        Assert.Equal(2m, (await _db.Holdings.SingleAsync()).Quantity);
        Assert.Null(await Service().FindAsync(_transfer, default));
    }

    [Fact]
    public async Task ASaleCannotTakeMoreThanIsHeld()
    {
        await Assert.ThrowsAsync<DomainException>(() =>
            Service().SaveAsync(_transfer, new LinkedTradeInput(_etf.Id, _sxr8.Id, true, Day, 1m, 700m, 0m), default));
    }

    [Fact]
    public async Task InvestmentAccounts_AreBrokeragesAndAnyAccountWithAPosition_WithWhatTheyHold()
    {
        var ibkr = new Account(Guid.NewGuid(), "IBKR", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var bank = new Account(Guid.NewGuid(), "Банка", AccountType.BankCurrent, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _db.AddRange(ibkr, bank);
        await _db.SaveChangesAsync();
        await Service().SaveAsync(_transfer, Buy(_sxr8, 0.2039m, 735.50m), default);

        var accounts = await Service().InvestmentAccountsAsync(default);

        Assert.Equal([_sxr8.Id], accounts[_etf.Id]);
        Assert.Empty(accounts[ibkr.Id]);
        Assert.False(accounts.ContainsKey(bank.Id));
    }

    [Fact]
    public async Task ATradeEnteredInInvestments_WithItsTransfer_IsFoundByThatTransfer()
    {
        await Investments().RecordTradeAsync(new TradeInput(_etf.Id, _xsx6.Id, null, false, Day, 0.8398m, 172.64m, 0m, _transfer), default);
        _db.ChangeTracker.Clear();

        Assert.Equal(new LinkedTrade(_etf.Id, _xsx6.Id, false, 0.8398m, 172.64m, 0m), await Service().FindAsync(_transfer, default));
    }

    private LinkedTradeInput Buy(Instrument instrument, decimal units, decimal price) => new(_etf.Id, instrument.Id, false, Day, units, price, 0m);

    private LinkedTradeService Service() => new(new HoldingRepository(_db), new InstrumentRepository(_db), new AccountRepository(_db), _db);

    private InvestmentService Investments() => new(new InstrumentRepository(_db), new HoldingRepository(_db), new AccountRepository(_db), _db);
}
