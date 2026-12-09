using System.Security.Cryptography;
using System.Text;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Import.Statements;

/// <summary>What a statement row becomes: an expense or income in a category, or a transfer with another account.</summary>
public sealed record StatementChoice(Guid Id, string Name, bool IsTransfer)
{
    public override string ToString() => IsTransfer ? $"↔ {Name}" : Name;
}

public enum StatementRowStatus
{
    /// <summary>Not in the app yet — selected for import.</summary>
    New,

    /// <summary>Already entered by hand (same amount within a week) or imported before.</summary>
    AlreadyRecorded,

    /// <summary>Before the account's first record; its balance already includes it, so importing would count it twice.</summary>
    BeforeFirstRecord,
}

/// <summary>A statement row with what the app already knows about it and a suggestion of what it is.</summary>
public sealed record StatementPreviewRow(StatementRow Row, StatementRowStatus Status, string? Note, StatementChoice? Suggested);

public sealed record StatementPreview(
    IReadOnlyList<StatementPreviewRow> Rows,
    IReadOnlyList<StatementChoice> ExpenseChoices,
    IReadOnlyList<StatementChoice> IncomeChoices,
    DateOnly? FirstRecord);

/// <summary>
/// Brings a bank account's statement (any <see cref="IStatementFormat"/>) into the app. Rows already entered by hand are recognised by amount and a
/// date up to a week apart (the bank books card payments a few days later); rows before the account's first record
/// are left out, because its balance already includes them. What each new row is (category or transfer) is learned
/// from earlier records with the same description.
/// </summary>
public sealed class StatementImportService(
    ITransactionRepository transactions,
    IAccountRepository accounts,
    ICategoryRepository categories,
    TimeZoneInfo timeZone,
    IUnitOfWork unitOfWork,
    Currencies.BaseCurrency baseCurrency)
{
    /// <summary>Reference prefix of rows from Revolut's statement (kept, so earlier imports are still recognised).</summary>
    public const string RevolutPrefix = "revolut:";

    /// <summary>Reference prefix of rows read with a column mapping the user set (any bank's .csv/.xlsx).</summary>
    public const string MappedPrefix = "table:";

    private const int MatchDays = 7;

    public async Task<StatementPreview> PreviewAsync(IReadOnlyList<StatementRow> rows, Guid accountId, string referencePrefix, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentException.ThrowIfNullOrWhiteSpace(referencePrefix);
        var account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Account", accountId);
        var all = await accounts.ListAsync(cancellationToken).ConfigureAwait(false);
        var cats = await categories.ListAsync(cancellationToken).ConfigureAwait(false);
        var existing = await transactions.ForAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        var history = (await transactions.ListExpensesAsync(cancellationToken).ConfigureAwait(false))
            .Concat(await transactions.ListIncomesAsync(cancellationToken).ConfigureAwait(false))
            .Concat(existing.Where(t => t.Kind == TransactionKind.Transfer))
            .ToList();

        var expenseChoices = Choices(cats, CategoryKind.Expense, all, account);
        var incomeChoices = Choices(cats, CategoryKind.Income, all, account);
        var firstRecord = existing.Where(t => t.ExternalReference?.StartsWith(referencePrefix, StringComparison.Ordinal) != true)
            .Select(t => (DateOnly?)Day(t)).Min();
        // Hand entries and other imports (Money Manager, another format) count as already recorded; earlier imports of this format match by reference.
        var unmatched = existing.Where(t => t.ExternalReference?.StartsWith(referencePrefix, StringComparison.Ordinal) != true).ToList();
        var references = existing.Select(t => t.ExternalReference).OfType<string>().ToHashSet(StringComparer.Ordinal);

        var result = new List<StatementPreviewRow>();
        foreach (var (row, occurrence) in WithOccurrence(rows))
        {
            if (references.Contains(ReferenceOf(referencePrefix, row, occurrence)))
            {
                result.Add(new StatementPreviewRow(row, StatementRowStatus.AlreadyRecorded, "внесено преди", null));
                continue;
            }

            var match = unmatched
                .Where(t => Signed(t, accountId) == row.Amount && Math.Abs(Day(t).DayNumber - row.Date.DayNumber) <= MatchDays)
                .MinBy(t => Math.Abs(Day(t).DayNumber - row.Date.DayNumber));
            if (match is not null)
            {
                unmatched.Remove(match);
                var shift = Day(match).DayNumber - row.Date.DayNumber;
                result.Add(new StatementPreviewRow(row, StatementRowStatus.AlreadyRecorded,
                    $"въведено {Day(match):dd.MM}" + (shift == 0 ? string.Empty : $" ({(shift > 0 ? "+" : "−")}{Math.Abs(shift)} дни)")
                    + (string.IsNullOrWhiteSpace(match.Note) ? string.Empty : $" „{match.Note}“"), null));
                continue;
            }

            var status = firstRecord is { } first && row.Date < first ? StatementRowStatus.BeforeFirstRecord : StatementRowStatus.New;
            result.Add(new StatementPreviewRow(row, status,
                status == StatementRowStatus.BeforeFirstRecord ? "преди първия запис — салдото вече го включва" : null,
                Suggest(row, history, accountId, row.Amount < 0m ? expenseChoices : incomeChoices)));
        }

        return new StatementPreview(result, expenseChoices, incomeChoices, firstRecord);
    }

    /// <summary>Records the chosen rows on the account. Returns how many were added.</summary>
    public async Task<int> ImportAsync(Guid accountId, string referencePrefix, IReadOnlyList<(StatementRow Row, StatementChoice Choice)> selected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentException.ThrowIfNullOrWhiteSpace(referencePrefix);
        var account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Account", accountId);
        var known = await transactions.ExternalReferencesAsync(referencePrefix, cancellationToken).ConfigureAwait(false);
        var occurrences = WithOccurrence(selected.Select(s => s.Row).ToList()).ToDictionary(x => x.Row, x => x.Occurrence);
        var added = 0;
        foreach (var (row, choice) in selected)
        {
            var reference = ReferenceOf(referencePrefix, row, occurrences[row]);
            if (known.Contains(reference) || row.Amount == 0m)
            {
                continue;
            }

            var transaction = Create(account, row, choice);
            transaction.ChangeDescription(row.Description);
            if (baseCurrency.Is(account.Currency))
            {
                // In another currency the base amount comes from Settings → Валути („Попълни по курса“).
                transaction.RecordBaseAmount(baseCurrency.Of(Math.Abs(row.Amount)));
            }

            transaction.MarkImported(reference);
            transactions.Add(transaction);
            added++;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return added;
    }

    /// <summary>A stable key per row; the same description and amount twice on one day get 0 and 1.</summary>
    public static string ReferenceOf(string referencePrefix, StatementRow row, int occurrence)
    {
        ArgumentNullException.ThrowIfNull(row);
        var key = $"{row.Product}|{row.Date:yyyy-MM-dd}|{row.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{row.Description}|{occurrence}";
        return referencePrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24].ToLowerInvariant();
    }

    private Transaction Create(Account account, StatementRow row, StatementChoice choice)
    {
        if (row.Currency != account.Currency.Code)
        {
            throw new DomainException($"Извлечението е в {row.Currency}, а сметката в {account.Currency}.");
        }

        var at = new DateTimeOffset(row.Date.ToDateTime(new TimeOnly(12, 0)), timeZone.GetUtcOffset(row.Date.ToDateTime(new TimeOnly(12, 0))));
        var amount = new Money(Math.Abs(row.Amount), account.Currency);
        var note = row.Description;
        if (choice.IsTransfer)
        {
            return row.Amount < 0m
                ? Transaction.Transfer(Guid.NewGuid(), at, amount, account.Id, choice.Id, account.Owner, note)
                : Transaction.Transfer(Guid.NewGuid(), at, amount, choice.Id, account.Id, account.Owner, note);
        }

        return row.Amount < 0m
            ? Transaction.Expense(Guid.NewGuid(), at, amount, account.Id, choice.Id, account.Owner, note)
            : Transaction.Income(Guid.NewGuid(), at, amount, account.Id, choice.Id, account.Owner, note);
    }

    private static List<StatementChoice> Choices(IReadOnlyList<Category> cats, CategoryKind kind, IReadOnlyList<Account> all, Account account) =>
        cats.Where(c => c.Kind == kind).OrderBy(c => c.Name, StringComparer.CurrentCulture).Select(c => new StatementChoice(c.Id, c.Name, false))
            .Concat(all.Where(a => a.Id != account.Id && a.Currency == account.Currency).OrderBy(a => a.Name, StringComparer.CurrentCulture)
                .Select(a => new StatementChoice(a.Id, a.Name, true)))
            .ToList();

    /// <summary>
    /// What earlier records with the same description were (most often); a top-up comes from the account that topped
    /// this one up most often.
    /// </summary>
    private static StatementChoice? Suggest(StatementRow row, List<Transaction> history, Guid accountId, IReadOnlyList<StatementChoice> choices)
    {
        var name = row.Description.Trim();
        var learned = history
            .Where(t => string.Equals(t.Note?.Trim(), name, StringComparison.OrdinalIgnoreCase) || string.Equals(t.Description?.Trim(), name, StringComparison.OrdinalIgnoreCase))
            .Select(t => Target(t, accountId))
            .OfType<Guid>()
            .GroupBy(id => id)
            .OrderByDescending(g => g.Count())
            .Select(g => choices.FirstOrDefault(c => c.Id == g.Key))
            .FirstOrDefault(c => c is not null);
        if (learned is not null || !row.Category.Equals("Top up", StringComparison.OrdinalIgnoreCase))
        {
            return learned;
        }

        return history.Where(t => t.Kind == TransactionKind.Transfer && t.TargetAccountId == accountId)
            .GroupBy(t => t.AccountId)
            .OrderByDescending(g => g.Count())
            .Select(g => choices.FirstOrDefault(c => c.IsTransfer && c.Id == g.Key))
            .FirstOrDefault(c => c is not null);
    }

    private static Guid? Target(Transaction t, Guid accountId) => t.Kind == TransactionKind.Transfer
        ? t.AccountId == accountId ? t.TargetAccountId : t.AccountId
        : t.CategoryId;

    /// <summary>The effect on this account: money out is negative.</summary>
    private static decimal Signed(Transaction t, Guid accountId) => t.Kind switch
    {
        TransactionKind.Expense => -t.Amount.Amount,
        TransactionKind.Transfer when t.AccountId == accountId => -t.Amount.Amount,
        TransactionKind.Transfer => (t.TargetAmount ?? t.Amount).Amount,
        _ => t.Amount.Amount,
    };

    private DateOnly Day(Transaction t) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone).DateTime);

    private static IEnumerable<(StatementRow Row, int Occurrence)> WithOccurrence(IReadOnlyList<StatementRow> rows)
    {
        var seen = new Dictionary<(string, DateOnly, decimal, string), int>();
        foreach (var row in rows)
        {
            var key = (row.Product, row.Date, row.Amount, row.Description);
            var n = seen.GetValueOrDefault(key);
            seen[key] = n + 1;
            yield return (row, n);
        }
    }
}
