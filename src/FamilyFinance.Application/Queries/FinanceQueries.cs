using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Queries;

public enum OwnerFilterKind
{
    Everyone,
    SharedOnly,
    Member,
}

/// <summary>Whose money to show: all, only the household's shared money, or one member's.</summary>
public sealed record OwnerFilter(OwnerFilterKind Kind, Guid? MemberId = null)
{
    public static OwnerFilter Everyone { get; } = new(OwnerFilterKind.Everyone);

    public static OwnerFilter Shared { get; } = new(OwnerFilterKind.SharedOnly);

    public static OwnerFilter Of(Guid memberId) => new(OwnerFilterKind.Member, memberId);

    public bool Matches(Ownership owner) => Kind switch
    {
        OwnerFilterKind.Everyone => true,
        OwnerFilterKind.SharedOnly => owner.IsShared,
        _ => owner.MemberId == MemberId,
    };
}

/// <summary>One row in the transaction list (read model, no domain behaviour).</summary>
/// <param name="HasReceipt">It pays a receipt (Бележки).</param>
/// <param name="HasAttachments">The editor shows a photo or document for it: its own, or the photo of the receipt it pays.</param>
public sealed record TransactionListItem(
    Guid Id,
    DateTimeOffset OccurredAt,
    TransactionKind Kind,
    string Title,
    string? ParentCategory,
    string? Note,
    string AccountName,
    string? TargetAccountName,
    decimal Amount,
    string Currency,
    decimal AmountInBase,
    bool HasReceipt,
    CategoryLook Look,
    bool HasAttachments)
{
    /// <summary>The payment the record is a part of, when it is split across categories (the main part's id).</summary>
    public Guid? SplitGroupId { get; init; }

    /// <summary>
    /// Set in a category's records when the payment does not simply count whole in its own category: the amount is
    /// then only what counts here. The payment itself is unchanged.
    /// </summary>
    public PaymentPart? Part { get; init; }
}

/// <summary>How the rest of a payment counts, seen from one of its parts.</summary>
/// <param name="Whole">The whole payment, in the base currency.</param>
/// <param name="ByReceipt">Spread by its receipt (variant „В“); otherwise split by hand.</param>
/// <param name="Rest">Where the rest counts, largest first; empty when the receipt moved the whole payment here.</param>
public sealed record PaymentPart(decimal Whole, bool ByReceipt, IReadOnlyList<PaymentShare> Rest);

/// <summary>An amount of a payment, in the base currency, and the category it counts in.</summary>
/// <param name="ParentCategory">The top-level category a subcategory is shown under; null for a top-level one.</param>
public sealed record PaymentShare(string Category, string? ParentCategory, decimal Amount);

/// <summary>Icon and colour the user chose for a category (a subcategory inherits its parent's); nulls mean "pick by name".</summary>
public sealed record CategoryLook(string? Icon, string? Color)
{
    public static CategoryLook Auto { get; } = new(null, null);

    public static CategoryLook Of(Category? category, Category? parent) =>
        new(category?.Icon ?? parent?.Icon, category?.Color ?? parent?.Color);
}

/// <param name="ExpenseEur">Spending net of refunds.</param>
/// <param name="LoanPaymentsEur">
/// Paid into loan accounts. Installments are transfers (the purchase was the expense), but like
/// Стойне's budget row „Вноски по кредити“ they leave the household each month.
/// </param>
/// <param name="BorrowedEur">Taken out of loan accounts: not income, but money the household has this month.</param>
public sealed record MonthSummary(
    int Year,
    int Month,
    decimal IncomeEur,
    decimal ExpenseEur,
    IReadOnlyList<TransactionListItem> Items,
    decimal LoanPaymentsEur = 0m,
    decimal BorrowedEur = 0m)
{
    /// <summary>What is left after spending and loan installments (money borrowed this month counts as available).</summary>
    public decimal NetEur => IncomeEur - ExpenseEur - LoanPaymentsEur + BorrowedEur;
}

/// <param name="Balance">Money recorded in the account (for an investment account: what was put in).</param>
/// <param name="HoldingsCost">Cost of the positions held in the account (part of <paramref name="Balance"/>).</param>
/// <param name="HoldingsValue">The same positions at the last known price.</param>
/// <param name="BullionValue">The gold and silver among them (part of <paramref name="HoldingsValue"/>).</param>
public sealed record AccountBalance(
    Guid Id,
    string Name,
    string Type,
    string Currency,
    decimal Balance,
    bool IsEmergencyFund,
    bool IsLiability,
    Guid? OwnerMemberId,
    decimal HoldingsCost = 0m,
    decimal HoldingsValue = 0m,
    decimal? InterestRate = null,
    decimal BullionValue = 0m)
{
    public bool HasHoldings => HoldingsCost != 0m || HoldingsValue != 0m;

    /// <summary>What the account is worth: positions at market value instead of what they cost.</summary>
    public decimal Value => Balance - HoldingsCost + HoldingsValue;

    public decimal UnrealizedGain => HoldingsValue - HoldingsCost;
}

public sealed record CategorySpending(Guid? CategoryId, string Category, decimal AmountEur, decimal SharePercent, int Count)
{
    /// <summary>How the category's amount splits between its subcategories; empty when nothing was booked on one.</summary>
    public IReadOnlyList<SubcategorySpending> Subcategories { get; init; } = [];

    /// <summary>The month's records in the category, newest first (refunds included).</summary>
    public IReadOnlyList<TransactionListItem> Entries { get; init; } = [];
}

/// <param name="CategoryId">The subcategory; null for what was booked on the parent category itself.</param>
/// <param name="SharePercent">Share of the parent category's amount.</param>
public sealed record SubcategorySpending(Guid? CategoryId, string Category, decimal AmountEur, decimal SharePercent, int Count);

public sealed record MonthTotals(int Year, int Month, decimal IncomeEur, decimal ExpenseEur);

/// <param name="OwnerMemberId">Whose account it is; null for a shared one.</param>
public sealed record AccountOption(Guid Id, string Name, string Currency, string Type, Guid? OwnerMemberId = null);

public sealed record CategoryOption(Guid Id, string Name, Guid? ParentId, CategoryKind Kind, CategoryLook Look, string? OwnIcon = null, string? OwnColor = null, BudgetGroup BudgetGroup = BudgetGroup.Other);

public sealed record MemberOption(Guid Id, string Name, MemberRole Role);

public interface ITransactionQueries
{
    Task<MonthSummary> GetMonthAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>Transactions matching all given criteria, newest first.</summary>
    Task<Search.SearchResult> SearchAsync(Search.TransactionSearch search, CancellationToken cancellationToken);

    Task<IReadOnlyList<CategorySpending>> GetByCategoryAsync(int year, int month, TransactionKind kind, OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>The same for <paramref name="months"/> months from the given one (12 from January: the year).</summary>
    Task<IReadOnlyList<CategorySpending>> GetByCategoryAsync(int year, int month, int months, TransactionKind kind, OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>Income and expense for the <paramref name="months"/> months ending with the given one.</summary>
    Task<IReadOnlyList<MonthTotals>> GetTrendAsync(int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>
    /// Expenses by top-level category: the <paramref name="months"/> months before the given one, and that month -
    /// what unusual-spending alerts are judged on.
    /// </summary>
    Task<IReadOnlyList<Reports.CategoryHistory>> SpendingHistoryAsync(int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>The account of the latest transaction of this kind, to start quick entry from.</summary>
    Task<Guid?> LastAccountAsync(TransactionKind kind, CancellationToken cancellationToken);
}

public interface IAccountQueries
{
    Task<IReadOnlyList<AccountBalance>> GetBalancesAsync(OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>
    /// Money in the everyday accounts now and each flow in or out of them over the last <paramref name="months"/>
    /// complete months and so far in <paramref name="month"/> (base currency only).
    /// </summary>
    Task<(decimal Liquid, IReadOnlyList<Reports.CashFlowHistory> Flows)> CashFlowAsync(OwnerFilter filter, DateOnly month, int months, CancellationToken cancellationToken);

    /// <summary>Average monthly change of each account's recorded balance (money put in minus taken out) over the last <paramref name="months"/> months.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> MonthlyPaceAsync(DateOnly today, int months, CancellationToken cancellationToken);
}

public interface ILookupQueries
{
    Task<IReadOnlyList<AccountOption>> AccountsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<CategoryOption>> CategoriesAsync(CancellationToken cancellationToken);

    /// <summary>Number of transactions per category id.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CategoryUsageAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<MemberOption>> MembersAsync(CancellationToken cancellationToken);

    /// <summary>Every note used so far, for suggestions while one is typed.</summary>
    Task<IReadOnlyList<Transactions.NoteSuggestion>> NoteSuggestionsAsync(CancellationToken cancellationToken);
}
