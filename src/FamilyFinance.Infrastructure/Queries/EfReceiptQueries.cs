using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Export;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

internal sealed class EfReceiptQueries(FinanceDbContext db, TimeZoneInfo timeZone, IPersonalInflationCalculator inflation, IStorePriceComparer stores, Application.Currencies.BaseCurrency baseCurrency)
    : IReceiptQueries, IReceiptExportQueries, IDiscountQueries
{
    /// <summary>A store is listed only when this many of its products were also bought elsewhere.</summary>
    private const int MinComparedProducts = 5;

    /// <summary>With fewer purchases than this, one promotion decides the result, so no percentage is shown.</summary>
    private const int MinComparedPurchases = 10;

    public Task<IReadOnlyList<ReceiptSummary>> ListAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken) =>
        SummariesAsync(filter, r => r.IssuedAt.Year == year && r.IssuedAt.Month == month, cancellationToken);

    public Task<IReadOnlyList<ReceiptSummary>> UnlinkedAsync(OwnerFilter filter, CancellationToken cancellationToken) =>
        SummariesAsync(filter, r => !r.IsLinked, cancellationToken);

    public async Task<IReadOnlyList<FoundReceipt>> SearchAsync(string text, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var search = new ReceiptSearch(text);
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        var linked = await LinkedReceiptsAsync(cancellationToken).ConfigureAwait(false);
        return data.Receipts
            .Select(r => (Receipt: r, Products: search.Match(data.Searchable(r))))
            .Where(x => x.Products is not null)
            .Select(x => new FoundReceipt(data.Summary(x.Receipt, linked), x.Products!))
            .OrderByDescending(f => f.Receipt.IssuedAt)
            .ToList();
    }

    /// <summary>The receipts to keep, newest first.</summary>
    private async Task<IReadOnlyList<ReceiptSummary>> SummariesAsync(OwnerFilter filter, Func<ReceiptSummary, bool> keep, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        var linked = await LinkedReceiptsAsync(cancellationToken).ConfigureAwait(false);
        return data.Receipts
            .Select(r => data.Summary(r, linked))
            .Where(keep)
            .OrderByDescending(r => r.IssuedAt)
            .ToList();
    }

    public async Task<IReadOnlyList<ReceiptForExport>> ReceiptsAsync(ExportPeriod period, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        var linked = await LinkedReceiptsAsync(cancellationToken).ConfigureAwait(false);
        return data.Receipts
            .Select(r => (Receipt: r, Local: TimeZoneInfo.ConvertTime(r.IssuedAt, timeZone)))
            .Where(x => period.Contains(DateOnly.FromDateTime(x.Local.DateTime)))
            .OrderBy(x => x.Local)
            .Select(x => new ReceiptForExport(x.Local, data.MerchantName(x.Receipt), x.Receipt.StoreName, x.Receipt.Total.Amount, x.Receipt.Total.Currency.Code,
                linked.Contains(x.Receipt.Id), data.LinesForExport(x.Receipt)))
            .ToList();
    }

    public async Task<ReceiptDetail?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var receipt = await db.Receipts.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, cancellationToken).ConfigureAwait(false);
        if (receipt is null)
        {
            return null;
        }

        var merchant = receipt.MerchantId is { } m ? await db.Merchants.AsNoTracking().FirstOrDefaultAsync(x => x.Id == m, cancellationToken).ConfigureAwait(false) : null;
        var productIds = receipt.Lines.Select(l => l.ProductId).OfType<Guid>().ToHashSet();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken).ConfigureAwait(false);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken).ConfigureAwait(false);
        var payments = (await db.Transactions.AsNoTracking().Where(t => t.ReceiptId == id).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(t => new ReceiptPaymentView(TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone), accounts.GetValueOrDefault(t.AccountId, "?"), t.Amount.Amount, t.Amount.Currency.Code, t.Note))
            .ToList();

        return new ReceiptDetail(
            receipt.Id,
            TimeZoneInfo.ConvertTime(receipt.IssuedAt, timeZone),
            merchant?.DisplayName ?? receipt.StoreName,
            receipt.StoreName,
            merchant?.LegalName,
            receipt.Total.Amount,
            receipt.Total.Currency.Code,
            receipt.LinesTotal.Amount,
            receipt.Images,
            receipt.Lines.OrderBy(l => l.Position)
                .Select(l => new ReceiptLineView(l.Id, l.Position, l.RawName, l.ProductId, l.ProductId is { } p ? products.GetValueOrDefault(p) : null,
                    l.Quantity, l.Unit, l.UnitPrice.Amount, l.LineTotal.Amount))
                .ToList(),
            payments,
            receipt.PaymentsChecked);
    }

    public async Task<IReadOnlyList<ReceiptPaymentChoice>> PaymentChoicesAsync(DateOnly day, Guid? receiptId, int days, CancellationToken cancellationToken)
    {
        // DateTimeOffset is stored as binary in SQLite, so the date window is applied in memory; the data is small.
        var expenses = (await db.Transactions.AsNoTracking()
            .Where(t => t.Kind == Domain.Transactions.TransactionKind.Expense)
            .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(t => (Transaction: t, Local: TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone)))
            .Select(x => (x.Transaction, x.Local, Distance: Math.Abs(DateOnly.FromDateTime(x.Local.DateTime).DayNumber - day.DayNumber)))
            .Where(x => x.Distance <= days || (receiptId is not null && x.Transaction.ReceiptId == receiptId))
            .ToList();
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken).ConfigureAwait(false);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken).ConfigureAwait(false);
        var others = await LabelsAsync(expenses.Select(x => x.Transaction.ReceiptId).OfType<Guid>().Where(id => id != receiptId), cancellationToken)
            .ConfigureAwait(false);
        return expenses
            .OrderBy(x => x.Distance)
            .ThenByDescending(x => x.Local)
            .Select(x => new ReceiptPaymentChoice(
                x.Transaction.Id,
                x.Local,
                accounts.GetValueOrDefault(x.Transaction.AccountId, "?"),
                x.Transaction.Amount.Amount,
                x.Transaction.Amount.Currency.Code,
                x.Transaction.CategoryId is { } c ? categories.GetValueOrDefault(c, string.Empty) : string.Empty,
                x.Transaction.Note,
                receiptId is not null && x.Transaction.ReceiptId == receiptId,
                x.Transaction.ReceiptId is { } other ? others.GetValueOrDefault(other) : null))
            .ToList();
    }

    public async Task<ReceiptLabel?> ReceiptPaidByAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var receiptId = await db.Transactions.AsNoTracking().Where(t => t.Id == transactionId).Select(t => t.ReceiptId)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return receiptId is { } id ? (await LabelsAsync([id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(id) : null;
    }

    /// <summary>The receipts with these ids that still exist (a key to a missing one counts as none), named as the receipts list names them.</summary>
    private async Task<Dictionary<Guid, ReceiptLabel>> LabelsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.ToHashSet();
        if (wanted.Count == 0)
        {
            return [];
        }

        var receipts = await db.Receipts.AsNoTracking().Where(r => wanted.Contains(r.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var merchantIds = receipts.Select(r => r.MerchantId).OfType<Guid>().ToHashSet();
        var merchants = await db.Merchants.AsNoTracking().Where(m => merchantIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.DisplayName, cancellationToken).ConfigureAwait(false);
        return receipts.ToDictionary(
            r => r.Id,
            r => new ReceiptLabel(
                r.MerchantId is { } m && merchants.TryGetValue(m, out var name) ? name : r.StoreName,
                TimeZoneInfo.ConvertTime(r.IssuedAt, timeZone),
                r.Total.Amount,
                r.Total.Currency.Code));
    }

    public async Task<ReceiptSuggestions> SuggestionsAsync(CancellationToken cancellationToken)
    {
        var merchantNames = await db.Merchants.AsNoTracking().Select(m => m.DisplayName).ToListAsync(cancellationToken).ConfigureAwait(false);
        var storeNames = await db.Receipts.AsNoTracking().Where(r => r.MerchantId == null).Select(r => r.StoreName).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        var productNames = await db.Products.AsNoTracking().Select(p => p.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new ReceiptSuggestions(
            [.. merchantNames.Concat(storeNames).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)],
            [.. productNames.Order(StringComparer.CurrentCultureIgnoreCase)]);
    }

    public async Task<IReadOnlyList<ProductSummary>> ProductsAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        return data.Purchases()
            .GroupBy(p => p.Product)
            .Select(g =>
            {
                var comparable = InMainUnit(g);
                var last = comparable.MaxBy(p => p.At)!;
                var min = comparable.MinBy(p => p.PricePerUnit)!;
                return new ProductSummary(g.Key.Id, g.Key.Name, g.Key.Category, last.Unit, g.Count(), g.Sum(p => p.Total),
                    last.PricePerUnit, last.Date, last.Merchant, min.PricePerUnit, min.Merchant, comparable.Max(p => p.PricePerUnit));
            })
            .OrderByDescending(p => p.Spent)
            .ToList();
    }

    public async Task<ProductHistory?> ProductHistoryAsync(Guid productId, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        if (!data.Products.TryGetValue(productId, out var product))
        {
            return null;
        }

        var points = data.Purchases().Where(p => p.Product.Id == productId).OrderByDescending(p => p.At).ToList();
        var comparable = points.Count == 0 ? [] : InMainUnit(points);
        var byMerchant = comparable
            .GroupBy(p => p.Merchant)
            .Select(g => new MerchantPrice(g.Key, g.Count(), g.Min(p => p.PricePerUnit), decimal.Round(g.Average(p => p.PricePerUnit), 4),
                g.MaxBy(p => p.At)!.PricePerUnit, g.Max(p => p.Date)))
            .OrderBy(m => m.AveragePrice)
            .ToList();
        return new ProductHistory(product.Id, product.Name, comparable.Count == 0 ? product.ComparableUnit : comparable[0].Unit,
            points.Select(p => new PricePoint(p.Date, p.Merchant, p.PricePerUnit, p.Unit, p.Quantity, p.Total, p.ReceiptId, p.Line.Id, p.Line.RawName)).ToList(), byMerchant);
    }

    public async Task<IReadOnlyList<MerchantPriceIndex>> MerchantIndexAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        return stores.Compare(data.Purchases().Select(p => new StorePurchase(p.Merchant, p.Priced, p.Date, p.PricePerUnit, p.Total)))
            .Where(s => s.Products.Count >= MinComparedProducts)
            .Select(s => new MerchantPriceIndex(s.Store, decimal.Round(s.Index, 1), s.Products.Count, s.Purchases, s.Purchases >= MinComparedPurchases)
            {
                Products = [.. s.Products
                    .Select(p => new MerchantProductPrice(p.Product.ProductId, data.Products[p.Product.ProductId].Name, p.Product.Unit,
                        decimal.Round(p.Here, 4), decimal.Round(p.Elsewhere, 4)))
                    .OrderBy(p => p.DifferencePercent)
                    .ThenBy(p => p.Name, StringComparer.CurrentCulture)],
            })
            .OrderByDescending(m => m.HasEnoughData)
            .ThenBy(m => m.Index)
            .ToList();
    }

    public async Task<PersonalInflation> PersonalInflationAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var purchases = (await LoadAsync(filter, cancellationToken).ConfigureAwait(false)).Purchases();
        var withoutFuel = purchases.Where(p => !p.Product.IsFuel).ToList();
        return new PersonalInflation(Index(purchases), withoutFuel.Count == purchases.Count ? [] : Index(withoutFuel));
    }

    private IReadOnlyList<MonthlyIndexPoint> Index(IEnumerable<Purchase> purchases) =>
        inflation.Calculate(purchases.Select(p => new PriceObservation(p.Priced, p.Date, p.PricePerUnit, p.Total)));

    private async Task<HashSet<Guid>> LinkedReceiptsAsync(CancellationToken cancellationToken) =>
        (await db.Transactions.AsNoTracking().Where(t => t.ReceiptId != null).Select(t => t.ReceiptId!.Value).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();

    /// <summary>The group a line counts in: its product's, or "без продукт" for a line never matched to one.</summary>
    internal const string NoProduct = "без продукт";

    public Task<IReadOnlyList<ProductGroupSpending>> GroupSpendingAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken) =>
        GroupSpendingAsync(year, month, 1, filter, cancellationToken);

    public async Task<IReadOnlyList<ProductGroupSpending>> GroupSpendingAsync(int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        var first = new DateOnly(year, month, 1);
        var after = first.AddMonths(months);
        return data.Receipts
            .Where(r => r.Total.Currency == data.BaseCurrency)
            .Where(r => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(r.IssuedAt, timeZone).DateTime) is var day && day >= first && day < after)
            .SelectMany(r => r.Lines)
            .Select(l => (Line: l, Product: l.ProductId is { } id && data.Products.TryGetValue(id, out var p) ? p : null))
            .GroupBy(x => x.Product?.Category.Trim() is { Length: > 0 } g ? g : NoProduct, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProductGroupSpending(
                g.Key,
                g.Sum(x => x.Line.LineTotal.Amount),
                g.Count(),
                [.. g.GroupBy(x => x.Product?.Name ?? x.Line.RawName.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(p => new ProductSpending(p.Key, p.Sum(x => x.Line.Quantity), p.First().Line.Unit, p.Count(), p.Sum(x => x.Line.LineTotal.Amount)))
                    .OrderByDescending(p => p.Amount)]))
            .Where(g => g.Amount > 0m)
            .OrderByDescending(g => g.Amount)
            .ToList();
    }

    public async Task<IReadOnlyList<StoreDiscounts>> DiscountsByStoreAsync(ExportPeriod period, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        return data.Receipts
            .Where(r => r.Total.Currency == data.BaseCurrency)
            .Where(r => period.Contains(data.LocalDate(r)))
            .GroupBy(data.MerchantName, StringComparer.OrdinalIgnoreCase)
            .Select(store => data.StoreDiscounts(store.Key, [.. store]))
            .Where(s => s.Saved > 0m)
            .OrderByDescending(s => s.Saved)
            .ToList();
    }

    private async Task<Snapshot> LoadAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var receipts = (await db.Receipts.AsNoTracking().Include(r => r.Lines).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(r => filter.Matches(r.Owner))
            .ToList();
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, cancellationToken).ConfigureAwait(false);
        var merchants = await db.Merchants.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.DisplayName, cancellationToken).ConfigureAwait(false);
        return new Snapshot(receipts, products, merchants, timeZone, baseCurrency.Value);
    }

    /// <summary>The purchases priced in the unit most of them are in; a price per kg and one per piece can't stand side by side.</summary>
    private static List<Purchase> InMainUnit(IEnumerable<Purchase> purchases) =>
        [.. purchases.GroupBy(p => p.Unit).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(p => p.At)).First()];

    /// <param name="At">Local time: of two purchases on one day, the later one is the last.</param>
    /// <param name="Total">What was paid, after the discounts.</param>
    private sealed record Purchase(
        Product Product, DateTime At, string Merchant, decimal PricePerUnit, QuantityUnit Unit, decimal Quantity, decimal Total, Guid ReceiptId, ReceiptLine Line)
    {
        public DateOnly Date => DateOnly.FromDateTime(At);

        public PricedProduct Priced => new(Product.Id, Unit);
    }

    private sealed record Snapshot(List<Receipt> Receipts, Dictionary<Guid, Product> Products, Dictionary<Guid, string> Merchants, TimeZoneInfo TimeZone, Currency BaseCurrency)
    {
        public string MerchantName(Receipt r) => r.MerchantId is { } id && Merchants.TryGetValue(id, out var name) ? name : r.StoreName;

        public DateOnly LocalDate(Receipt r) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(r.IssuedAt, TimeZone).DateTime);

        /// <summary>The receipt as listed, at its local time.</summary>
        public ReceiptSummary Summary(Receipt r, HashSet<Guid> linked) =>
            new(r.Id, TimeZoneInfo.ConvertTime(r.IssuedAt, TimeZone), MerchantName(r), r.StoreName, r.Total.Amount, r.Total.Currency.Code, r.Lines.Count, linked.Contains(r.Id));

        public SearchableReceipt Searchable(Receipt r) =>
            new(MerchantName(r), r.StoreName, r.Total.Amount, [.. r.Lines.OrderBy(l => l.Position).Select(l => new SearchableLine(l.RawName, ProductOf(l)?.Name))]);

        public StoreDiscounts StoreDiscounts(string store, IReadOnlyList<Receipt> receipts)
        {
            var discounted = receipts.Select(r => (Receipt: r, Discounts: r.Discounts())).Where(x => x.Discounts.Count > 0).ToList();
            var products = discounted
                .SelectMany(x => x.Discounts.Select(d => (x.Receipt, Discount: d)))
                .GroupBy(x => x.Discount.IsForWholeReceipt ? null : ProductOf(x.Discount.Line)?.Name ?? x.Discount.Line.RawName.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(product => new ProductDiscount(product.Key,
                [
                    .. product.GroupBy(x => x.Receipt)
                        .OrderByDescending(r => r.Key.IssuedAt)
                        .Select(r => new ReceiptDiscount(LocalDate(r.Key), r.Sum(x => x.Discount.Amount))),
                ]))
                .OrderByDescending(p => p.Saved)
                .ToList();
            return new StoreDiscounts(store, products.Sum(p => p.Saved), receipts.Sum(r => r.Total.Amount), receipts.Count, discounted.Count, products);
        }

        /// <summary>Every compared line, priced per unit after its discounts.</summary>
        public List<Purchase> Purchases() =>
            Receipts
                .SelectMany(r => ComparedLines(r).Select(l => (Receipt: r, l.Line, l.Paid)))
                .Select(x =>
                {
                    var product = ProductOf(x.Line)!;
                    var at = TimeZoneInfo.ConvertTime(x.Receipt.IssuedAt, TimeZone).DateTime;
                    var price = product.PriceOf(x.Line, x.Paid);
                    return new Purchase(product, at, MerchantName(x.Receipt), price.Amount, price.Unit, x.Line.Quantity, x.Paid, x.Receipt.Id, x.Line);
                })
                .ToList();

        /// <summary>The receipt's lines with their products; the price per unit only where the price comparison uses it.</summary>
        public IReadOnlyList<ReceiptLineForExport> LinesForExport(Receipt receipt)
        {
            var prices = ComparedLines(receipt).ToDictionary(l => l.Line.Id, l => ProductOf(l.Line)!.PriceOf(l.Line, l.Paid));
            return
            [
                .. receipt.Lines.OrderBy(l => l.Position).Select(line => new ReceiptLineForExport(
                    line.RawName, line.Quantity, line.Unit, line.UnitPrice.Amount, line.LineTotal.Amount,
                    ProductOf(line) is { } product
                        ? new ProductForExport(product.Name, product.Category, product.UnitsPerPackage, product.ComparableUnit)
                        : null,
                    prices.TryGetValue(line.Id, out var price) ? price : null)),
            ];
        }

        /// <summary>Prices are compared in the base currency only, for lines with a product that cost something.</summary>
        private IEnumerable<PaidLine> ComparedLines(Receipt receipt) =>
            receipt.Total.Currency == BaseCurrency ? receipt.PaidLines().Where(l => ProductOf(l.Line) is not null) : [];

        private Product? ProductOf(ReceiptLine line) => line.ProductId is { } id ? Products.GetValueOrDefault(id) : null;
    }
}
