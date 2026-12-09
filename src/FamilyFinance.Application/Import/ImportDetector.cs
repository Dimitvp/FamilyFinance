using System.Text;
using System.Text.Json;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Import.Statements;
using FamilyFinance.Domain.BankFiles;

namespace FamilyFinance.Application.Import;

/// <summary>What a file turned out to be, and so where it goes.</summary>
public enum ImportKind
{
    Unknown,

    /// <summary>Money Manager's Excel export: the whole history, many accounts.</summary>
    MoneyManager,

    /// <summary>A bank statement in a known layout (built in, or set up by the user before).</summary>
    BankStatement,

    /// <summary>A table not seen before: the user says once which column is what.</summary>
    UnknownTable,

    /// <summary>A broker's statement (.csv): IBKR's Activity Statement or Trading 212's history.</summary>
    Broker,

    /// <summary>The receipts file (.json) with products and prices.</summary>
    Receipts,

    /// <summary>The starting data file (.json): members, accounts, balances.</summary>
    Setup,
}

/// <summary>
/// The result of <see cref="ImportDetector"/>. For bank tables it carries the rows already read and, for an unknown
/// one, a first guess of the columns.
/// </summary>
public sealed record DetectedFile(
    ImportKind Kind,
    string What,
    IStatementFormat? Format = null,
    IReadOnlyList<IReadOnlyList<string>>? Table = null,
    ColumnMapping? Guess = null);

/// <summary>
/// One entry point for every import: recognises a file by its content, not by its name or by a button per source.
/// Order: JSON files by their fields, broker statements (IBKR, Trading 212) by their first line, Money Manager by its columns, then the built-in bank
/// formats, then the layouts the user set up; anything else that is a table gets the column-mapping step.
/// </summary>
public sealed class ImportDetector(ITableFileReader tables, IImportProfileRepository profiles, IEnumerable<IStatementFormat> formats, Currencies.BaseCurrency baseCurrency)
{
    public async Task<DetectedFile> DetectAsync(byte[] content, string fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (Json(content) is { } kind)
        {
            return kind;
        }

        if (StartsWith(content, "Statement,Header"))
        {
            return new DetectedFile(ImportKind.Broker, "Interactive Brokers (Activity Statement)");
        }

        if (StartsWith(content, "Action,Time") && Encoding.UTF8.GetString(content, 0, Math.Min(content.Length, 400)).Contains("No. of shares", StringComparison.Ordinal))
        {
            return new DetectedFile(ImportKind.Broker, "Trading 212 (история)");
        }

        IReadOnlyList<IReadOnlyList<string>> table;
        try
        {
            table = tables.Read(content, fileName);
        }
        catch (InvalidDataException)
        {
            return new DetectedFile(ImportKind.Unknown, "непознат файл");
        }

        if (table.Count == 0)
        {
            return new DetectedFile(ImportKind.Unknown, "празен файл");
        }

        if (IsMoneyManager(table[0]))
        {
            return new DetectedFile(ImportKind.MoneyManager, "Money Manager");
        }

        if (formats.FirstOrDefault(f => f.Matches(table)) is { } builtIn)
        {
            return new DetectedFile(ImportKind.BankStatement, builtIn.Name, builtIn, table);
        }

        var saved = (await profiles.ListAsync(cancellationToken).ConfigureAwait(false))
            .Select(p => new MappedStatementFormat(p))
            .FirstOrDefault(f => f.Matches(table));
        return saved is not null
            ? new DetectedFile(ImportKind.BankStatement, saved.Name, saved, table)
            : new DetectedFile(ImportKind.UnknownTable, "нова таблица", Table: table, Guess: ColumnGuess.Guess(table, baseCurrency.Code));
    }

    private static bool IsMoneyManager(IReadOnlyList<string> header) =>
        header.Contains("Income/Expense", StringComparer.OrdinalIgnoreCase) && header.Contains("Subcategory", StringComparer.OrdinalIgnoreCase);

    private static DetectedFile? Json(byte[] content)
    {
        var start = content.AsSpan().TrimStart("﻿"u8).TrimStart(" \t\r\n"u8);
        if (start.IsEmpty || start[0] != (byte)'{')
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(content.AsMemory().TrimStart("﻿"u8.ToArray()));
            var names = document.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.Contains("receipts") && names.Contains("merchants"))
            {
                return new DetectedFile(ImportKind.Receipts, "касови бележки");
            }

            return names.Contains("accounts") || names.Contains("members")
                ? new DetectedFile(ImportKind.Setup, "начални данни")
                : new DetectedFile(ImportKind.Unknown, "непознат JSON");
        }
        catch (JsonException)
        {
            return new DetectedFile(ImportKind.Unknown, "повреден JSON");
        }
    }

    private static bool StartsWith(byte[] content, string text)
    {
        var bytes = content.AsSpan().TrimStart("﻿"u8);
        var prefix = Encoding.ASCII.GetBytes(text);
        return bytes.StartsWith(prefix);
    }
}
