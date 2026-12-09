using System.Globalization;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Import;

public sealed record ImportResult(int Imported, int SkippedAsDuplicate, int AccountsCreated, int CategoriesCreated, IReadOnlyList<string> Warnings);

/// <summary>
/// Imports a Money Manager export: creates missing accounts and categories, then transactions.
/// Re-running the import is safe — rows already imported are recognised by their external reference.
/// </summary>
public sealed class MoneyManagerImportService
{
    public const string ReferencePrefix = "mm:";
    private const string BalanceAdjustmentCategory = "Modified Bal.";

    private readonly IMoneyManagerExportReader _reader;
    private readonly IAccountTypeClassifier _classifier;
    private readonly IAccountRepository _accounts;
    private readonly ICategoryRepository _categories;
    private readonly ITransactionRepository _transactions;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeZoneInfo _timeZone;
    private readonly Currencies.BaseCurrency _baseCurrency;

    public MoneyManagerImportService(
        IMoneyManagerExportReader reader,
        IAccountTypeClassifier classifier,
        IAccountRepository accounts,
        ICategoryRepository categories,
        ITransactionRepository transactions,
        IUnitOfWork unitOfWork,
        TimeZoneInfo timeZone,
        Currencies.BaseCurrency baseCurrency)
    {
        _baseCurrency = baseCurrency;
        _reader = reader;
        _classifier = classifier;
        _accounts = accounts;
        _categories = categories;
        _transactions = transactions;
        _unitOfWork = unitOfWork;
        _timeZone = timeZone;
    }

    /// <summary>
    /// The family's accounts by name, for the export's account names. Names are per owner, so where several people
    /// have one (each their own „Кеш“), the importing person's account comes first, then the shared one.
    /// </summary>
    private static Dictionary<string, Account> ByName(IEnumerable<Account> all, Ownership owner) =>
        all.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(a => a.Owner == owner ? 0 : a.Owner.IsShared ? 1 : 2).First(),
                StringComparer.OrdinalIgnoreCase);

    public async Task<ImportResult> ImportAsync(Stream export, Ownership owner, CancellationToken cancellationToken)
    {
        var rows = _reader.Read(export);
        var context = new ImportContext(
            ByName(await _accounts.ListAsync(cancellationToken), owner),
            (await _categories.ListAsync(cancellationToken)).ToDictionary(c => (c.Name, c.Kind)),
            await _transactions.ExternalReferencesAsync(ReferencePrefix, cancellationToken),
            owner,
            AccountCurrencies(rows));

        var imported = 0;
        var duplicates = 0;
        foreach (var row in rows.OrderBy(r => r.Date))
        {
            var reference = ExternalReferenceFor(row);
            if (context.ExistingReferences.Contains(reference))
            {
                duplicates++;
                continue;
            }

            var transaction = CreateTransaction(row, context);
            if (transaction is null)
            {
                continue;
            }

            transaction.MarkImported(reference);
            _transactions.Add(transaction);
            imported++;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return new ImportResult(imported, duplicates, context.AccountsCreated, context.CategoriesCreated, context.Warnings);
    }

    /// <summary>
    /// Stable key for a row: timestamp (ms) + account + type + amount. Money Manager has no row id,
    /// but two entries on the same account at the same millisecond with the same amount are the same entry.
    /// </summary>
    public static string ExternalReferenceFor(MoneyManagerRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{ReferencePrefix}{row.Date:yyyyMMddHHmmssfff}|{row.Account}|{row.Type}|{row.AmountInAccountCurrency:0.00}");
    }

    /// <summary>
    /// An account is in a foreign currency when, for a foreign-currency row, the amount in account
    /// currency equals the original amount (e.g. "Cash Lei": 179 RON stays 179). Otherwise it is in the base currency,
    /// which is taken to be Money Manager's main currency too.
    /// </summary>
    private Dictionary<string, Currency> AccountCurrencies(IEnumerable<MoneyManagerRow> rows)
    {
        var result = new Dictionary<string, Currency>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.Where(r => !_baseCurrency.Is(r.OriginalCurrency)))
        {
            if (row.AmountInAccountCurrency == row.OriginalAmount && row.AmountInAccountCurrency != row.AmountInBaseCurrency)
            {
                result[row.Account] = new Currency(row.OriginalCurrency);
            }
        }

        return result;
    }

    private Transaction? CreateTransaction(MoneyManagerRow row, ImportContext context)
    {
        var account = GetOrCreateAccount(row.Account, context);
        var amount = new Money(row.AmountInAccountCurrency, account.Currency);
        var occurredAt = new DateTimeOffset(row.Date, _timeZone.GetUtcOffset(row.Date));
        var id = Guid.NewGuid();

        if (amount.IsZero)
        {
            context.Warnings.Add($"Ред {row.RowNumber}: нулева сума — пропуснат.");
            return null;
        }

        Transaction transaction;
        switch (row.Type)
        {
            case MoneyManagerRowType.TransferOut:
                var target = GetOrCreateAccount(row.CategoryOrTargetAccount, context);
                var targetAmount = TargetAmountFor(row, account, target, context);
                transaction = Transaction.Transfer(id, occurredAt, amount, account.Id, target.Id, context.Owner, row.Note, targetAmount);
                break;

            case MoneyManagerRowType.Income when row.CategoryOrTargetAccount == BalanceAdjustmentCategory:
                transaction = Transaction.Adjustment(id, occurredAt, amount, account.Id, context.Owner, row.Note);
                break;

            case MoneyManagerRowType.Income:
                transaction = Transaction.Income(id, occurredAt, amount, account.Id, GetOrCreateCategory(row, CategoryKind.Income, context), context.Owner, row.Note);
                break;

            case MoneyManagerRowType.Expense:
                transaction = Transaction.Expense(id, occurredAt, amount, account.Id, GetOrCreateCategory(row, CategoryKind.Expense, context), context.Owner, row.Note);
                break;

            default:
                throw new InvalidOperationException($"Unsupported row type {row.Type}.");
        }

        transaction.ChangeDescription(row.Description);
        transaction.RecordBaseAmount(_baseCurrency.Of(Math.Abs(row.AmountInBaseCurrency)));
        if (!string.Equals(row.OriginalCurrency, account.Currency.Code, StringComparison.OrdinalIgnoreCase))
        {
            transaction.RecordOriginalAmount(new Money(row.OriginalAmount, new Currency(row.OriginalCurrency)));
        }

        return transaction;
    }

    /// <summary>
    /// For a cross-currency transfer the received amount is only known when the row was entered in the
    /// target currency. Otherwise the user must supply it later, so a warning is recorded.
    /// </summary>
    private static Money? TargetAmountFor(MoneyManagerRow row, Account source, Account target, ImportContext context)
    {
        if (target.Currency == source.Currency)
        {
            return null;
        }

        if (string.Equals(row.OriginalCurrency, target.Currency.Code, StringComparison.OrdinalIgnoreCase))
        {
            return new Money(row.OriginalAmount, target.Currency);
        }

        if (ExchangeNoteParser.TryParseReceivedAmount(row.Description ?? row.Note, row.AmountInAccountCurrency, out var received))
        {
            return new Money(received, target.Currency);
        }

        context.Warnings.Add(
            $"Ред {row.RowNumber}: трансфер {source.Name} → {target.Name} между {source.Currency} и {target.Currency} без получена сума — въведи я ръчно.");
        return null;
    }

    private Account GetOrCreateAccount(string name, ImportContext context)
    {
        if (context.Accounts.TryGetValue(name, out var existing))
        {
            return existing;
        }

        var currency = context.AccountCurrencies.GetValueOrDefault(name, _baseCurrency.Value);
        var classification = _classifier.Classify(name);
        var account = new Account(Guid.NewGuid(), name, classification.Type, currency, context.Owner, Money.Zero(currency));
        account.MarkAsEmergencyFund(classification.IsEmergencyFund);

        _accounts.Add(account);
        context.Accounts[name] = account;
        context.AccountsCreated++;
        return account;
    }

    private Guid GetOrCreateCategory(MoneyManagerRow row, CategoryKind kind, ImportContext context)
    {
        var parent = GetOrCreateCategory(row.CategoryOrTargetAccount, kind, null, context);
        return string.IsNullOrWhiteSpace(row.Subcategory)
            ? parent.Id
            : GetOrCreateCategory(row.Subcategory, kind, parent.Id, context).Id;
    }

    private Category GetOrCreateCategory(string rawName, CategoryKind kind, Guid? parentId, ImportContext context)
    {
        var parsed = CategoryNameParser.Parse(rawName);
        if (context.Categories.TryGetValue((parsed.Name, kind), out var existing))
        {
            return existing;
        }

        var category = new Category(Guid.NewGuid(), parsed.Name, kind, parentId, parsed.Icon, BudgetGroupMapper.Map(parsed.Name));
        _categories.Add(category);
        context.Categories[(parsed.Name, kind)] = category;
        context.CategoriesCreated++;
        return category;
    }

    private sealed class ImportContext(
        Dictionary<string, Account> accounts,
        Dictionary<(string Name, CategoryKind Kind), Category> categories,
        IReadOnlySet<string> existingReferences,
        Ownership owner,
        Dictionary<string, Currency> accountCurrencies)
    {
        public Dictionary<string, Account> Accounts { get; } = accounts;

        public Dictionary<(string Name, CategoryKind Kind), Category> Categories { get; } = categories;

        public IReadOnlySet<string> ExistingReferences { get; } = existingReferences;

        public Ownership Owner { get; } = owner;

        public Dictionary<string, Currency> AccountCurrencies { get; } = accountCurrencies;

        public List<string> Warnings { get; } = [];

        public int AccountsCreated { get; set; }

        public int CategoriesCreated { get; set; }
    }
}
