using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Receipts;

/// <summary>One line as typed: the product, how much (pieces, kg or l) and the price for one.</summary>
/// <param name="LineTotal">What the line cost when it differs from quantity × price (a discount); otherwise null.</param>
/// <param name="Group">The product's group (Категории → „Групи продукти“); blank keeps the product's own, or „друго“ for a new one.</param>
public sealed record ReceiptLineInput(string Product, decimal Quantity, QuantityUnit Unit, decimal UnitPrice, decimal? LineTotal = null, string? Group = null)
{
    public decimal Total => LineTotal ?? decimal.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
}

/// <summary>A receipt typed in by hand.</summary>
/// <param name="Total">The printed total when it differs from the sum of the lines; otherwise null.</param>
/// <param name="OwnerMemberId">Whose purchase it is when no payment is chosen (null = the whole household).</param>
/// <param name="PaymentIds">The expenses that paid it; the receipt takes their owner.</param>
/// <param name="NewPhotos">Local files to keep with the receipt (the photo it was read from).</param>
/// <param name="Currency">The currency printed on the receipt; null keeps a saved receipt's own and is the base currency for a new one.</param>
public sealed record ReceiptInput(
    string Store,
    DateTimeOffset IssuedAt,
    decimal? Total,
    Guid? OwnerMemberId,
    IReadOnlyList<ReceiptLineInput> Lines,
    IReadOnlyList<Guid> PaymentIds,
    IReadOnlyList<string>? NewPhotos = null,
    string? Currency = null)
{
    public decimal LinesTotal => Lines.Sum(l => l.Total);

    public decimal EffectiveTotal => Total ?? LinesTotal;
}

/// <summary>
/// Receipts entered or corrected by hand. Each line is counted as the named product (a new name makes a new
/// product, its package size read from the name), so prices and personal inflation follow straight away.
/// </summary>
public sealed class ReceiptEntryService(
    IReceiptRepository receipts,
    IProductRepository products,
    IMerchantRepository merchants,
    ITransactionRepository transactions,
    BaseCurrency baseCurrency,
    IAttachmentStore attachments,
    IUnitOfWork unitOfWork)
{
    /// <summary>The receipt as the editor shows it: each line under its product's name.</summary>
    public async Task<ReceiptInput> GetAsync(Guid receiptId, CancellationToken cancellationToken)
    {
        var receipt = await receipts.GetAsync(receiptId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Receipt", receiptId);
        var catalog = await ProductCatalog.LoadAsync(products, cancellationToken).ConfigureAwait(false);
        var paidBy = await transactions.PayingReceiptAsync(receiptId, cancellationToken).ConfigureAwait(false);
        var lines = receipt.Lines
            .OrderBy(l => l.Position)
            .Select(l => new ReceiptLineInput(
                l.ProductId is { } id && catalog.Find(id) is { } product ? product.Name : l.RawName,
                l.Quantity,
                l.Unit,
                l.UnitPrice.Amount,
                l.LineTotal.Amount == decimal.Round(l.Quantity * l.UnitPrice.Amount, 2, MidpointRounding.AwayFromZero) ? null : l.LineTotal.Amount,
                l.ProductId is { } pid && catalog.Find(pid) is { } p ? p.Category : null))
            .ToList();
        var total = receipt.Total.Amount == lines.Sum(l => l.Total) ? (decimal?)null : receipt.Total.Amount;
        return new ReceiptInput(receipt.StoreName, receipt.IssuedAt, total, receipt.Owner.MemberId, lines, [.. paidBy.Select(t => t.Id)],
            Currency: receipt.Total.Currency.Code);
    }

    /// <summary>Saves a new receipt (<paramref name="receiptId"/> null) or rewrites an existing one. Returns its id.</summary>
    public async Task<Guid> SaveAsync(Guid? receiptId, ReceiptInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Validate(input);

        var existing = receiptId is { } id
            ? await receipts.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Receipt", id)
            : null;
        var currency = input.Currency is { } code ? new Currency(code) : existing?.Total.Currency ?? baseCurrency.Value;
        var total = new Money(input.EffectiveTotal, currency);
        var store = input.Store.Trim();
        var payments = await PaymentsAsync(input.PaymentIds, cancellationToken).ConfigureAwait(false);
        var owner = payments.FirstOrDefault()?.Owner
            ?? (input.OwnerMemberId is { } member ? Ownership.Of(member) : Ownership.Shared);

        Receipt receipt;
        var isStoreKnown = false;
        if (existing is not null)
        {
            receipt = existing;

            // The same text stays the same store: names merged by the user must not come apart when a receipt is edited.
            isStoreKnown = receipt.MerchantId is not null && string.Equals(receipt.StoreName, store, StringComparison.OrdinalIgnoreCase);
            receipt.CorrectStore(store, receipt.StoreEik, receipt.StoreAddress);
            receipt.CorrectDate(input.IssuedAt);
            receipt.ClearLines();
            receipt.CorrectTotal(total);
            receipt.ChangeOwner(owner);
        }
        else
        {
            receipt = new Receipt(Guid.NewGuid(), store, input.IssuedAt, total, owner);
            receipts.Add(receipt);
        }

        if (!isStoreKnown)
        {
            receipt.AssignMerchant((await MerchantFor(store, cancellationToken).ConfigureAwait(false)).Id);
        }

        var catalog = await ProductCatalog.LoadAsync(products, cancellationToken).ConfigureAwait(false);
        foreach (var line in input.Lines)
        {
            var name = line.Product.Trim();
            var added = receipt.AddLine(name, line.Quantity, line.Unit, new Money(line.UnitPrice, currency), new Money(line.Total, currency));
            catalog.Assign(added, name);

            // The group belongs to the product, so it moves for every receipt the product is on.
            if (line.Group?.Trim() is { Length: > 0 } group && added.ProductId is { } productId && catalog.Find(productId) is { } product
                && !string.Equals(product.Category.Trim(), group, StringComparison.OrdinalIgnoreCase))
            {
                product.ChangeCategory(group);
            }
        }

        foreach (var photo in input.NewPhotos ?? [])
        {
            receipt.AttachImage(await attachments.AddAsync(photo, cancellationToken).ConfigureAwait(false));
        }

        await LinkPaymentsAsync(receipt, payments, cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return receipt.Id;
    }

    private static void Validate(ReceiptInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Store))
        {
            throw new DomainException("Напиши магазина.");
        }

        if (input.Lines.Any(l => string.IsNullOrWhiteSpace(l.Product)))
        {
            throw new DomainException("Всеки ред трябва да има продукт.");
        }

        if (input.Lines.Any(l => l.Quantity <= 0m))
        {
            throw new DomainException("Количеството трябва да е над нула.");
        }

        if (input.Lines.Any(l => l.UnitPrice < 0m))
        {
            throw new DomainException("Цената не може да е отрицателна.");
        }

        if (input.EffectiveTotal <= 0m)
        {
            throw new DomainException("Добави поне един продукт с цена или обща сума.");
        }
    }

    private async Task<List<Domain.Transactions.Transaction>> PaymentsAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var found = new List<Domain.Transactions.Transaction>();
        foreach (var id in ids.Distinct())
        {
            found.Add(await transactions.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Transaction", id));
        }

        return found;
    }

    /// <summary>
    /// The chosen expenses now point to this receipt; ones that no longer pay it are let go. Other payments than before
    /// have not been checked, so a receipt marked as right is checked again.
    /// </summary>
    private async Task LinkPaymentsAsync(Receipt receipt, List<Domain.Transactions.Transaction> payments, CancellationToken cancellationToken)
    {
        var chosen = payments.Select(p => p.Id).ToHashSet();
        var formers = await transactions.PayingReceiptAsync(receipt.Id, cancellationToken).ConfigureAwait(false);
        if (!chosen.SetEquals(formers.Select(f => f.Id)))
        {
            receipt.UnmarkPaymentsChecked();
        }

        foreach (var former in formers)
        {
            if (!chosen.Contains(former.Id))
            {
                former.DetachReceipt();
            }
        }

        foreach (var payment in payments)
        {
            payment.AttachReceipt(receipt.Id);
        }
    }

    /// <summary>The merchant known by this name, or a new one, so prices are compared per store chain.</summary>
    private async Task<Merchant> MerchantFor(string store, CancellationToken cancellationToken)
    {
        var known = (await merchants.ListAsync(cancellationToken).ConfigureAwait(false)).FindKnownAs(store);
        if (known is not null)
        {
            return known;
        }

        var merchant = new Merchant(Guid.NewGuid(), store);
        merchant.AddAlias(store, MerchantAliasSource.Receipt);
        merchants.Add(merchant);
        return merchant;
    }
}
