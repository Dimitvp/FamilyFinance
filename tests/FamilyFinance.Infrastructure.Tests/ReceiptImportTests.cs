using FamilyFinance.Application.Export;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Invented receipts: two shops, five common products, two months.</summary>
public sealed class ReceiptImportTests : IAsyncLifetime
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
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

    private ReceiptImportService Importer() => new(
        new ReceiptRepository(_db), new ProductRepository(_db), new MerchantRepository(_db), new TransactionRepository(_db),
        new AccountRepository(_db), new MemberRepository(_db), Utc, _db);

    private EfReceiptQueries Queries() => new(_db, Utc, new PersonalInflationCalculator(), new StorePriceComparer(), new FamilyFinance.Application.Currencies.BaseCurrency());

    private static ReceiptData Receipt(string file, string shop, int month, decimal milk, decimal bread, decimal water, DateTime? paidAt = null) => new(
        file, shop.ToLowerInvariant(), shop, new DateOnly(2026, month, 10), "12:00:00", "EUR", (milk + bread + water) * 2, false,
        paidAt is { } at ? [new PaymentData(at, (milk + bread + water) * 2, "Card")] : [],
        [
            new("МЛЯКО 1Л", "Мляко Верея 1 л", "мляко", 1, "бр", milk, milk),
            new("ХЛЯБ", "Хляб Добруджа 500 г", "хляб", 2, "бр", bread / 2, bread),
            new("ВОДА", "Вода Девин 1.5 л", "напитки", 1, "бр", water, water),
            new("ЯЙЦА", "Яйца 10 бр", "яйца", 1, "бр", milk, milk),
            new("СИРЕНЕ", "Сирене 400 г", "млечни", 1, "бр", bread + water, bread + water),
        ]);

    [Fact]
    public async Task Import_LinksPayments_IsIdempotent_AndFeedsPricesStoresAndInflation()
    {
        var card = new Account(Guid.NewGuid(), "Card", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var food = new Category(Guid.NewGuid(), "Food", CategoryKind.Expense);
        _db.AddRange(card, food);
        var paidAt = new DateTime(2026, 5, 10, 12, 30, 15);
        var expense = Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(paidAt, TimeSpan.Zero), Money.Eur(8.00m), card.Id, food.Id, Ownership.Shared, "Lidl");
        _db.Add(expense);
        await _db.SaveChangesAsync();

        var data = new ReceiptsData(
            [new("lidl", "Lidl", "Лидл ЕООД", "131071587", ["Lidl"]), new("shop", "Shop", null, null, ["Shop"])],
            [
                Receipt("a.jpg", "Lidl", 5, 1.00m, 2.00m, 1.00m, paidAt),
                Receipt("b.jpg", "Shop", 5, 1.20m, 2.40m, 1.20m),
                Receipt("c.jpg", "Lidl", 6, 1.10m, 2.20m, 1.10m),
                Receipt("d.jpg", "Shop", 6, 1.32m, 2.64m, 1.32m),
            ]);

        var first = await Importer().ImportAsync(data, default);
        var second = await Importer().ImportAsync(data, default);

        Assert.Equal((4, 0, 1, 5, 2), (first.Added, first.Skipped, first.LinkedPayments, first.NewProducts, first.NewMerchants));
        Assert.Equal((0, 4), (second.Added, second.Skipped));
        _db.ChangeTracker.Clear();
        Assert.NotNull((await _db.Transactions.SingleAsync()).ReceiptId);

        var products = await Queries().ProductsAsync(OwnerFilter.Everyone, default);
        var bread = products.Single(p => p.Name.StartsWith("Хляб", StringComparison.Ordinal));
        Assert.Equal(QuantityUnit.Kilogram, bread.Unit);
        Assert.Equal(2.00m, bread.MinPrice); // 1.00 per 500 g loaf = 2.00 per kg
        Assert.Equal("Lidl", bread.MinMerchant);

        var stores = await Queries().MerchantIndexAsync(OwnerFilter.Everyone, default);
        Assert.Equal("Lidl", stores[0].Merchant);
        Assert.True(stores[0].Index < 100m && stores[1].Index > 100m);
        Assert.Equal(stores[0].ComparedProducts, stores[0].Products.Count);
        Assert.All(stores[0].Products, p => Assert.True(p.DifferencePercent < 0m));
        var breadAtLidl = stores[0].Products.Single(p => p.ProductId == bread.Id);
        Assert.Equal((2.10m, 2.52m, -16.7m), (breadAtLidl.Here, breadAtLidl.Elsewhere, breadAtLidl.DifferencePercent)); // (2.00+2.20)/2 against the other store's (2.40+2.64)/2

        var index = await Queries().PersonalInflationAsync(OwnerFilter.Everyone, default);
        Assert.Equal(2, index.All.Count);
        Assert.Equal(10.00m, index.All[1].MonthOverMonthChangePercent); // every price +10 %
        Assert.Empty(index.WithoutFuel); // no fuel was bought

        var receipts = await Queries().ListAsync(2026, 5, OwnerFilter.Everyone, default);
        Assert.Equal(2, receipts.Count);

        // Статистика → „Продукти“: May's two receipts by the products' groups, largest first.
        var groups = await Queries().GroupSpendingAsync(2026, 5, OwnerFilter.Everyone, default);
        Assert.Equal(("млечни", 6.60m, 2), (groups[0].Group, groups[0].Amount, groups[0].Lines)); // 3,00 at Lidl + 3,60 at Shop
        Assert.Equal(("хляб", 4.40m), (groups[1].Group, groups[1].Amount));
        Assert.Equal(17.60m, groups.Sum(g => g.Amount)); // every line of both receipts, once: 8,00 + 9,60
        var loaf = Assert.Single(groups[1].Products);
        Assert.Equal((4m, 2), (loaf.Quantity, loaf.Purchases)); // two loaves on each receipt
        var detail = await Queries().GetAsync(receipts.Single(r => r.IsLinked).Id, default);
        Assert.Single(detail!.Payments);
        Assert.Equal(5, detail.Lines.Count);
    }

    private static ReceiptData Bought(string shop, DateOnly date, params ReceiptLineData[] lines) =>
        new($"{shop}-{date:MMdd}.jpg", shop, shop, date, "12:00:00", "EUR", lines.Sum(l => l.Total), false, [], [.. lines]);

    [Fact]
    public async Task Inflation_IsAlsoShownWithoutFuel_AndFuelIsPricedPerLitre()
    {
        ReceiptLineData Fuel(decimal price) => new("A95", "Бензин 95", "гориво", 40, "бр", price, 40 * price);
        ReceiptLineData Bread(decimal price) => new("ХЛЯБ", "Хляб", "хляб", 1, "бр", price, price);
        await Importer().ImportAsync(new ReceiptsData([],
            [Bought("OMV", new(2026, 5, 1), Fuel(1.50m), Bread(1.00m)), Bought("OMV", new(2026, 6, 1), Fuel(1.20m), Bread(1.10m))]), default);

        var inflation = await Queries().PersonalInflationAsync(OwnerFilter.Everyone, default);
        var petrol = (await Queries().ProductsAsync(OwnerFilter.Everyone, default)).Single(p => p.Name == "Бензин 95");

        Assert.True(inflation.All[1].MonthOverMonthChangePercent < 0m);
        Assert.Equal(10.00m, inflation.WithoutFuel[1].MonthOverMonthChangePercent);
        Assert.Equal((QuantityUnit.Litre, 1.20m), (petrol.Unit, petrol.LastPrice));
    }

    [Fact]
    public async Task Prices_AreAfterADiscountOnItsOwnLine()
    {
        await Importer().ImportAsync(new ReceiptsData([],
            [Bought("Lidl", new(2026, 5, 1), new("КАФЕ", "Кафе", "кафе", 1, "бр", 10m, 10m), new("ОТСТЪПКА", "Отстъпка", "друго", 1, "бр", -3m, -3m))]), default);

        var coffee = Assert.Single(await Queries().ProductsAsync(OwnerFilter.Everyone, default));

        Assert.Equal((7m, 7m), (coffee.LastPrice, coffee.Spent));
    }

    [Fact]
    public async Task Discounts_AreByStoreAndPeriod_WithTheirProducts()
    {
        ReceiptLineData Coffee(decimal paid) => new("КАФЕ", "Кафе", "кафе", 1, "бр", 10m, paid);
        await Importer().ImportAsync(new ReceiptsData([],
            [
                Bought("Lidl", new(2026, 5, 1), Coffee(8m)),
                Bought("Lidl", new(2026, 5, 31), Coffee(9.50m), new("ХЛЯБ", "Хляб", "хляб", 1, "бр", 2m, 2m), new("ОТСТЪПКА", "Отстъпка", "друго", 1, "бр", -5m, -5m)),
                Bought("Lidl", new(2026, 5, 20), Coffee(10m)),
                Bought("Billa", new(2026, 5, 3), Coffee(9m)),
                Bought("CBA", new(2026, 5, 3), Coffee(10m)),
                Bought("Billa", new(2026, 6, 1), Coffee(1m)),
                Bought("OMV", new(2026, 5, 4), Coffee(5m)) with { Currency = "RON" },
            ]), default);

        var may = await Queries().DiscountsByStoreAsync(ExportPeriod.Months(new(2026, 5, 1)), OwnerFilter.Everyone, default);
        var all = await Queries().DiscountsByStoreAsync(ExportPeriod.All, OwnerFilter.Everyone, default);

        Assert.Equal([("Lidl", 7.50m, 24.50m, 3, 2), ("Billa", 1m, 9m, 1, 1)], may.Select(s => (s.Store, s.Saved, s.Paid, s.Receipts, s.DiscountedReceipts)));
        Assert.Equal([(null, 5m), ("Кафе", 2.50m)], may[0].Products.Select(p => (p.Name, p.Saved)));
        Assert.Equal([new ReceiptDiscount(new(2026, 5, 31), 0.50m), new ReceiptDiscount(new(2026, 5, 1), 2m)], may[0].Products[1].Receipts);
        Assert.Equal([("Billa", 10m), ("Lidl", 7.50m)], all.Select(s => (s.Store, s.Saved)));
    }

    [Fact]
    public async Task OfTwoPurchasesOnOneDay_TheLaterIsTheLast()
    {
        ReceiptData Beer(string shop, string time, decimal price) =>
            Bought(shop, new(2026, 5, 1), new ReceiptLineData("БИРА", "Бира", "бира", 1, "бр", price, price)) with { Time = time };
        await Importer().ImportAsync(new ReceiptsData([], [Beer("CBA", "20:24:00", 1.50m), Beer("Lidl", "20:22:00", 1.26m)]), default);

        var beer = Assert.Single(await Queries().ProductsAsync(OwnerFilter.Everyone, default));

        Assert.Equal((1.50m, "CBA"), (beer.LastPrice, beer.LastMerchant));
    }

    [Fact]
    public async Task ProductBoughtByWeightAndByPiece_ShowsThePricesOfTheUsualUnit()
    {
        ReceiptLineData Cucumbers(string unit, decimal quantity, decimal total) => new("КРАСТАВИЦИ", "Краставици", "зеленчуци", quantity, unit, total / quantity, total);
        await Importer().ImportAsync(new ReceiptsData([],
            [Bought("Lidl", new(2026, 5, 1), Cucumbers("кг", 0.5m, 1.50m)), Bought("Lidl", new(2026, 5, 9), Cucumbers("кг", 1m, 2.80m)),
             Bought("CBA", new(2026, 5, 20), Cucumbers("бр", 2m, 1.20m))]), default);

        var summary = Assert.Single(await Queries().ProductsAsync(OwnerFilter.Everyone, default));
        var history = await Queries().ProductHistoryAsync(summary.Id, OwnerFilter.Everyone, default);

        Assert.Equal((QuantityUnit.Kilogram, 3, 2.80m, 2.80m), (summary.Unit, summary.Purchases, summary.LastPrice, summary.MinPrice));
        Assert.Equal((0.60m, QuantityUnit.Piece), (history!.Points[0].PricePerUnit, history.Points[0].Unit));
        Assert.Equal("Lidl", Assert.Single(history.ByMerchant).Merchant);
    }

    [Fact]
    public async Task AStoreWithFewPurchases_IsListedLast_AsNotEnoughData()
    {
        ReceiptLineData[] Basket(decimal price) => [.. Enumerable.Range(1, 5).Select(i => new ReceiptLineData($"П{i}", $"Продукт {(char)('А' + i)}", "храна", 1, "бр", price, price))];
        await Importer().ImportAsync(new ReceiptsData([],
            [Bought("Lidl", new(2026, 5, 1), Basket(1.10m)), Bought("Lidl", new(2026, 5, 2), Basket(1.10m)), Bought("Billa", new(2026, 5, 3), Basket(1.00m))]), default);

        var stores = await Queries().MerchantIndexAsync(OwnerFilter.Everyone, default);

        Assert.Equal([("Lidl", 110m, 10, true), ("Billa", 90.9m, 5, false)], stores.Select(s => (s.Merchant, s.Index, s.Purchases, s.HasEnoughData)));
    }

    [Fact]
    public async Task RenameProducts_MovesTheLineToAnotherProduct()
    {
        await Importer().ImportAsync(new ReceiptsData([], [Receipt("a.jpg", "Lidl", 5, 1m, 2m, 1m)]), default);
        var receipt = await _db.Receipts.Include(r => r.Lines).SingleAsync();
        var milkLine = receipt.Lines.Single(l => l.RawName == "МЛЯКО 1Л");

        await new ReceiptService(new ReceiptRepository(_db), new ProductRepository(_db), new TransactionRepository(_db), _db)
            .RenameProductsAsync(receipt.Id, new Dictionary<Guid, string> { [milkLine.Id] = "Прясно мляко Верея 3% 1 л" }, default);

        var detail = await Queries().GetAsync(receipt.Id, default);
        Assert.Equal("Прясно мляко Верея 3% 1 л", detail!.Lines.Single(l => l.Id == milkLine.Id).ProductName);
        Assert.Equal(6, await _db.Products.CountAsync());
    }

    private ProductService Products() => new(new ProductRepository(_db), new ReceiptRepository(_db), Queries(), _db);

    private async Task<Guid> ProductIdAsync(string name) => (await _db.Products.SingleAsync(p => p.Name == name)).Id;

    [Fact]
    public async Task SaveProduct_RenamesAndResizes_SoPricesFollow()
    {
        await Importer().ImportAsync(new ReceiptsData([], [Receipt("a.jpg", "Lidl", 5, 1m, 2m, 1m)]), default);
        var eggs = await ProductIdAsync("Яйца 10 бр");

        var id = await Products().SaveAsync(eggs, new ProductChange("Яйца L Мизия 10 бр", "яйца", new ProductSize(QuantityUnit.Piece, 10m)), new Dictionary<Guid, string>(), default);

        Assert.Equal(eggs, id);
        var details = await Products().GetAsync(eggs, default);
        Assert.Equal("Яйца L Мизия 10 бр", details.Name);
        Assert.Equal(new ProductSize(QuantityUnit.Piece, 10m), details.Size);
        Assert.Equal(1.00m, (await Queries().ProductHistoryAsync(eggs, OwnerFilter.Everyone, default))!.Points.Single().PricePerUnit); // a piece price is per package
        var water = await ProductIdAsync("Вода Девин 1.5 л");
        await Products().SaveAsync(water, new ProductChange("Вода Девин 1.5 л", "напитки", new ProductSize(QuantityUnit.Litre, 0.5m)), new Dictionary<Guid, string>(), default);
        Assert.Equal(2.00m, (await Queries().ProductHistoryAsync(water, OwnerFilter.Everyone, default))!.Points.Single().PricePerUnit);
    }

    [Fact]
    public async Task SaveProduct_WithAnExistingName_MergesTheTwo()
    {
        await Importer().ImportAsync(new ReceiptsData([], [Receipt("a.jpg", "Lidl", 5, 1m, 2m, 1m), Receipt("b.jpg", "Billa", 6, 1.2m, 2m, 1m)]), default);
        var milk = await ProductIdAsync("Мляко Верея 1 л");
        var eggs = await ProductIdAsync("Яйца 10 бр");

        var id = await Products().SaveAsync(eggs, new ProductChange("мляко верея 1 л", "мляко", new ProductSize(QuantityUnit.Litre, 1m)), new Dictionary<Guid, string>(), default);

        Assert.Equal(milk, id);
        Assert.False(await _db.Products.AnyAsync(p => p.Id == eggs));
        Assert.Equal(4, (await Products().GetAsync(milk, default)).Purchases.Count);
        Assert.Contains("Яйца 10 бр", (await _db.Products.SingleAsync(p => p.Id == milk)).Aliases);
    }

    [Fact]
    public async Task SaveProduct_SplitsPurchases_AndDropsAnEmptyProduct()
    {
        await Importer().ImportAsync(new ReceiptsData([], [Receipt("a.jpg", "Lidl", 5, 1m, 2m, 1m), Receipt("b.jpg", "Billa", 6, 1.2m, 2m, 1m)]), default);
        var water = await ProductIdAsync("Вода Девин 1.5 л");
        var points = (await Products().GetAsync(water, default)).Purchases;
        var billa = points.Single(p => p.Merchant == "Billa").LineId;

        await Products().SaveAsync(water, new ProductChange("Вода Девин 1.5 л", "напитки", new ProductSize(QuantityUnit.Litre, 1.5m)),
            new Dictionary<Guid, string> { [billa] = "Вода Банкя 1.5 л" }, default);

        Assert.Single((await Products().GetAsync(water, default)).Purchases);
        var bankya = await ProductIdAsync("Вода Банкя 1.5 л");
        Assert.Equal("напитки", (await Products().GetAsync(bankya, default)).Category);

        var lidl = points.Single(p => p.Merchant == "Lidl").LineId;
        var left = await Products().SaveAsync(water, new ProductChange("Вода Девин 1.5 л", "напитки", new ProductSize(QuantityUnit.Litre, 1.5m)),
            new Dictionary<Guid, string> { [lidl] = "Вода Банкя 1.5 л" }, default);

        Assert.Null(left);
        Assert.False(await _db.Products.AnyAsync(p => p.Id == water));
        Assert.Equal(2, (await Products().GetAsync(bankya, default)).Purchases.Count);
    }
}
