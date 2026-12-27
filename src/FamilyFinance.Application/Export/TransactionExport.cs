using System.Globalization;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Search;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Export;

public enum ExportFormat
{
    Excel,
    Csv,
}

public static class ExportFormatExtensions
{
    /// <summary>The file extension, without a dot.</summary>
    public static string FileExtension(this ExportFormat format) => format switch
    {
        ExportFormat.Excel => "xlsx",
        ExportFormat.Csv => "csv",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };
}

/// <summary>A number that needs more than two decimals (0,356 кг; 1,2345 €/л). A plain decimal is written as money, with two.</summary>
public readonly record struct PreciseNumber(decimal Value);

/// <summary>A plain table: column titles and rows of values (text, numbers, dates).</summary>
public sealed record ExportTable(string Name, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows);

/// <summary>Writes a table in one file format.</summary>
public interface ITableWriter
{
    ExportFormat Format { get; }

    string Extension { get; }

    Task WriteAsync(ExportTable table, Stream destination, CancellationToken cancellationToken);
}

public static class TableWriterExtensions
{
    public static ITableWriter For(this IEnumerable<ITableWriter> writers, ExportFormat format) =>
        writers.FirstOrDefault(w => w.Format == format) ?? throw new InvalidOperationException($"No writer for {format}.");
}

public interface ITransactionExportService
{
    /// <returns>How many transactions were written.</returns>
    Task<int> ExportAsync(TransactionSearch search, ExportFormat format, Stream destination, CancellationToken cancellationToken);
}

/// <summary>
/// Transactions to a file anyone can open (LibreOffice, Google Sheets, Excel): those of a period or a search, with
/// every row, not only the first 500 shown.
/// </summary>
public sealed class TransactionExportService(ITransactionQueries queries, IEnumerable<ITableWriter> writers) : ITransactionExportService
{
    public static readonly IReadOnlyList<string> Columns =
        ["Дата", "Час", "Вид", "Категория", "Описание", "Сума", "Валута", "Сума в основна валута", "Сметка", "Към сметка", "Бележка"];

    public async Task<int> ExportAsync(TransactionSearch search, ExportFormat format, Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var result = await queries.SearchAsync(search with { AllRows = true }, cancellationToken).ConfigureAwait(false);
        var rows = result.Items.OrderBy(i => i.OccurredAt).Select(Row).ToList();
        await writers.For(format).WriteAsync(new ExportTable("Транзакции", Columns, rows), destination, cancellationToken).ConfigureAwait(false);
        return rows.Count;
    }

    public static IReadOnlyList<object?> Row(TransactionListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var local = item.OccurredAt.ToLocalTime();
        var sign = item.Kind is TransactionKind.Expense or TransactionKind.Transfer ? -1m : 1m;
        return
        [
            DateOnly.FromDateTime(local.DateTime),
            local.ToString("HH:mm", CultureInfo.InvariantCulture),
            KindName(item.Kind),
            item.ParentCategory ?? (item.Kind == TransactionKind.Transfer ? null : item.Title),
            item.ParentCategory is null && item.Kind != TransactionKind.Transfer ? null : item.Title,
            sign * item.Amount,
            item.Currency,
            sign * item.AmountInBase,
            item.AccountName,
            item.TargetAccountName,
            item.Note,
        ];
    }

    public static string KindName(TransactionKind kind) => kind switch
    {
        TransactionKind.Expense => "Разход",
        TransactionKind.Income => "Приход",
        TransactionKind.Transfer => "Трансфер",
        TransactionKind.Refund => "Връщане",
        TransactionKind.BalanceAdjustment => "Корекция",
        _ => kind.ToString(),
    };
}
