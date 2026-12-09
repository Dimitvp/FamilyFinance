namespace FamilyFinance.Application.Import;

public enum MoneyManagerRowType
{
    Expense,
    Income,
    TransferOut,
}

/// <summary>
/// One row of a Money Manager (Realbyte) Excel export.
/// </summary>
/// <param name="AmountInAccountCurrency">Column "Account" (second one): amount in the account's own currency.</param>
/// <param name="OriginalAmount">Column "Amount": amount in the currency actually paid.</param>
/// <param name="CategoryOrTargetAccount">For transfers Money Manager puts the target account in the Category column.</param>
public sealed record MoneyManagerRow(
    int RowNumber,
    DateTime Date,
    string Account,
    string CategoryOrTargetAccount,
    string? Subcategory,
    string? Note,
    string? Description,
    MoneyManagerRowType Type,
    decimal AmountInBaseCurrency,
    decimal OriginalAmount,
    string OriginalCurrency,
    decimal AmountInAccountCurrency);

public interface IMoneyManagerExportReader
{
    IReadOnlyList<MoneyManagerRow> Read(Stream exportFile);
}
