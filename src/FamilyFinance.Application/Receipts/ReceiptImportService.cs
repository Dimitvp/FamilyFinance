using System.Text.Json;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Receipts;

public sealed record MerchantData(string Key, string Name, string? LegalName, string? Eik, List<string> Aliases);

/// <param name="At">Date and time of the Money Manager entry (local time), used to find the imported transaction.</param>
public sealed record PaymentData(DateTime At, decimal Amount, string Account);

public sealed record ReceiptLineData(string Name, string Product, string Category, decimal Qty, string Unit, decimal UnitPrice, decimal Total);

/// <param name="ItemsOnly">Keep the items and prices only; the payment is not in Money Manager and must not become a transaction.</param>
public sealed record ReceiptData(
    string File,
    string Merchant,
    string Store,
    DateOnly Date,
    string? Time,
    string Currency,
    decimal Total,
    bool ItemsOnly,
    List<PaymentData> Payments,
    List<ReceiptLineData> Lines);

public sealed record ReceiptsData(List<MerchantData> Merchants, List<ReceiptData> Receipts);

public sealed record ReceiptImportResult(int Added, int Skipped, int LinkedPayments, int NewProducts, int NewMerchants);

/// <summary>
/// Imports transcribed receipts ("Касови бележки.json"): merchants, products and receipts with their lines,
/// and attaches each receipt to the Money Manager transactions that paid it. Re-importing skips receipts already imported
/// (matched by the photo file name).
/// </summary>
public sealed class ReceiptImportService(
    IReceiptRepository receipts,
    IProductRepository products,
    IMerchantRepository merchants,
    ITransactionRepository transactions,
    IAccountRepository accounts,
    IMemberRepository members,
    TimeZoneInfo timeZone,
    IUnitOfWork unitOfWork)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static ReceiptsData Parse(Stream json) =>
        JsonSerializer.Deserialize<ReceiptsData>(json, JsonOptions) ?? throw new DomainException("Файлът с бележки е празен.");

    public async Task<ReceiptImportResult> ImportAsync(ReceiptsData data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        var known = await receipts.ImageReferencesAsync(cancellationToken).ConfigureAwait(false);
        var productByName = (await products.ListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var merchantList = (await merchants.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var accountNames = (await accounts.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Id, a => a.Name);
        var expenses = (await transactions.ListExpensesAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var self = (await members.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(m => m.Role == MemberRole.Self);
        var defaultOwner = self is null ? Ownership.Shared : Ownership.Of(self.Id);

        int added = 0, skipped = 0, linked = 0, newProducts = 0, newMerchants = 0;
        var merchantByKey = new Dictionary<string, Merchant>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in data.Merchants)
        {
            var merchant = (m.Eik is null ? null : merchantList.Find(x => x.Eik == m.Eik)) ?? merchantList.FindKnownAs(m.LegalName ?? m.Name);
            if (merchant is null)
            {
                merchant = new Merchant(Guid.NewGuid(), m.Name, m.LegalName, ValidEik(m.Eik));
                merchants.Add(merchant);
                merchantList.Add(merchant);
                newMerchants++;
            }

            foreach (var alias in m.Aliases.Where(a => !string.IsNullOrWhiteSpace(a)))
            {
                merchant.AddAlias(alias, MerchantAliasSource.Receipt);
            }

            merchantByKey[m.Key] = merchant;
        }

        foreach (var r in data.Receipts)
        {
            if (known.Contains(r.File) || r.Total <= 0m)
            {
                skipped++;
                continue;
            }

            var currency = new Currency(r.Currency);
            var paidBy = r.ItemsOnly ? [] : r.Payments.Select(p => FindPayment(p, expenses, accountNames)).OfType<Transaction>().ToList();
            var owner = paidBy.FirstOrDefault()?.Owner ?? defaultOwner;
            var receipt = new Receipt(Guid.NewGuid(), r.Store, IssuedAt(r), new Money(r.Total, currency), owner);
            receipt.AttachImage(r.File);
            if (merchantByKey.TryGetValue(r.Merchant, out var merchant))
            {
                receipt.AssignMerchant(merchant.Id);
            }

            foreach (var line in r.Lines)
            {
                var unit = line.Unit.StartsWith("кг", StringComparison.OrdinalIgnoreCase) ? QuantityUnit.Kilogram : QuantityUnit.Piece;
                if (!productByName.TryGetValue(line.Product, out var product))
                {
                    product = Product.ForLine(Guid.NewGuid(), line.Product, line.Category, unit);
                    products.Add(product);
                    productByName[product.Name] = product;
                    newProducts++;
                }

                product.AddAlias(line.Name);
                var quantity = line.Qty > 0m ? line.Qty : 1m;
                receipt.AddLine(line.Name, quantity, unit, new Money(line.UnitPrice, currency), new Money(line.Total, currency), product.Id);
            }

            receipts.Add(receipt);
            foreach (var transaction in paidBy)
            {
                transaction.AttachReceipt(receipt.Id);
                linked++;
            }

            added++;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new ReceiptImportResult(added, skipped, linked, newProducts, newMerchants);
    }

    private DateTimeOffset IssuedAt(ReceiptData r)
    {
        var time = TimeOnly.TryParse(r.Time, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : new TimeOnly(12, 0);
        var local = r.Date.ToDateTime(time);
        return new DateTimeOffset(local, timeZone.GetUtcOffset(local));
    }

    /// <summary>The imported Money Manager expense with the same time (to the second), amount and account, not yet linked.</summary>
    private Transaction? FindPayment(PaymentData p, List<Transaction> expenses, Dictionary<Guid, string> accountNames) =>
        expenses.FirstOrDefault(t =>
            t.ReceiptId is null
            && Math.Abs((TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone).DateTime - p.At).TotalSeconds) < 2
            && Math.Abs(t.Amount.Amount - p.Amount) < 0.005m
            && string.Equals(accountNames.GetValueOrDefault(t.AccountId), p.Account, StringComparison.OrdinalIgnoreCase));

    private static string? ValidEik(string? eik) =>
        eik is { Length: >= 8 and <= 15 } && eik.All(char.IsAsciiLetterOrDigit) ? eik : null;
}
