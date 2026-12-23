using System.Globalization;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Export;

/// <summary>Whole days, both ends included; a null end means no limit there.</summary>
public sealed record ExportPeriod(DateOnly? From, DateOnly? To)
{
    public static ExportPeriod All { get; } = new(null, null);

    public bool Contains(DateOnly day) => (From is null || day >= From) && (To is null || day <= To);
}

/// <summary>A receipt with its lines as they go to the file.</summary>
/// <param name="IssuedAt">Local time.</param>
/// <param name="IsLinked">A transaction pays it.</param>
public sealed record ReceiptForExport(
    DateTimeOffset IssuedAt, string Merchant, string Store, decimal Total, string Currency, bool IsLinked, IReadOnlyList<ReceiptLineForExport> Lines);

/// <param name="Product">The matched product, or null for a line without one.</param>
/// <param name="ComparedPrice">The price per comparable unit used by „Цени“, or null when „Цени“ does not count the line.</param>
public sealed record ReceiptLineForExport(
    string RawName, decimal Quantity, QuantityUnit Unit, decimal UnitPrice, decimal Total, ProductForExport? Product, ComparablePrice? ComparedPrice);

/// <param name="PackageSize">Comparable units in one package (0.5 for a half-litre bottle).</param>
public sealed record ProductForExport(string Name, string Group, decimal PackageSize, QuantityUnit ComparableUnit);

public interface IReceiptExportQueries
{
    /// <summary>The receipts issued in the period, oldest first.</summary>
    Task<IReadOnlyList<ReceiptForExport>> ReceiptsAsync(ExportPeriod period, OwnerFilter filter, CancellationToken cancellationToken);
}

public interface IReceiptExportService
{
    /// <returns>How many receipts were written.</returns>
    Task<int> ExportAsync(ExportPeriod period, OwnerFilter filter, ExportFormat format, Stream destination, CancellationToken cancellationToken);
}

/// <summary>
/// Receipts to a file: one row per product, with what its receipt says repeated on each row, so the file can be
/// filtered and summed by product. A receipt without products still gets one row.
/// </summary>
public sealed class ReceiptExportService(IReceiptExportQueries queries, IEnumerable<ITableWriter> writers) : IReceiptExportService
{
    public static readonly IReadOnlyList<string> Columns =
    [
        "Бележка №", "Дата", "Час", "Магазин", "Обект", "Продукт", "Име от бележката", "Група", "Количество", "Мярка", "Единична цена", "Сума",
        "Цена за сравнение", "Сравнява се за", "В опаковка", "Валута", "Общо на бележката", "Има плащане",
    ];

    public async Task<int> ExportAsync(
        ExportPeriod period, OwnerFilter filter, ExportFormat format, Stream destination, CancellationToken cancellationToken)
    {
        var receipts = await queries.ReceiptsAsync(period, filter, cancellationToken).ConfigureAwait(false);
        var rows = receipts.SelectMany((receipt, index) => Rows(index + 1, receipt)).ToList();
        await writers.For(format).WriteAsync(new ExportTable("Бележки", Columns, rows), destination, cancellationToken).ConfigureAwait(false);
        return receipts.Count;
    }

    /// <param name="number">The receipt's number in the file; tells apart two receipts of the same shop and minute.</param>
    public static IEnumerable<IReadOnlyList<object?>> Rows(int number, ReceiptForExport receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return receipt.Lines.Count == 0 ? [Row(number, receipt, null)] : receipt.Lines.Select(line => Row(number, receipt, line));
    }

    private static IReadOnlyList<object?> Row(int number, ReceiptForExport receipt, ReceiptLineForExport? line) =>
    [
        number,
        DateOnly.FromDateTime(receipt.IssuedAt.DateTime),
        receipt.IssuedAt.ToString("HH:mm", CultureInfo.InvariantCulture),
        receipt.Merchant,
        receipt.Store,
        line?.Product?.Name,
        line?.RawName,
        line?.Product?.Group,
        Precise(line?.Quantity),
        line is null ? null : UnitName(line.Unit),
        Precise(line?.UnitPrice),
        line?.Total,
        Precise(line?.ComparedPrice?.Amount),
        (line?.ComparedPrice?.Unit ?? line?.Product?.ComparableUnit) is { } unit ? UnitName(unit) : null,
        Precise(line?.Product?.PackageSize),
        receipt.Currency,
        receipt.Total,
        receipt.IsLinked ? "да" : "не",
    ];

    private static PreciseNumber? Precise(decimal? value) => value is { } number ? new PreciseNumber(number) : null;

    private static string UnitName(QuantityUnit unit) => unit switch
    {
        QuantityUnit.Kilogram => "кг",
        QuantityUnit.Litre => "л",
        _ => "бр.",
    };
}
