using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>An invented supermarket receipt for 12,00 €, booked as food: bread 3,00, beer 4,50 and whisky 4,50.</summary>
public sealed class ReceiptSplitTests : IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 12, 2, 18, 0, 0, TimeSpan.FromHours(2));
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _card = null!;
    private Guid _food;
    private Guid _beer;
    private Guid _alcohol;
    private Product _bread = null!;
    private Product _lager = null!;
    private Product _whisky = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _card = new Account(Guid.NewGuid(), "Карта", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var food = new Category(Guid.NewGuid(), "Храна", CategoryKind.Expense);
        var alcohol = new Category(Guid.NewGuid(), "Алкохол", CategoryKind.Expense);
        var beer = new Category(Guid.NewGuid(), "Бира", CategoryKind.Expense, alcohol.Id);
        _bread = new Product(Guid.NewGuid(), "Хляб", "хляб", QuantityUnit.Piece);
        _lager = new Product(Guid.NewGuid(), "Бира наливна", "напитки", QuantityUnit.Piece);
        _whisky = new Product(Guid.NewGuid(), "Уиски", "напитки", QuantityUnit.Piece);
        _db.AddRange(_card, food, alcohol, beer, _bread, _lager, _whisky);
        await _db.SaveChangesAsync();
        (_food, _beer, _alcohol) = (food.Id, beer.Id, alcohol.Id);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task WithNothingGivenACategory_TheReceiptSplitsNothing()
    {
        var payment = await PaidAsync(12.00m);

        var proposal = await Splits().ProposeAsync(payment.Id, default);

        Assert.False(proposal.SplitsAnything);
        Assert.Equal([(_food, 12.00m)], proposal.Parts.Select(p => (p.CategoryId, p.Amount)));
        Assert.Empty(await Splits().CandidatesAsync(default));
        Assert.False(await Splits().SplitAsync(payment.Id, default));
    }

    [Fact]
    public async Task AGroupCountsInItsCategory_AndAProductCanCountElsewhere()
    {
        var payment = await PaidAsync(12.00m);
        await Budget().SetGroupAsync("напитки", _beer, default);
        await Budget().SetProductAsync(_whisky.Id, _alcohol, default);

        var proposal = await Splits().ProposeAsync(payment.Id, default);

        Assert.Equal([(_food, 3.00m), (_beer, 4.50m), (_alcohol, 4.50m)], proposal.Parts.Select(p => (p.CategoryId, p.Amount)));
        Assert.Equal(["хляб"], proposal.Unassigned);
    }

    [Fact]
    public async Task WhatTheReceiptDoesNotExplain_StaysInThePaymentsCategory()
    {
        var payment = await PaidAsync(12.40m); // 0,40 € more than the lines: a bottle deposit
        await Budget().SetGroupAsync("напитки", _beer, default);

        var parts = (await Splits().ProposeAsync(payment.Id, default)).Parts;

        Assert.Equal([(_food, 3.40m), (_beer, 9.00m)], parts.Select(p => (p.CategoryId, p.Amount)));
    }

    [Fact]
    public async Task Splitting_MakesOrdinaryParts_AndASplitPaymentIsLeftAlone()
    {
        var payment = await PaidAsync(12.00m);
        await Budget().SetGroupAsync("напитки", _beer, default);
        Assert.Equal([payment.Id], await Splits().CandidatesAsync(default));

        Assert.True(await Splits().SplitAsync(payment.Id, default));

        var parts = await _db.Transactions.AsNoTracking().Where(t => t.SplitGroupId == payment.Id).ToListAsync();
        Assert.Equal([(_beer, 9.00m), (_food, 3.00m)], parts.Select(t => (t.CategoryId!.Value, t.Amount.Amount)).OrderByDescending(p => p.Item2));
        Assert.Empty(await Splits().CandidatesAsync(default));
        Assert.False(await Splits().SplitAsync(payment.Id, default));
    }

    [Fact]
    public async Task PaymentsSplitByTheReceipt_AreFound_AndJoinedBackInTheirOwnCategory()
    {
        var byReceipt = await PaidAsync(12.00m);
        var byHand = await PaidAsync(12.00m);
        await Budget().SetGroupAsync("напитки", _beer, default);
        await Splits().SplitAsync(byReceipt.Id, default);
        await new TransactionSplitService(new TransactionRepository(_db), new CategoryRepository(_db), _db)
            .SaveAsync(byHand.Id, [new(_food, 5.00m), new(_beer, 7.00m)], default); // by hand: 7,00 is no sum of lines
        await Budget().SetGroupAsync("напитки", null, default); // the settings changed afterwards: still found

        var found = await Splits().SplitByReceiptAsync(default);

        Assert.Equal([byReceipt.Id], found.Select(f => f.PaymentId));
        Assert.Equal(12.00m, found[0].Total);

        await Splits().JoinAsync(byReceipt.Id, default);

        var joined = await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == byReceipt.Id);
        Assert.Equal((_food, 12.00m, (Guid?)null), (joined.CategoryId!.Value, joined.Amount.Amount, joined.SplitGroupId));
        Assert.Empty(await Splits().SplitByReceiptAsync(default));
        Assert.Equal(2, await _db.Transactions.CountAsync(t => t.SplitGroupId == byHand.Id));
    }

    [Theory]
    [InlineData(47.98, true)]   // one line
    [InlineData(19.03, true)]   // two lines: 18,90 + 0,13
    [InlineData(67.01, true)]   // all
    [InlineData(20.00, false)]
    [InlineData(0, false)]
    public void APart_IsMatchedToLinesOfTheReceipt(decimal amount, bool matches) =>
        Assert.Equal(matches, ReceiptSplitService.IsSumOfLines(amount, [18.90m, 0.13m, 47.98m]));

    [Fact]
    public async Task AGroupSetAgain_KeepsOneSetting_AndEmptyTakesItAway()
    {
        await Budget().SetGroupAsync("напитки", _beer, default);
        await Budget().SetGroupAsync("Напитки", _alcohol, default);
        Assert.Equal(_alcohol, (await Budget().GroupsAsync(default)).Single(g => g.Group == "напитки").BudgetCategoryId);
        Assert.Equal(1, await _db.ProductGroupCategories.CountAsync());

        await Budget().SetGroupAsync("напитки", null, default);

        Assert.Null((await Budget().GroupsAsync(default)).Single(g => g.Group == "напитки").BudgetCategoryId);
        Assert.Equal(0, await _db.ProductGroupCategories.CountAsync());
    }

    [Fact]
    public async Task AReceiptPaidTwice_OrWithoutLines_IsNotSplit()
    {
        await Budget().SetGroupAsync("напитки", _beer, default);
        var first = await PaidAsync(6.00m);
        var second = Transaction.Expense(Guid.NewGuid(), At, Money.Eur(6.00m), _card.Id, _food, Ownership.Shared, null);
        second.AttachReceipt(first.ReceiptId!.Value);
        _db.Add(second);
        var bare = Transaction.Expense(Guid.NewGuid(), At, Money.Eur(5m), _card.Id, _food, Ownership.Shared, null);
        var total = new Receipt(Guid.NewGuid(), "Магазин", At, Money.Eur(5m), Ownership.Shared);
        bare.AttachReceipt(total.Id);
        _db.AddRange(bare, total);
        await _db.SaveChangesAsync();

        Assert.Contains("няколко плащания", (await Splits().ProposeAsync(first.Id, default)).Problem, StringComparison.Ordinal);
        Assert.Contains("обща сума", (await Splits().ProposeAsync(bare.Id, default)).Problem, StringComparison.Ordinal);
    }

    /// <summary>The receipt and a card payment for it, booked as food.</summary>
    private async Task<Transaction> PaidAsync(decimal paid)
    {
        var receipt = new Receipt(Guid.NewGuid(), "Супермаркет", At, Money.Eur(12.00m), Ownership.Shared);
        receipt.AddLine("ХЛЯБ", 1, QuantityUnit.Piece, Money.Eur(3.00m), Money.Eur(3.00m), _bread.Id);
        receipt.AddLine("БИРА", 3, QuantityUnit.Piece, Money.Eur(1.50m), Money.Eur(4.50m), _lager.Id);
        receipt.AddLine("УИСКИ", 1, QuantityUnit.Piece, Money.Eur(4.50m), Money.Eur(4.50m), _whisky.Id);
        var payment = Transaction.Expense(Guid.NewGuid(), At, Money.Eur(paid), _card.Id, _food, Ownership.Shared, "Супермаркет");
        payment.RecordBaseAmount(Money.Eur(paid));
        payment.AttachReceipt(receipt.Id);
        _db.AddRange(receipt, payment);
        await _db.SaveChangesAsync();
        return payment;
    }

    private ProductBudgetService Budget() => new(new ProductRepository(_db), new ProductGroupCategoryRepository(_db), _db);

    private ReceiptSplitService Splits() => new(
        new TransactionRepository(_db), new ReceiptRepository(_db), new ProductRepository(_db), new ProductGroupCategoryRepository(_db),
        new CategoryRepository(_db), new TransactionSplitService(new TransactionRepository(_db), new CategoryRepository(_db), _db));
}
