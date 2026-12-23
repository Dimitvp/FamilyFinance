using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Export;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

internal sealed class EfReceiptQueries(FinanceDbContext db, TimeZoneInfo timeZone, IPersonalInflationCalculator inflation, Application.Currencies.BaseCurrency baseCurrency)
    : IReceiptQueries, IReceiptExportQueries
{
    /// <summary>A store is ranked only when this many of its products were also bought elsewhere.</summary>
    private const int MinComparedProducts = 5;

    public Task<IReadOnlyList<ReceiptSummary>> ListAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken) =>
        SummariesAsync(filter, (local, _) => local.Year == year && local.Month == month, cancellationToken);

    public Task<IReadOnlyList<ReceiptSummary>> UnlinkedAsync(OwnerFilter filter, CancellationToken cancellationToken) =>
        SummariesAsync(filter, (_, isLinked) => !isLinked, cancellationToken);

    /// <summary>The receipts the filter keeps (by local issue time and whether a transaction pays them), newest first.</summary>
    private async Task<IReadOnlyList<ReceiptSummary>> SummariesAsync(
        OwnerFilter filter, Func<DateTimeOffset, bool, bool> keep, CancellationToken cancellationToken)
    {
        var data = await LoadAsync(filter, cancellationToken).ConfigureAwait(false);
        var linked = await LinkedReceiptsAsync(cancellationToken).ConfigureAwait(false);
        return data.Receipts
            .Select(r => (Receipt: r, Local: TimeZoneInfo.ConvertTime(r.IssuedAt, timeZone), IsLinked: linked.Contains(r.Id)))
            .Where(x => keep(x.Local, x.IsLinked))
            .OrderByDescending(x => x.Local)
            .Select(x => new ReceiptSummary(x.Receipt.Id, x.Local, data.MerchantName(x.Receipt), x.Receipt.StoreName, x.Receipt.Total.Amount,
                x.Receipt.Total.Currency.Code, x.Receipt.Lines.Count, x.IsLinked))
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
                linked.Contains(x.Receipt.Id), [.. x.Receipt.Lines.OrderBy(l => l.Position).Select(l => data.ForExport(x.Receipt, l))]))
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
            .Select(t => new ReceiptPaymentView(TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone), accounts.GetValueOrDefault(t.AccountId, "?"), t.Amount.Amount, t.Note))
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
        var storeNames = await db.Receipts.AsNoTracking().Select(r => r.StoreName).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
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
                var ordered = g.OrderBy(p => p.Date).ToList();
                var last = ordered[^1];
                var min = ordered.MinBy(p => p.PricePerUnit)!;
                return new ProductSummary(g.Key.Id, g.Key.Name, g.Key.Category, g.Key.ComparableUnit, ordered.Count, ordered.Sum(p => p.Total),
                    last.PricePerUnit, last.Date, last.Merchant, min.PricePerUnit, min.Merchant, ordered.Max(p => p.PricePerUnit));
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

        var points = data.Purchases().Where(p => p.Product.Id == productId).OrderByDescending(p => p.Date).ToList();
        var byMerchant = points
            .GroupBy(p => p.Merchant)
            .Select(g => new MerchantPrice(g.Key, g.Count(), g.Min(p => p.PricePerUnit), decimal.Round(g.Average(p => p.PricePerUnit), 4),
                g.MaxBy(p => p.Date)!.PricePerUnit, g.Max(p => p.Date)))
            .OrderBy(m => m.AveragePrice)
            .ToList();
        return new ProductHistory(product.Id, product.Name, product.ComparableUnit,
            points.Select(p => new PricePoint(p.Date, p.Merchant, p.PricePerUnit, p.Quantity, p.Total, p.ReceiptId, p.Line.Id, p.Line.RawName)).ToList(), byMerchant);
    }

    public async Task<IReadOnlyList<MerchantPriceIndex>> MerchantIndexAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var purchases = (await LoadAsync(filter, cancellationToken).ConfigureAwait(false)).Purchases();
        var comparable = purchases.GroupBy(p => p.Product.Id).Where(g => g.Select(p => p.Merchant).Distinct().Count() >= 2).ToList();
        var relatives = comparable.SelectMany(g =>
        {
            var average = g.Average(p => p.PricePerUnit);
            return g.Select(p => (p.Merchant, p.Product.Id, Relative: p.PricePerUnit / average, p.Total));
        });

        return relatives
            .GroupBy(r => r.Merchant)
            .Select(g =>
            {
                var weight = g.Sum(r => Math.Abs(r.Total));
                var index = weight == 0m ? 1m : g.Sum(r => r.Relative * Math.Abs(r.Total)) / weight;
                return new MerchantPriceIndex(g.Key, decimal.Round(index * 100m, 1), g.Select(r => r.Id).Distinct().Count(), g.Sum(r => r.Total))
                {
                    Products = ProductsAt(g.Key, comparable),
                };
            })
            .Where(m => m.ComparedProducts >= MinComparedProducts)
            .OrderBy(m => m.Index)
            .ToList();
    }

    /// <summary>Each compared product's average price in the store against its average everywhere.</summary>
    private static List<MerchantProductPrice> ProductsAt(string merchant, IEnumerable<IGrouping<Guid, Purchase>> comparable) =>
        comparable
            .Where(g => g.Any(p => p.Merchant == merchant))
            .Select(g => new MerchantProductPrice(
                g.Key,
                g.First().Product.Name,
                g.First().Product.ComparableUnit,
                decimal.Round(g.Where(p => p.Merchant == merchant).Average(p => p.PricePerUnit), 4),
                decimal.Round(g.Average(p => p.PricePerUnit), 4)))
            .OrderBy(p => p.DifferencePercent)
            .ThenBy(p => p.Name, StringComparer.CurrentCulture)
            .ToList();

    public async Task<IReadOnlyList<MonthlyIndexPoint>> PersonalInflationAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var purchases = (await LoadAsync(filter, cancellationToken).ConfigureAwait(false)).Purchases();
        return inflation.Calculate(purchases.Select(p => new PriceObservation(p.Product.Id, p.Date, p.PricePerUnit, p.Total)));
    }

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

    private async Task<Snapshot> LoadAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var receipts = (await db.Receipts.AsNoTracking().Include(r => r.Lines).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(r => filter.Matches(r.Owner))
            .ToList();
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, cancellationToken).ConfigureAwait(false);
        var merchants = await db.Merchants.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.DisplayName, cancellationToken).ConfigureAwait(false);
        return new Snapshot(receipts, products, merchants, timeZone, baseCurrency.Value);
    }

    private sealed record Purchase(Product Product, DateOnly Date, string Merchant, decimal PricePerUnit, decimal Quantity, decimal Total, Guid ReceiptId, ReceiptLine Line);

    private sealed record Snapshot(List<Receipt> Receipts, Dictionary<Guid, Product> Products, Dictionary<Guid, string> Merchants, TimeZoneInfo TimeZone, Currency BaseCurrency)
    {
        public string MerchantName(Receipt r) => r.MerchantId is { } id && Merchants.TryGetValue(id, out var name) ? name : r.StoreName;

        /// <summary>Every line in the base currency with a product and a positive amount, priced per comparable unit.</summary>
        public List<Purchase> Purchases() =>
            Receipts
                .SelectMany(r => r.Lines.Select(l => (Receipt: r, Line: l)))
                .Where(x => IsCompared(x.Receipt, x.Line))
                .Select(x =>
                {
                    var product = Products[x.Line.ProductId!.Value];
                    var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(x.Receipt.IssuedAt, TimeZone).DateTime);
                    return new Purchase(product, date, MerchantName(x.Receipt), product.PricePerUnit(x.Line), x.Line.Quantity, x.Line.LineTotal.Amount, x.Receipt.Id, x.Line);
                })
                .ToList();

        /// <summary>The line with its product; the price per unit only where the price comparison uses it.</summary>
        public ReceiptLineForExport ForExport(Receipt receipt, ReceiptLine line)
        {
            var product = ProductOf(line);
            return new ReceiptLineForExport(
                line.RawName, line.Quantity, line.Unit, line.UnitPrice.Amount, line.LineTotal.Amount,
                product is null ? null : new ProductForExport(product.Name, product.Category, product.UnitsPerPackage, product.ComparableUnit),
                IsCompared(receipt, line) ? product!.PricePerUnit(line) : null);
        }

        /// <summary>Prices are compared in the base currency only, for lines with a product and a positive amount.</summary>
        private bool IsCompared(Receipt receipt, ReceiptLine line) =>
            receipt.Total.Currency == BaseCurrency && ProductOf(line) is not null && line.LineTotal.Amount > 0m;

        private Product? ProductOf(ReceiptLine line) => line.ProductId is { } id ? Products.GetValueOrDefault(id) : null;
    }
}
