using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

internal sealed class EfReportQueries(FinanceDbContext db, TimeZoneInfo timeZone, Application.Currencies.BaseCurrency baseCurrency) : IReportQueries
{
    public async Task<IncomeStatement> IncomeStatementAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var transactions = await TransactionPeriods.LoadAsync(db, timeZone, year, month, 1, filter, cancellationToken).ConfigureAwait(false);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        var loans = (await db.Accounts.AsNoTracking().Where(a => a.Type == AccountType.Loan).Select(a => a.Id).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
        var payslips = (await db.Payslips.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false)).Where(p => filter.Matches(p.Owner)).ToList();

        var entries = new List<StatementEntry>();

        // A payment with a receipt counts by what it bought (variant „В“): one part per budget category.
        foreach (var (t, categoryId, eur, _) in await ReceiptAllocation.PartsAsync(db, transactions, baseCurrency.Value, cancellationToken).ConfigureAwait(false))
        {
            var group = GroupOf(categories, categoryId);
            switch (t.Kind)
            {
                case TransactionKind.Income:
                    entries.Add(new StatementEntry(EntryKind.Income, group, eur));
                    if (group == BudgetGroup.Salary && TakePayslip(payslips, eur) is { } slip)
                    {
                        entries.Add(new StatementEntry(EntryKind.Withheld, group, slip.Deductions.Amount));
                    }

                    break;
                case TransactionKind.Expense:
                    entries.Add(new StatementEntry(EntryKind.Expense, group, eur));
                    break;
                case TransactionKind.Refund:
                    entries.Add(new StatementEntry(EntryKind.Refund, group, eur));
                    break;
                case TransactionKind.Transfer when t.TargetAccountId is { } to && loans.Contains(to) && !loans.Contains(t.AccountId):
                    entries.Add(new StatementEntry(EntryKind.LoanPayment, BudgetGroup.LoanPayments, eur));
                    break;
            }
        }

        return IncomeStatementBuilder.Build(year, month, entries);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> CategoryTotalsAsync(DateOnly from, int months, CancellationToken cancellationToken)
    {
        var transactions = await TransactionPeriods.LoadAsync(db, timeZone, from.Year, from.Month, months, OwnerFilter.Everyone, cancellationToken).ConfigureAwait(false);

        // By the records as they are, not spread by receipts: these totals feed the tax year and the property costs.
        return transactions
            .Where(t => t.CategoryId is not null && t.Kind is TransactionKind.Income or TransactionKind.Expense or TransactionKind.Refund)
            .GroupBy(t => t.CategoryId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Kind == TransactionKind.Refund ? -TransactionPeriods.InBase(t, baseCurrency.Value) : TransactionPeriods.InBase(t, baseCurrency.Value)));
    }

    public async Task<IReadOnlyDictionary<Guid, LoanPayment>> LoanPaymentsAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var loans = (await db.Accounts.AsNoTracking().Where(a => a.Type == AccountType.Loan).Select(a => a.Id).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
        var transfers = (await db.Transactions.AsNoTracking().Where(t => t.Kind == TransactionKind.Transfer).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(t => filter.Matches(t.Owner) && t.TargetAccountId is { } to && loans.Contains(to) && !loans.Contains(t.AccountId));
        return transfers
            .GroupBy(t => t.TargetAccountId!.Value)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(t => t.OccurredAt).Select(t => new LoanPayment(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone).DateTime), t.Amount.Amount)).Last());
    }

    /// <summary>The category's own row; a subcategory left on „Други“ takes its parent's row.</summary>
    private static BudgetGroup GroupOf(Dictionary<Guid, Category> categories, Guid? categoryId)
    {
        var category = categoryId is { } id ? categories.GetValueOrDefault(id) : null;
        if (category is { BudgetGroup: BudgetGroup.Other, ParentId: { } parent } && categories.TryGetValue(parent, out var top))
        {
            return top.BudgetGroup;
        }

        return category?.BudgetGroup ?? BudgetGroup.Other;
    }

    /// <summary>The payslip whose net is this salary payment (each payslip is used once).</summary>
    private static Domain.Payroll.Payslip? TakePayslip(List<Domain.Payroll.Payslip> payslips, decimal paid)
    {
        var slip = payslips.FirstOrDefault(p => Math.Abs(p.StatedNet - paid) < 0.01m || Math.Abs(p.Net.Amount - paid) < 0.01m);
        if (slip is not null)
        {
            payslips.Remove(slip);
        }

        return slip;
    }
}

/// <summary>Transactions of a period for an owner filter, shared by the queries.</summary>
internal static class TransactionPeriods
{
    public static async Task<List<Transaction>> LoadAsync(FinanceDbContext db, TimeZoneInfo timeZone, int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var start = new DateTime(year, month, 1);
        var end = start.AddMonths(months);
        var from = new DateTimeOffset(start, timeZone.GetUtcOffset(start));
        var to = new DateTimeOffset(end, timeZone.GetUtcOffset(end));

        // DateTimeOffset is stored as binary in SQLite, so the period filter runs in memory; the data is small.
        var all = await db.Transactions.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return all.Where(t => t.OccurredAt >= from && t.OccurredAt < to && filter.Matches(t.Owner)).ToList();
    }

    /// <summary>Amount in the base currency: the recorded base value, else the amount itself when it is in the base currency.</summary>
    public static decimal InBase(Transaction t, Domain.Common.Currency baseCurrency) =>
        t.AmountInBaseCurrency?.Amount ?? (t.Amount.Currency == baseCurrency ? t.Amount.Amount : 0m);
}
