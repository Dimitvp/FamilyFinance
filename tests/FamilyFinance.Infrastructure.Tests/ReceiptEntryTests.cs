using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Receipts typed in by hand: an invented shop, a card and two expenses.</summary>
public sealed class ReceiptEntryTests : IAsyncLifetime
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Noon = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Account _card = null!;
    private Category _food = null!;
    private readonly KeyOnlyAttachments _photos = new();

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _card = new Account(Guid.NewGuid(), "Card", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _food = new Category(Guid.NewGuid(), "Food", CategoryKind.Expense);
        _db.AddRange(_card, _food);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private ReceiptEntryService Service() => new(
        new ReceiptRepository(_db), new ProductRepository(_db), new MerchantRepository(_db), new TransactionRepository(_db), new BaseCurrency(), _photos, _db);

    private EfReceiptQueries Queries() => new(_db, Utc, new PersonalInflationCalculator(), new StorePriceComparer(), new BaseCurrency());

    private async Task<Transaction> ExpenseAsync(DateTimeOffset at, decimal amount, Ownership owner)
    {
        var expense = Transaction.Expense(Guid.NewGuid(), at, Money.Eur(amount), _card.Id, _food.Id, owner, "покупка");
        _db.Add(expense);
        await _db.SaveChangesAsync();
        return expense;
    }

    private static ReceiptInput Input(IReadOnlyList<Guid> payments, string store = "Магазин Ябълка", decimal? total = null, Guid? owner = null) => new(
        store, Noon, total, owner,
        [
            new ReceiptLineInput("Мляко 1 л", 2m, QuantityUnit.Piece, 1.80m),
            new ReceiptLineInput("Домати", 0.75m, QuantityUnit.Kilogram, 3.20m),
        ],
        payments);

    [Fact]
    public async Task Save_New_AddsLinesAsProducts_LinksThePayment_AndTakesItsOwner()
    {
        var member = Guid.NewGuid();
        var payment = await ExpenseAsync(Noon.AddMinutes(5), 6.00m, Ownership.Of(member));

        var id = await Service().SaveAsync(null, Input([payment.Id]), CancellationToken.None);

        var receipt = await _db.Receipts.Include(r => r.Lines).SingleAsync(r => r.Id == id);
        Assert.Equal(6.00m, receipt.Total.Amount); // 2 × 1.80 + 0.75 × 3.20 = 3.60 + 2.40
        Assert.True(receipt.IsBalanced);
        Assert.Equal(Ownership.Of(member), receipt.Owner);
        Assert.Equal(2, receipt.Lines.Count);
        Assert.All(receipt.Lines, l => Assert.NotNull(l.ProductId));
        var milk = await _db.Products.SingleAsync(p => p.Name == "Мляко 1 л");
        Assert.Equal(QuantityUnit.Litre, milk.ComparableUnit);
        var tomatoes = await _db.Products.SingleAsync(p => p.Name == "Домати");
        Assert.Equal(QuantityUnit.Kilogram, tomatoes.ComparableUnit);
        Assert.Equal(id, (await _db.Transactions.SingleAsync(t => t.Id == payment.Id)).ReceiptId);
        Assert.NotNull(receipt.MerchantId);
    }

    [Fact]
    public async Task Get_ReturnsWhatWasTyped()
    {
        var id = await Service().SaveAsync(null, Input([], total: 5.50m), CancellationToken.None);

        var input = await Service().GetAsync(id, CancellationToken.None);

        Assert.Equal("Магазин Ябълка", input.Store);
        Assert.Equal(5.50m, input.Total);
        Assert.Equal(["Мляко 1 л", "Домати"], input.Lines.Select(l => l.Product));
        Assert.Equal(0.75m, input.Lines[1].Quantity);
        Assert.Equal(QuantityUnit.Kilogram, input.Lines[1].Unit);
        Assert.All(input.Lines, l => Assert.Null(l.LineTotal));
    }

    [Fact]
    public async Task Save_Existing_RewritesLines_AndMovesThePayment()
    {
        var first = await ExpenseAsync(Noon, 6.00m, Ownership.Shared);
        var second = await ExpenseAsync(Noon.AddHours(1), 4.00m, Ownership.Shared);
        var service = Service();
        var id = await service.SaveAsync(null, Input([first.Id]), CancellationToken.None);

        var corrected = Input([second.Id]) with
        {
            Lines = [new ReceiptLineInput("Хляб 500 г", 1m, QuantityUnit.Piece, 4.50m, LineTotal: 4.00m)],
        };
        await service.SaveAsync(id, corrected, CancellationToken.None);

        var receipt = await _db.Receipts.Include(r => r.Lines).SingleAsync(r => r.Id == id);
        var line = Assert.Single(receipt.Lines);
        Assert.Equal("Хляб 500 г", line.RawName);
        Assert.Equal(4.00m, line.LineTotal.Amount);
        Assert.Equal(4.00m, receipt.Total.Amount);
        Assert.Equal(1, await _db.Set<ReceiptLine>().CountAsync());
        Assert.Null((await _db.Transactions.SingleAsync(t => t.Id == first.Id)).ReceiptId);
        Assert.Equal(id, (await _db.Transactions.SingleAsync(t => t.Id == second.Id)).ReceiptId);
    }

    [Fact]
    public async Task ChoosingThePaymentOfAReceiptInLei_KeepsItInLei()
    {
        var payment = await ExpenseAsync(Noon, 1.30m, Ownership.Shared);
        var id = await Service().SaveAsync(null, Input([]) with { Currency = "RON" }, CancellationToken.None);

        var opened = await Service().GetAsync(id, CancellationToken.None);
        await Service().SaveAsync(id, opened with { PaymentIds = [payment.Id] }, CancellationToken.None);

        Assert.Equal("RON", opened.Currency);
        await AssertCurrencyAsync(id, Currency.Ron);
    }

    [Fact]
    public async Task Save_WithoutACurrency_KeepsTheReceiptsOwn()
    {
        var id = await Service().SaveAsync(null, Input([]) with { Currency = "RON" }, CancellationToken.None);

        await Service().SaveAsync(id, Input([]), CancellationToken.None);

        await AssertCurrencyAsync(id, Currency.Ron);
    }

    [Fact]
    public async Task AReceiptSavedInEuroByMistake_IsCorrectedToLei_WithTheSameAmounts()
    {
        var id = await Service().SaveAsync(null, Input([]), CancellationToken.None);
        await AssertCurrencyAsync(id, Currency.Eur);

        var opened = await Service().GetAsync(id, CancellationToken.None);
        await Service().SaveAsync(id, opened with { Currency = "RON" }, CancellationToken.None);

        await AssertCurrencyAsync(id, Currency.Ron);
    }

    private async Task AssertCurrencyAsync(Guid receiptId, Currency currency)
    {
        _db.ChangeTracker.Clear();
        var receipt = await _db.Receipts.Include(r => r.Lines).SingleAsync(r => r.Id == receiptId);
        Assert.Equal(new Money(6.00m, currency), receipt.Total);
        Assert.Equal(2, receipt.Lines.Count);
        Assert.All(receipt.Lines, l => Assert.Equal((currency, currency), (l.UnitPrice.Currency, l.LineTotal.Currency)));
    }

    [Fact]
    public async Task Save_UsesTheKnownMerchant_WhenTheStoreNameContainsItsAlias()
    {
        var chain = new Merchant(Guid.NewGuid(), "Верига Круша");
        chain.AddAlias("Круша", MerchantAliasSource.Receipt);
        _db.Add(chain);
        await _db.SaveChangesAsync();

        var id = await Service().SaveAsync(null, Input([], store: "Круша Център"), CancellationToken.None);

        Assert.Equal(chain.Id, (await _db.Receipts.SingleAsync(r => r.Id == id)).MerchantId);
        Assert.Equal(1, await _db.Merchants.CountAsync());
    }

    [Fact]
    public async Task Save_WithoutPayment_IsTheChosenMembers()
    {
        var member = Guid.NewGuid();

        var id = await Service().SaveAsync(null, Input([], owner: member), CancellationToken.None);

        Assert.Equal(Ownership.Of(member), (await _db.Receipts.SingleAsync(r => r.Id == id)).Owner);
    }

    [Theory]
    [InlineData("", 1, 1)]
    [InlineData("Магазин", 0, 1)]
    [InlineData("Магазин", 1, 0)]
    public async Task Save_RejectsAMissingStore_QuantityOrTotal(string store, int quantity, int price)
    {
        var input = new ReceiptInput(store, Noon, null, null, [new ReceiptLineInput("Мляко", quantity, QuantityUnit.Piece, price)], []);

        await Assert.ThrowsAsync<DomainException>(() => Service().SaveAsync(null, input, CancellationToken.None));
    }

    [Fact]
    public async Task Save_KeepsThePhotoItWasReadFrom()
    {
        var id = await Service().SaveAsync(null, Input([]) with { NewPhotos = ["/снимки/бележка.jpg"] }, CancellationToken.None);

        var receipt = await _db.Receipts.SingleAsync(r => r.Id == id);
        Assert.Equal(["key-бележка.jpg"], receipt.Images);
    }

    [Fact]
    public async Task PaymentChoices_AreNearbyExpenses_AndOnePayingAnotherReceipt_SaysWhich()
    {
        var near = await ExpenseAsync(Noon.AddDays(1), 6.00m, Ownership.Shared);
        var far = await ExpenseAsync(Noon.AddDays(9), 6.00m, Ownership.Shared);
        var taken = await ExpenseAsync(Noon, 3.00m, Ownership.Shared);
        await Service().SaveAsync(null, Input([taken.Id]), CancellationToken.None);
        var mine = await ExpenseAsync(Noon.AddHours(2), 6.00m, Ownership.Shared);
        var id = await Service().SaveAsync(null, Input([mine.Id], store: "Друг магазин"), CancellationToken.None);

        var choices = await Queries().PaymentChoicesAsync(new DateOnly(2026, 11, 10), id, 3, CancellationToken.None);

        Assert.Equal([mine.Id, taken.Id, near.Id], choices.Select(c => c.Id));
        Assert.True(choices[0].IsLinked);
        Assert.Null(choices[0].PaysAnother);
        Assert.False(choices[1].IsLinked);
        Assert.Equal(new ReceiptLabel("Магазин Ябълка", Noon, 6.00m, "EUR"), choices[1].PaysAnother);
        Assert.Null(choices[2].PaysAnother);
        Assert.DoesNotContain(choices, c => c.Id == far.Id);
    }

    [Fact]
    public async Task APaymentOfTheSameReceiptEnteredTwice_IsOffered_AndChoosingItMovesIt()
    {
        var paid = await ExpenseAsync(Noon.AddMinutes(50), 6.00m, Ownership.Shared);
        var first = await Service().SaveAsync(null, Input([paid.Id]), CancellationToken.None);
        var twice = await Service().SaveAsync(null, Input([]), CancellationToken.None);

        var choices = await Queries().PaymentChoicesAsync(new DateOnly(2026, 11, 10), twice, 3, CancellationToken.None);
        await Service().SaveAsync(twice, Input([paid.Id]), CancellationToken.None);

        Assert.Equal(paid.Id, Assert.Single(choices).Id);
        Assert.NotNull(choices[0].PaysAnother);
        Assert.Equal([first], (await Queries().UnlinkedAsync(OwnerFilter.Everyone, CancellationToken.None)).Select(r => r.Id));
    }

    [Fact]
    public async Task ReceiptPaidBy_NamesTheReceiptAnExpensePays_OrNullWhenItPaysNone()
    {
        var paid = await ExpenseAsync(Noon, 6.00m, Ownership.Shared);
        var free = await ExpenseAsync(Noon, 4.00m, Ownership.Shared);
        await Service().SaveAsync(null, Input([paid.Id]), CancellationToken.None);

        Assert.Equal(new ReceiptLabel("Магазин Ябълка", Noon, 6.00m, "EUR"), await Queries().ReceiptPaidByAsync(paid.Id, CancellationToken.None));
        Assert.Null(await Queries().ReceiptPaidByAsync(free.Id, CancellationToken.None));
    }

    [Fact]
    public async Task TransactionList_ShowsTheReceipt_AndThePaperclipForOwnPhotosAndTheReceiptsPhoto()
    {
        var withPhoto = await ExpenseAsync(Noon, 6.00m, Ownership.Shared);
        var withoutPhoto = await ExpenseAsync(Noon.AddMinutes(1), 6.00m, Ownership.Shared);
        var ownPhoto = await ExpenseAsync(Noon.AddMinutes(2), 4.00m, Ownership.Shared);
        var nothing = await ExpenseAsync(Noon.AddMinutes(3), 4.00m, Ownership.Shared);
        ownPhoto.Attach("key-own.jpg");
        await _db.SaveChangesAsync();
        await Service().SaveAsync(null, Input([withPhoto.Id]) with { NewPhotos = ["/снимки/бележка.jpg"] }, CancellationToken.None);
        await Service().SaveAsync(null, Input([withoutPhoto.Id]), CancellationToken.None);

        var items = (await new EfTransactionQueries(_db, Utc, new BaseCurrency()).GetMonthAsync(2026, 11, OwnerFilter.Everyone, CancellationToken.None))
            .Items.ToDictionary(i => i.Id);

        Assert.True(items[withPhoto.Id] is { HasReceipt: true, HasAttachments: true });
        Assert.True(items[withoutPhoto.Id] is { HasReceipt: true, HasAttachments: false });
        Assert.True(items[ownPhoto.Id] is { HasReceipt: false, HasAttachments: true });
        Assert.True(items[nothing.Id] is { HasReceipt: false, HasAttachments: false });
    }

    [Fact]
    public async Task Unlinked_ListsReceiptsNoTransactionPays_FromEveryMonth_NewestFirst()
    {
        var service = Service();
        var paid = await ExpenseAsync(Noon, 6.00m, Ownership.Shared);
        var gone = await ExpenseAsync(Noon.AddDays(-1), 6.00m, Ownership.Shared);
        await service.SaveAsync(null, Input([paid.Id]), CancellationToken.None);
        var sameMonth = await service.SaveAsync(null, Input([]) with { IssuedAt = Noon.AddDays(1) }, CancellationToken.None);
        var july = await service.SaveAsync(null, Input([]) with { IssuedAt = Noon.AddMonths(-4) }, CancellationToken.None);
        var orphan = await service.SaveAsync(null, Input([gone.Id]) with { IssuedAt = Noon.AddDays(-1) }, CancellationToken.None);
        _db.Transactions.Remove(gone); // a payment deleted later leaves its receipt behind
        await _db.SaveChangesAsync();

        var unlinked = await Queries().UnlinkedAsync(OwnerFilter.Everyone, CancellationToken.None);

        Assert.Equal([sameMonth, orphan, july], unlinked.Select(r => r.Id));
        Assert.All(unlinked, r => Assert.False(r.IsLinked));
    }

    [Fact]
    public async Task Search_FindsByTheMergedStoreName_ByTheReceiptsOwnText_AndByProduct_FromEveryMonth()
    {
        var service = Service();
        var november = await service.SaveAsync(null, Input([]), CancellationToken.None);
        var july = await service.SaveAsync(null, Input([], store: "Ябълка ЕООД") with { IssuedAt = Noon.AddMonths(-4) }, CancellationToken.None);
        var merchant = new Merchant(Guid.NewGuid(), "Плод и зеленчук");
        _db.Add(merchant);
        (await _db.Receipts.SingleAsync(r => r.Id == july)).AssignMerchant(merchant.Id);
        await _db.SaveChangesAsync();

        async Task<IReadOnlyList<FoundReceipt>> Found(string text) => await Queries().SearchAsync(text, OwnerFilter.Everyone, CancellationToken.None);

        Assert.Equal([november, july], (await Found("ябълка")).Select(f => f.Receipt.Id));
        Assert.Equal(july, Assert.Single(await Found("зеленчук")).Receipt.Id);
        var milk = await Found("мляко");
        Assert.Equal([november, july], milk.Select(f => f.Receipt.Id));
        Assert.All(milk, f => Assert.Equal(["Мляко 1 л"], f.Products));
        Assert.Empty(await Found("бира"));
    }

    [Fact]
    public async Task Suspicious_ListsReceiptsWhosePaymentsDontAddUpOrAreHoursAway_AndLeavesTheLinksAlone()
    {
        var service = Service();
        var right = await service.SaveAsync(null, Input([(await ExpenseAsync(Noon.AddSeconds(30), 6.00m, Ownership.Shared)).Id]), CancellationToken.None);
        var cream = await ExpenseAsync(Noon.AddDays(-2), 21.35m, Ownership.Shared);
        var tooMany = await service.SaveAsync(
            null, Input([(await ExpenseAsync(Noon, 6.00m, Ownership.Shared)).Id, cream.Id], store: "Друг магазин"), CancellationToken.None);
        var split = await ExpenseAsync(Noon, 6.00m, Ownership.Shared);
        _db.Add(split.SplitOff(Guid.NewGuid(), Money.Eur(2m), _food.Id));
        await _db.SaveChangesAsync();
        var splitPaid = await service.SaveAsync(null, Input([split.Id], store: "Трети магазин"), CancellationToken.None);

        var suspicious = await new EfReceiptLinkAudit(_db, Utc).FindSuspiciousAsync(OwnerFilter.Everyone, CancellationToken.None);

        var found = Assert.Single(suspicious);
        Assert.Equal(tooMany, found.Receipt.Id);
        Assert.Equal(
            [new PaymentOnAnotherDay(Noon.AddDays(-2), Noon), new PaymentsDoNotAddUp(2, 27.35m, 6.00m, "EUR")],
            found.Problems);
        Assert.Equal(tooMany, (await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == cream.Id)).ReceiptId);
        Assert.DoesNotContain(suspicious, s => s.Receipt.Id == right || s.Receipt.Id == splitPaid);
    }

    [Fact]
    public async Task AReceiptOnAnEqualPaymentFromAnotherDay_NamesTheFreeOneNearIt_FirstInTheList_AndMovesOnlyWhenAsked()
    {
        var service = Service();
        var fee = await ExpenseAsync(Noon.AddHours(-27), 6.00m, Ownership.Shared); // a bank fee of the same amount the day before
        var receipt = await service.SaveAsync(null, Input([fee.Id]), CancellationToken.None);
        var shop = await ExpenseAsync(Noon.AddMinutes(64), 6.00m, Ownership.Shared); // the real payment, with no receipt
        var older = await service.SaveAsync(
            null, Input([(await ExpenseAsync(Noon.AddDays(-20), 6.00m, Ownership.Shared)).Id]) with { IssuedAt = Noon.AddDays(-19) }, CancellationToken.None);
        var audit = new EfReceiptLinkAudit(_db, Utc);

        var suspicious = await audit.FindSuspiciousAsync(OwnerFilter.Everyone, CancellationToken.None);

        Assert.Equal([receipt, older], suspicious.Select(s => s.Receipt.Id));
        var better = Assert.IsType<BetterPaymentExists>(suspicious[0].Problems[0]);
        Assert.Equal((fee.Id, shop.Id, "Card"), (better.Linked.Id, better.Better.Id, better.Better.Account));
        Assert.DoesNotContain(suspicious[1].Problems, p => p is BetterPaymentExists);
        Assert.Equal(receipt, (await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == fee.Id)).ReceiptId);

        await new ReceiptService(new ReceiptRepository(_db), new ProductRepository(_db), new TransactionRepository(_db), _db)
            .ReplacePaymentAsync(receipt, fee.Id, shop.Id, CancellationToken.None);

        Assert.Null((await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == fee.Id)).ReceiptId);
        Assert.Equal(receipt, (await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == shop.Id)).ReceiptId);
        Assert.Empty(await audit.ProblemsAsync(receipt, CancellationToken.None));
    }

    [Fact]
    public async Task TwoReceiptsOfTheSameAmount_PaidCrosswise_AreSwapped_OnlyWhenAsked()
    {
        var service = Service();
        var paidToday = await ExpenseAsync(Noon.AddHours(5), 6.00m, Ownership.Shared);
        var paidEarlier = await ExpenseAsync(Noon.AddDays(-1).AddHours(-3), 6.00m, Ownership.Shared);
        var today = await service.SaveAsync(null, Input([paidEarlier.Id]), CancellationToken.None);
        var earlier = await service.SaveAsync(null, Input([paidToday.Id], store: "Друг магазин") with { IssuedAt = Noon.AddDays(-1) }, CancellationToken.None);
        var audit = new EfReceiptLinkAudit(_db, Utc);

        var suspicious = await audit.FindSuspiciousAsync(OwnerFilter.Everyone, CancellationToken.None);

        Assert.Equal([today, earlier], suspicious.Select(s => s.Receipt.Id));
        var swap = Assert.IsType<PaymentsSwapped>(Assert.Single(suspicious[0].Problems));
        Assert.Equal((paidEarlier.Id, paidToday.Id, earlier), (swap.Mine.Id, swap.Theirs.Payment.Id, swap.Theirs.ReceiptId));
        Assert.Equal(today, (await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == paidEarlier.Id)).ReceiptId);

        await new ReceiptService(new ReceiptRepository(_db), new ProductRepository(_db), new TransactionRepository(_db), _db)
            .SwapPaymentsAsync(today, paidEarlier.Id, earlier, paidToday.Id, CancellationToken.None);

        Assert.Empty(await audit.FindSuspiciousAsync(OwnerFilter.Everyone, CancellationToken.None));
        Assert.Equal(today, (await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == paidToday.Id)).ReceiptId);
    }

    [Fact]
    public async Task AReceiptMarkedAsRight_LeavesSuspicious_UntilOtherPaymentsAreChosen()
    {
        var service = Service();
        var tickets = await ExpenseAsync(Noon, 12.00m, Ownership.Shared); // paid for friends too, half of it is theirs
        var id = await service.SaveAsync(null, Input([tickets.Id]), CancellationToken.None);
        var audit = new EfReceiptLinkAudit(_db, Utc);
        var receipts = new ReceiptService(new ReceiptRepository(_db), new ProductRepository(_db), new TransactionRepository(_db), _db);

        await receipts.MarkPaymentsCheckedAsync(id, true, CancellationToken.None);

        Assert.Empty(await audit.FindSuspiciousAsync(OwnerFilter.Everyone, CancellationToken.None));
        Assert.NotEmpty(await audit.ProblemsAsync(id, CancellationToken.None));
        Assert.True((await Queries().GetAsync(id, CancellationToken.None))!.PaymentsChecked);

        await service.SaveAsync(id, Input([tickets.Id]), CancellationToken.None);
        Assert.Empty(await audit.FindSuspiciousAsync(OwnerFilter.Everyone, CancellationToken.None));

        var other = await ExpenseAsync(Noon, 7.00m, Ownership.Shared);
        await service.SaveAsync(id, Input([other.Id]), CancellationToken.None);
        Assert.Equal(id, Assert.Single(await audit.FindSuspiciousAsync(OwnerFilter.Everyone, CancellationToken.None)).Receipt.Id);

        await receipts.MarkPaymentsCheckedAsync(id, true, CancellationToken.None);
        await receipts.MarkPaymentsCheckedAsync(id, false, CancellationToken.None);
        Assert.Single(await audit.FindSuspiciousAsync(OwnerFilter.Everyone, CancellationToken.None));
    }

    [Fact]
    public async Task Suggestions_AfterStoresAreMerged_OfferOnlyTheNameInUse()
    {
        await Service().SaveAsync(null, Input([]), CancellationToken.None);
        await Service().SaveAsync(null, Input([], store: "При Мими"), CancellationToken.None);
        var stores = await _db.Merchants.Select(m => m.Id).ToListAsync();

        await new StoreNameService(new MerchantRepository(_db), new ReceiptRepository(_db), _db).UseNameAsync(stores, "Магазин Ябълка", CancellationToken.None);

        Assert.Equal(["Магазин Ябълка"], (await Queries().SuggestionsAsync(CancellationToken.None)).Stores);
    }
}
