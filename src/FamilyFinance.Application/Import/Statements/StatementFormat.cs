namespace FamilyFinance.Application.Import.Statements;

/// <summary>
/// One movement of a bank statement, in the currency of the statement's account. <see cref="Product"/> names that
/// account in the file ("Personal Account (EUR)", "ДСК (BGN)"); <see cref="Category"/> is the bank's own label, if any.
/// </summary>
public sealed record StatementRow(string Product, string Currency, int Line, DateOnly Date, string Description, string Category, decimal Amount, decimal Fees);

/// <summary>
/// A bank's statement layout (Strategy). Each source is one small class that turns the file's rows into
/// <see cref="StatementRow"/>s; finding what is already entered, suggesting categories and importing are shared.
/// </summary>
public interface IStatementFormat
{
    /// <summary>Shown to the user: "Revolut", "ДСК".</summary>
    string Name { get; }

    /// <summary>Prefix of the external reference of imported rows; rows with it are recognised on the next import.</summary>
    string ReferencePrefix { get; }

    bool Matches(IReadOnlyList<IReadOnlyList<string>> table);

    IReadOnlyList<StatementRow> Read(IReadOnlyList<IReadOnlyList<string>> table);
}

/// <summary>Revolut's consolidated statement in Excel.</summary>
public sealed class RevolutStatementFormat : IStatementFormat
{
    public string Name => "Revolut";

    public string ReferencePrefix => StatementImportService.RevolutPrefix;

    public bool Matches(IReadOnlyList<IReadOnlyList<string>> table) => RevolutStatement.Matches(table);

    public IReadOnlyList<StatementRow> Read(IReadOnlyList<IReadOnlyList<string>> table) => RevolutStatement.Parse(table);
}

/// <summary>Reads the rows of a spreadsheet as text, so the statement parser doesn't depend on the Excel library.</summary>
public interface ISpreadsheetReader
{
    IReadOnlyList<IReadOnlyList<string>> ReadFirstSheet(Stream file);
}

/// <summary>Any table file (.xlsx, .csv, .txt) as rows of cell text; CSV delimiter and encoding are detected.</summary>
public interface ITableFileReader
{
    /// <summary>Throws <see cref="InvalidDataException"/> when the file isn't a table.</summary>
    IReadOnlyList<IReadOnlyList<string>> Read(byte[] content, string fileName);
}
