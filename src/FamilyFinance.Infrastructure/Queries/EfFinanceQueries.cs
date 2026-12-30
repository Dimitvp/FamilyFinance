using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Search;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

internal sealed class EfTransactionQueries(FinanceDbContext db, TimeZoneInfo timeZone, Application.Currencies.BaseCurrency baseCurrency) : ITransactionQueries
{
    public async Task<IReadOnlyList<Application.Reports.CategoryHistory>> SpendingHistoryAsync(int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var target = new DateOnly(year, month, 1);
        var first = target.AddMonths(-months);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        string Top(Guid? id) => id is { } c && categories.TryGetValue(c, out var category)
            ? category.ParentId is { } p && categories.TryGetValue(p, out var parent) ? parent.Name : category.Name
            : "Без категория";

        var inPeriod = (await db.Transactions.AsNoTracking().Where(t => t.Kind == TransactionKind.Expense).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(t => filter.Matches(t.Owner))
            .Where(t => Slot(t) >= 0 && Slot(t) <= months)
            .ToList();
        int Slot(Transaction t) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone).DateTime) is var local
            ? ((local.Year - first.Year) * 12) + local.Month - first.Month
            : 0;

        // Counted by the receipt where its product groups say so (variant „В“), like every other report.
        var expenses = (await ReceiptAllocation.PartsAsync(db, inPeriod, baseCurrency.Value, cancellationToken).ConfigureAwait(false))
            .Select(p => (Part: p, Slot: Slot(p.Transaction)))
            .ToList();

        return [.. expenses.GroupBy(x => Top(x.Part.CategoryId)).Select(g =>
        {
            var past = new decimal[months];
            foreach (var x in g.Where(x => x.Slot < months))
            {
                past[x.Slot] += x.Part.Amount;
            }

            return new Application.Reports.CategoryHistory(
                g.Key,
                past,
                [.. g.Where(x => x.Slot < months).Select(x => x.Part.Amount)],
                [.. g.Where(x => x.Slot == months).Select(x => (x.Part.Transaction.Note ?? Top(x.Part.CategoryId), x.Part.Amount))]);
        })];
    }

    public async Task<Guid?> LastAccountAsync(TransactionKind kind, CancellationToken cancellationToken) =>
        (await db.Transactions.AsNoTracking().Where(t => t.Kind == kind)
            .Select(t => new { t.AccountId, t.OccurredAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
            .OrderByDescending(t => t.OccurredAt)
            .Select(t => (Guid?)t.AccountId)
            .FirstOrDefault();

    public async Task<MonthSummary> GetMonthAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var transactions = await LoadAsync(year, month, 1, filter, cancellationToken).ConfigureAwait(false);
        var lookups = await LoadLookupsAsync(cancellationToken).ConfigureAwait(false);
        var items = transactions.OrderByDescending(t => t.OccurredAt).Select(t => ToListItem(t, lookups)).ToList();
        var loans = await db.Accounts.AsNoTracking().Where(a => a.Type == AccountType.Loan).Select(a => a.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var loanSet = loans.ToHashSet();
        return new MonthSummary(
            year,
            month,
            Sum(transactions, TransactionKind.Income),
            NetSpending(transactions),
            items,
            LoanTransfers(transactions, t => loanSet.Contains(t.TargetAccountId!.Value) && !loanSet.Contains(t.AccountId)),
            LoanTransfers(transactions, t => loanSet.Contains(t.AccountId) && !loanSet.Contains(t.TargetAccountId!.Value)));
    }

    private decimal LoanTransfers(IEnumerable<Transaction> transactions, Func<Transaction, bool> direction) =>
        transactions.Where(t => t.Kind == TransactionKind.Transfer && t.TargetAccountId is not null).Where(direction).Sum(InBase);

    public async Task<SearchResult> SearchAsync(TransactionSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var lookups = await LoadLookupsAsync(cancellationToken).ConfigureAwait(false);
        var categoryIds = search.CategoryIds is { Count: > 0 } selected ? WithChildren(selected, lookups.Categories.Values) : null;

        // The data is small and DateTimeOffset is stored as binary in SQLite, so filtering runs in memory.
        var all = await db.Transactions.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var matches = all
            .Where(t => search.Owner.Matches(t.Owner))
            .Where(t => search.Kinds is not { Count: > 0 } kinds || kinds.Contains(t.Kind))
            .Where(t => categoryIds is null || (t.CategoryId is { } c && categoryIds.Contains(c)))
            .Where(t => search.AccountIds is not { Count: > 0 } accounts || accounts.Contains(t.AccountId) || (t.TargetAccountId is { } target && accounts.Contains(target)))
            .Where(t => search.Amount is not { } range || range.Contains(t.Amount.Amount) || range.Contains(InBase(t)))
            .Select(t => (Transaction: t, Local: DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone).DateTime)))
            .Where(x => (search.From is not { } from || x.Local >= from) && (search.To is not { } to || x.Local <= to))
            .Select(x => x.Transaction)
            .Select(t => ToListItem(t, lookups))
            .Where(i => search.Words.Count == 0 || TextMatch.ContainsAll(search.Words, i.Note, i.Title, i.ParentCategory, i.AccountName, i.TargetAccountName))
            .OrderByDescending(i => i.OccurredAt)
            .ToList();

        return new SearchResult(
            (search.AllRows ? matches : matches.Take(TransactionSearch.MaxRows)).ToList(),
            matches.Count,
            matches.Where(i => i.Kind == TransactionKind.Income).Sum(i => i.AmountInBase),
            matches.Where(i => i.Kind == TransactionKind.Expense).Sum(i => i.AmountInBase) - matches.Where(i => i.Kind == TransactionKind.Refund).Sum(i => i.AmountInBase));
    }

    public Task<IReadOnlyList<CategorySpending>> GetByCategoryAsync(int year, int month, TransactionKind kind, OwnerFilter filter, CancellationToken cancellationToken) =>
        GetByCategoryAsync(year, month, 1, kind, filter, cancellationToken);

    public async Task<IReadOnlyList<CategorySpending>> GetByCategoryAsync(int year, int month, int months, TransactionKind kind, OwnerFilter filter, CancellationToken cancellationToken)
    {
        // Spending per category is net of refunds: a refunded doctor's bill does not count as health spending.
        var selected = (await LoadAsync(year, month, months, filter, cancellationToken).ConfigureAwait(false))
            .Where(t => t.Kind == kind || (kind == TransactionKind.Expense && t.Kind == TransactionKind.Refund))
            .ToList();
        var lookups = await LoadLookupsAsync(cancellationToken).ConfigureAwait(false);
        var categories = lookups.Categories;

        // Variant „В“: a payment with a receipt counts by what it bought (ReceiptAllocation); the record is unchanged.
        var parts = await ReceiptAllocation.PartsAsync(db, selected, baseCurrency.Value, cancellationToken).ConfigureAwait(false);
        var payments = parts.ToLookup(PaymentOf);
        var groups = parts
            .GroupBy(p => TopLevel(categories, p.CategoryId))
            .Select(g => (Category: g.Key, Amount: g.Sum(SpendingSign), Count: g.Count(), Entries: g.OrderByDescending(p => p.Transaction.OccurredAt).Select(p => ToListItem(p, payments[PaymentOf(p)], lookups)).ToList()))
            .Where(g => g.Amount > 0m)
            .ToList();
        var total = groups.Sum(g => g.Amount);

        return groups
            .Select(g => new CategorySpending(
                g.Category?.Id,
                g.Category?.Name ?? "-",
                g.Amount,
                Share(g.Amount, total),
                g.Count)
            {
                Subcategories = SubcategoriesOf(g.Category, g.Amount, parts, categories),
                Entries = g.Entries,
            })
            .OrderByDescending(c => c.AmountEur)
            .ToList();
    }

    /// <summary>
    /// Splits a top-level category by its direct subcategories (deeper ones roll up into them).
    /// What was booked on the parent itself is its own line, so the parts always add up to the whole.
    /// </summary>
    private static List<SubcategorySpending> SubcategoriesOf(
        Category? parent, decimal parentAmount, IEnumerable<CategoryPart> transactions, Dictionary<Guid, Category> categories)
    {
        if (parent is null)
        {
            return [];
        }

        var parts = transactions
            .Where(p => TopLevel(categories, p.CategoryId)?.Id == parent.Id)
            .GroupBy(p => ChildOf(categories, parent.Id, p.CategoryId))
            .Select(g => (Category: g.Key, Amount: g.Sum(SpendingSign), Count: g.Count()))
            .Where(g => g.Amount > 0m)
            .ToList();
        if (parts.All(p => p.Category is null))
        {
            return [];
        }

        return parts
            .Select(p => new SubcategorySpending(
                p.Category?.Id,
                p.Category?.Name ?? $"{parent.Name} (без подкатегория)",
                p.Amount,
                Share(p.Amount, parentAmount),
                p.Count))
            .OrderByDescending(p => p.AmountEur)
            .ToList();
    }

    private static decimal Share(decimal amount, decimal total) =>
        total == 0m ? 0m : decimal.Round(amount / total * 100m, 1);

    /// <summary>The ancestor of <paramref name="categoryId"/> that sits directly under <paramref name="parentId"/>; null when it is the parent itself.</summary>
    private static Category? ChildOf(Dictionary<Guid, Category> categories, Guid parentId, Guid? categoryId)
    {
        var current = categoryId is { } id ? categories.GetValueOrDefault(id) : null;
        while (current is not null && current.ParentId is { } up && up != parentId)
        {
            current = categories.GetValueOrDefault(up);
        }

        return current?.ParentId == parentId ? current : null;
    }

    public async Task<IReadOnlyList<MonthTotals>> GetTrendAsync(int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var first = new DateTime(year, month, 1).AddMonths(-(months - 1));
        var transactions = await LoadAsync(first.Year, first.Month, months, filter, cancellationToken).ConfigureAwait(false);
        return Enumerable.Range(0, months)
            .Select(i => first.AddMonths(i))
            .Select(m =>
            {
                var inMonth = transactions.Where(t => TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone) is var local && local.Year == m.Year && local.Month == m.Month).ToList();
                return new MonthTotals(m.Year, m.Month, Sum(inMonth, TransactionKind.Income), NetSpending(inMonth));
            })
            .ToList();
    }

    private Task<List<Transaction>> LoadAsync(int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken) =>
        TransactionPeriods.LoadAsync(db, timeZone, year, month, months, filter, cancellationToken);

    /// <param name="ReceiptsWithPhotos">Receipts that carry a photo: a payment of one shows that photo, so it gets the paperclip too.</param>
    private sealed record Lookups(Dictionary<Guid, string> Accounts, Dictionary<Guid, Category> Categories, HashSet<Guid> ReceiptsWithPhotos);

    private async Task<Lookups> LoadLookupsAsync(CancellationToken cancellationToken) => new(
        await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken).ConfigureAwait(false),
        await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false),
        await ReceiptsWithPhotosAsync(cancellationToken).ConfigureAwait(false));

    private async Task<HashSet<Guid>> ReceiptsWithPhotosAsync(CancellationToken cancellationToken) =>
        (await db.Receipts.AsNoTracking().Select(r => new { r.Id, Images = EF.Property<List<string>>(r, "_images") })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
        .Where(r => r.Images is { Count: > 0 })
        .Select(r => r.Id)
        .ToHashSet();

    private TransactionListItem ToListItem(Transaction t, Lookups lookups)
    {
        var category = t.CategoryId is { } id ? lookups.Categories.GetValueOrDefault(id) : null;
        var parent = category?.ParentId is { } p ? lookups.Categories.GetValueOrDefault(p) : null;
        var title = t.Kind switch
        {
            TransactionKind.Transfer => "Трансфер",
            TransactionKind.BalanceAdjustment => "Корекция",
            _ => category?.Name ?? "-",
        };
        return new TransactionListItem(
            t.Id,
            TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone),
            t.Kind,
            title,
            parent?.Name,
            t.Note,
            lookups.Accounts.GetValueOrDefault(t.AccountId, "?"),
            t.TargetAccountId is { } target ? lookups.Accounts.GetValueOrDefault(target) : null,
            t.Amount.Amount,
            t.Amount.Currency.Code,
            InBase(t),
            t.ReceiptId is not null,
            CategoryLook.Of(category, parent),
            t.Attachments.Count > 0 || (t.ReceiptId is { } receipt && lookups.ReceiptsWithPhotos.Contains(receipt)))
        {
            SplitGroupId = t.SplitGroupId,
        };
    }

    /// <summary>A selected parent category also finds its sub-categories.</summary>
    private static HashSet<Guid> WithChildren(IReadOnlySet<Guid> selected, IEnumerable<Category> categories)
    {
        var result = new HashSet<Guid>(selected);
        var all = categories.ToList();
        bool added;
        do
        {
            added = false;
            foreach (var c in all.Where(c => c.ParentId is { } p && result.Contains(p) && !result.Contains(c.Id)))
            {
                result.Add(c.Id);
                added = true;
            }
        }
        while (added);
        return result;
    }

    private decimal Sum(IEnumerable<Transaction> transactions, TransactionKind kind) =>
        transactions.Where(t => t.Kind == kind).Sum(InBase);

    /// <summary>Expenses minus refunds: what the household really spent.</summary>
    private decimal NetSpending(IReadOnlyCollection<Transaction> transactions) =>
        Sum(transactions, TransactionKind.Expense) - Sum(transactions, TransactionKind.Refund);

    /// <summary>Refunds count against spending; every other kind adds to its own total.</summary>
    private decimal SpendingSign(Transaction t) => t.Kind == TransactionKind.Refund ? -InBase(t) : InBase(t);

    private static decimal SpendingSign(CategoryPart p) => p.Transaction.Kind == TransactionKind.Refund ? -p.Amount : p.Amount;

    /// <summary>The payment a part belongs to: parts split by hand share their group, parts by a receipt their transaction.</summary>
    private static Guid PaymentOf(CategoryPart part) => part.Transaction.SplitGroupId ?? part.Transaction.Id;

    /// <summary>The transaction as a list row showing its part here, and where the rest of its payment counts.</summary>
    private TransactionListItem ToListItem(CategoryPart part, IEnumerable<CategoryPart> payment, Lookups lookups)
    {
        var item = ToListItem(part.Transaction, lookups);
        var others = payment.Where(p => !ReferenceEquals(p, part)).ToList();
        if (!part.FromReceipt && others.Count == 0)
        {
            return item;
        }

        var rest = others
            .GroupBy(p => p.CategoryId)
            .Select(g => ToShare(g.Key, g.Sum(p => p.Amount), lookups.Categories))
            .OrderByDescending(s => s.Amount)
            .ToList();
        item = item with { Part = new PaymentPart(part.Amount + others.Sum(p => p.Amount), part.FromReceipt, rest) };
        return part.FromReceipt ? item with { AmountInBase = part.Amount, Amount = part.Amount, Currency = baseCurrency.Value.Code } : item;
    }

    private static PaymentShare ToShare(Guid? categoryId, decimal amount, Dictionary<Guid, Category> categories)
    {
        var category = categoryId is { } id ? categories.GetValueOrDefault(id) : null;
        var top = TopLevel(categories, categoryId);
        return new PaymentShare(category?.Name ?? "Без категория", top?.Id == category?.Id ? null : top?.Name, amount);
    }

    private decimal InBase(Transaction t) => TransactionPeriods.InBase(t, baseCurrency.Value);

    private static Category? TopLevel(Dictionary<Guid, Category> categories, Guid? categoryId)
    {
        var current = categoryId is { } id ? categories.GetValueOrDefault(id) : null;
        while (current?.ParentId is { } parent && categories.TryGetValue(parent, out var next))
        {
            current = next;
        }

        return current;
    }
}

internal sealed class EfAccountQueries(FinanceDbContext db, Application.Currencies.BaseCurrency? baseCurrency = null) : IAccountQueries
{
    private static readonly AccountType[] Everyday = [AccountType.BankCurrent, AccountType.Card, AccountType.Cash];

    public async Task<(decimal Liquid, IReadOnlyList<Application.Reports.CashFlowHistory> Flows)> CashFlowAsync(OwnerFilter filter, DateOnly month, int months, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var currency = baseCurrency?.Value ?? Currency.Eur;
        var accounts = await db.Accounts.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        var liquid = accounts
            .Where(a => !a.IsArchived && !a.IsEmergencyFund && Everyday.Contains(a.Type) && a.Currency == currency && filter.Matches(a.Owner))
            .ToDictionary(a => a.Id);
        if (liquid.Count == 0)
        {
            return (0m, []);
        }

        var ids = liquid.Keys.ToList();
        var transactions = await db.Transactions.AsNoTracking()
            .Where(t => ids.Contains(t.AccountId) || (t.TargetAccountId != null && ids.Contains(t.TargetAccountId.Value)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var all = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        var categories = all.Values.ToDictionary(c => c.Id, c => c.ParentId is { } p && all.TryGetValue(p, out var parent) ? $"{parent.Name} · {c.Name}" : c.Name);
        var liquidNow = liquid.Values.Sum(a => BalanceCalculator.BalanceOf(a, transactions).Amount);

        var first = month.AddMonths(-months);
        var flows = new Dictionary<string, decimal[]>(StringComparer.Ordinal);
        foreach (var t in transactions)
        {
            var day = DateOnly.FromDateTime(t.OccurredAt.LocalDateTime);
            var slot = ((day.Year - first.Year) * 12) + day.Month - first.Month; // 0..months-1 past, months = this month
            if (slot < 0 || slot > months || t.Kind == TransactionKind.BalanceAdjustment)
            {
                continue;
            }

            var effect = new[] { t.AccountId, t.TargetAccountId }
                .OfType<Guid>()
                .Where(liquid.ContainsKey)
                .Select(t.EffectOn)
                .Where(m => m.Currency == currency)
                .Sum(m => m.Amount);
            if (effect == 0m)
            {
                continue; // between two everyday accounts
            }

            var name = t.Kind == TransactionKind.Transfer
                ? liquid.ContainsKey(t.AccountId) ? "→ " + names.GetValueOrDefault(t.TargetAccountId ?? Guid.Empty, "?") : "← " + names.GetValueOrDefault(t.AccountId, "?")
                : t.CategoryId is { } c ? categories.GetValueOrDefault(c, "Без категория") : "Без категория";
            if (!flows.TryGetValue(name, out var slots))
            {
                flows[name] = slots = new decimal[months + 1];
            }

            slots[slot] += effect;
        }

        return (liquidNow, [.. flows.Select(f => new Application.Reports.CashFlowHistory(f.Key, f.Value[..months], f.Value[months]))]);
    }

    public async Task<IReadOnlyList<AccountBalance>> GetBalancesAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var accounts = (await db.Accounts.AsNoTracking().Where(a => !a.IsArchived).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(a => filter.Matches(a.Owner))
            .ToList();
        var transactions = await db.Transactions.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var instruments = await db.Instruments.AsNoTracking().ToDictionaryAsync(i => i.Id, cancellationToken).ConfigureAwait(false);
        var holdings = (await db.Holdings.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(h => instruments.ContainsKey(h.InstrumentId))
            .ToLookup(h => h.AccountId);

        return accounts
            .Select(a =>
            {
                // Positions count in the account's currency only; other currencies are not converted here.
                var held = holdings[a.Id].Where(h => instruments[h.InstrumentId].Currency == a.Currency).ToList();
                return new AccountBalance(
                    a.Id, a.Name, a.Type.ToString(), a.Currency.Code, BalanceCalculator.BalanceOf(a, transactions).Amount,
                    a.IsEmergencyFund, a.IsLiability, a.Owner.MemberId,
                    held.Sum(h => h.CostBasis(a.Currency).Amount),
                    held.Sum(h => h.Quantity * LastKnownPrice(h, instruments[h.InstrumentId])),
                    a.InterestRate,
                    held.Where(h => instruments[h.InstrumentId].Type is Domain.Investments.InstrumentType.PhysicalGold or Domain.Investments.InstrumentType.PhysicalSilver).Sum(h => h.Quantity * LastKnownPrice(h, instruments[h.InstrumentId])));
            })
            .OrderBy(a => a.Type)
            .ThenBy(a => a.Name)
            .ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> MonthlyPaceAsync(DateOnly today, int months, CancellationToken cancellationToken)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => !a.IsArchived).ToListAsync(cancellationToken).ConfigureAwait(false);
        var transactions = await db.Transactions.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var since = new DateTimeOffset(today.AddMonths(-months).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var before = transactions.Where(t => t.OccurredAt < since).ToList();
        return accounts.ToDictionary(
            a => a.Id,
            a => decimal.Round((BalanceCalculator.BalanceOf(a, transactions).Amount - BalanceCalculator.BalanceOf(a, before).Amount) / months, 2));
    }

    /// <summary>The last live price seen, else the price of the latest trade.</summary>
    private static decimal LastKnownPrice(Domain.Investments.Holding h, Domain.Investments.Instrument i) =>
        i.LastPrice ?? h.Lots.OrderBy(l => l.TradedAt).LastOrDefault()?.UnitPrice ?? 0m;
}

internal sealed class EfLookupQueries(FinanceDbContext db) : ILookupQueries
{
    public async Task<IReadOnlyList<Application.Transactions.NoteSuggestion>> NoteSuggestionsAsync(CancellationToken cancellationToken) =>
        Application.Transactions.NoteSuggestions.FromHistory(
            (await db.Transactions.AsNoTracking().Where(t => t.Note != null && t.Note != "")
                .Select(t => new { t.Note, t.Kind, t.CategoryId, t.OccurredAt })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(t => (t.Note, t.Kind, t.CategoryId, t.OccurredAt)));

    /// <summary>
    /// The accounts to choose from. A name several people use (each their own „Кеш“) is shown with whose it is -
    /// „Кеш · Мария“ - so the right one is picked.
    /// </summary>
    public async Task<IReadOnlyList<AccountOption>> AccountsAsync(CancellationToken cancellationToken)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => !a.IsArchived).ToListAsync(cancellationToken).ConfigureAwait(false);
        var shared = accounts.GroupBy(a => a.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var members = shared.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Members.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.Name, cancellationToken).ConfigureAwait(false);
        return accounts
            .OrderBy(a => a.Type).ThenBy(a => a.Name)
            .Select(a => new AccountOption(a.Id, shared.Contains(a.Name.Trim()) ? $"{a.Name} · {(a.Owner.MemberId is { } m ? members.GetValueOrDefault(m, "?") : "Общи")}" : a.Name, a.Currency.Code, a.Type.ToString(), a.Owner.MemberId))
            .ToList();
    }

    public async Task<IReadOnlyList<CategoryOption>> CategoriesAsync(CancellationToken cancellationToken)
    {
        var all = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        return all.Values
            .OrderBy(c => c.Name)
            .Select(c => new CategoryOption(c.Id, c.Name, c.ParentId, c.Kind, CategoryLook.Of(c, c.ParentId is { } p ? all.GetValueOrDefault(p) : null), c.Icon, c.Color, c.BudgetGroup))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CategoryUsageAsync(CancellationToken cancellationToken) =>
        await db.Transactions.AsNoTracking()
            .Where(t => t.CategoryId != null)
            .GroupBy(t => t.CategoryId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<MemberOption>> MembersAsync(CancellationToken cancellationToken) =>
        (await db.Members.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
            .OrderBy(m => m.Role).ThenBy(m => m.Name)
            .Select(m => new MemberOption(m.Id, m.Name, m.Role))
            .ToList();
}
