using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.Pensions;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Domain.SinkingFunds;
using FamilyFinance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Persistence;

internal sealed class AccountRepository(FinanceDbContext db) : IAccountRepository
{
    public async Task<IReadOnlyList<Account>> ListAsync(CancellationToken cancellationToken) =>
        await db.Accounts.OrderBy(a => a.Name).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Accounts.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public void Add(Account account) => db.Accounts.Add(account);

    public void Remove(Account account) => db.Accounts.Remove(account);
}

internal sealed class CategoryRepository(FinanceDbContext db) : ICategoryRepository
{
    public async Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken) =>
        await db.Categories.OrderBy(c => c.Name).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Category?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Categories.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public void Add(Category category) => db.Categories.Add(category);

    public void Remove(Category category) => db.Categories.Remove(category);
}

internal sealed class TransactionRepository(FinanceDbContext db) : ITransactionRepository
{
    public async Task<IReadOnlySet<string>> ExternalReferencesAsync(string prefix, CancellationToken cancellationToken)
    {
        var references = await db.Transactions
            .Where(t => t.ExternalReference != null && t.ExternalReference.StartsWith(prefix))
            .Select(t => t.ExternalReference!)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return references.ToHashSet(StringComparer.Ordinal);
    }

    public async Task<Transaction?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Transactions.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public Task<Transaction?> FeeOfAsync(Guid transferId, CancellationToken cancellationToken) =>
        db.Transactions.FirstOrDefaultAsync(t => t.FeeForId == transferId, cancellationToken);

    public async Task<decimal?> LastFeeAsync(Guid fromAccountId, Guid toAccountId, CancellationToken cancellationToken)
    {
        var fees = await (from fee in db.Transactions
                          join transfer in db.Transactions on fee.FeeForId equals transfer.Id
                          where transfer.AccountId == fromAccountId && transfer.TargetAccountId == toAccountId
                          select new { transfer.OccurredAt, fee.Amount.Amount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return fees.Count == 0 ? null : Math.Abs(fees.MaxBy(f => f.OccurredAt)!.Amount);
    }

    public async Task<IReadOnlyList<Transaction>> ForAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Transactions.Where(t => t.AccountId == accountId || t.TargetAccountId == accountId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Transaction>> OnAccountBetweenAsync(Guid accountId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken) =>
        (await db.Transactions.AsNoTracking()
            .Where(t => t.AccountId == accountId && t.OccurredAt >= since - MaxOffset && t.OccurredAt < until + MaxOffset)
            .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(t => t.OccurredAt >= since && t.OccurredAt < until)
            .ToList();

    /// <summary>
    /// The stored value orders by local time, not by the moment (DateTimeOffsetToBinaryConverter), so the database is
    /// asked for a range wide enough for any time zone and the exact one is picked here.
    /// </summary>
    private static readonly TimeSpan MaxOffset = TimeSpan.FromHours(14);

    public async Task<IReadOnlyList<Transaction>> ListSharedAsync(CancellationToken cancellationToken) =>
        await db.Transactions.Where(t => t.Owner.MemberId == null).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Transaction>> ListExpensesAsync(CancellationToken cancellationToken) =>
        await db.Transactions.Where(t => t.Kind == TransactionKind.Expense).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Transaction>> PayingReceiptAsync(Guid receiptId, CancellationToken cancellationToken) =>
        await db.Transactions.Where(t => t.ReceiptId == receiptId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Transaction>> ListIncomesAsync(CancellationToken cancellationToken) =>
        await db.Transactions.Where(t => t.Kind == TransactionKind.Income).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Transaction>> WithCategoryAsync(Guid categoryId, CancellationToken cancellationToken) =>
        await db.Transactions.Where(t => t.CategoryId == categoryId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Transaction>> InSplitGroupAsync(Guid splitGroupId, CancellationToken cancellationToken) =>
        await db.Transactions.Where(t => t.SplitGroupId == splitGroupId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<bool> NoneAsync(CancellationToken cancellationToken) =>
        !await db.Transactions.AnyAsync(cancellationToken).ConfigureAwait(false);

    // Money is a complex property, so the currency and the missing base amount are checked in memory; the data is small.
    public async Task<IReadOnlyList<Transaction>> WithoutBaseAmountAsync(Currency currency, CancellationToken cancellationToken) =>
        (await db.Transactions.ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(t => t.Amount.Currency == currency && t.AmountInBaseCurrency is null)
            .ToList();

    public void Add(Transaction transaction) => db.Transactions.Add(transaction);

    public void Remove(Transaction transaction) => db.Transactions.Remove(transaction);
}

internal sealed class MemberRepository(FinanceDbContext db) : IMemberRepository
{
    public async Task<IReadOnlyList<Member>> ListAsync(CancellationToken cancellationToken) =>
        await db.Members.ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Member member) => db.Members.Add(member);

    public void Remove(Member member) => db.Members.Remove(member);
}

internal sealed class ScheduledPaymentRepository(FinanceDbContext db) : IScheduledPaymentRepository
{
    public async Task<IReadOnlyList<ScheduledPayment>> ListAsync(CancellationToken cancellationToken) =>
        await db.ScheduledPayments.ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<ScheduledPayment?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ScheduledPayments.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public void Add(ScheduledPayment payment) => db.ScheduledPayments.Add(payment);

    public void Remove(ScheduledPayment payment) => db.ScheduledPayments.Remove(payment);
}

internal sealed class PayslipRepository(FinanceDbContext db) : IPayslipRepository
{
    public async Task<IReadOnlyList<Payslip>> ListAsync(CancellationToken cancellationToken) =>
        await db.Payslips.OrderBy(p => p.Year).ThenBy(p => p.Month).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Payslip?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Payslips.FirstOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);

    public void Add(Payslip payslip) => db.Payslips.Add(payslip);

    public void Remove(Payslip payslip) => db.Payslips.Remove(payslip);
}

internal sealed class IncomeSourceRepository(FinanceDbContext db) : IIncomeSourceRepository
{
    public async Task<IReadOnlyList<IncomeSource>> ListAsync(CancellationToken cancellationToken) =>
        await db.IncomeSources.OrderBy(i => i.Name).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IncomeSource?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.IncomeSources.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public void Add(IncomeSource source) => db.IncomeSources.Add(source);

    public void Remove(IncomeSource source) => db.IncomeSources.Remove(source);
}

internal sealed class PensionProfileRepository(FinanceDbContext db) : IPensionProfileRepository
{
    public async Task<IReadOnlyList<PensionProfile>> ListAsync(CancellationToken cancellationToken) =>
        await db.PensionProfiles.ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<PensionProfile?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.PensionProfiles.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public void Add(PensionProfile profile) => db.PensionProfiles.Add(profile);

    public void Remove(PensionProfile profile) => db.PensionProfiles.Remove(profile);
}

internal sealed class InsurancePolicyRepository(FinanceDbContext db) : IInsurancePolicyRepository
{
    public async Task<IReadOnlyList<InsurancePolicy>> ListAsync(CancellationToken cancellationToken) =>
        await db.InsurancePolicies.OrderBy(p => p.Start).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<InsurancePolicy?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.InsurancePolicies.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public void Add(InsurancePolicy policy) => db.InsurancePolicies.Add(policy);

    public void Remove(InsurancePolicy policy) => db.InsurancePolicies.Remove(policy);
}

internal sealed class ReceiptRepository(FinanceDbContext db) : IReceiptRepository
{
    public async Task<IReadOnlySet<string>> ImageReferencesAsync(CancellationToken cancellationToken) =>
        (await db.Receipts.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
            .SelectMany(r => r.Images)
            .ToHashSet(StringComparer.Ordinal);

    public async Task<Receipt?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Receipts.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Receipt>> WithLinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken) =>
        await db.Receipts.Include(r => r.Lines).Where(r => r.Lines.Any(l => lineIds.Contains(l.Id))).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Receipt>> WithProductAsync(Guid productId, CancellationToken cancellationToken) =>
        await db.Receipts.Include(r => r.Lines).Where(r => r.Lines.Any(l => l.ProductId == productId)).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Receipt>> WithMerchantsAsync(IReadOnlyCollection<Guid> merchantIds, CancellationToken cancellationToken) =>
        await db.Receipts.Where(r => r.MerchantId != null && merchantIds.Contains(r.MerchantId.Value)).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Receipt receipt) => db.Receipts.Add(receipt);

    public void Remove(Receipt receipt) => db.Receipts.Remove(receipt);
}

internal sealed class ProductRepository(FinanceDbContext db) : IProductRepository
{
    public async Task<IReadOnlyList<Product>> ListAsync(CancellationToken cancellationToken) =>
        await db.Products.ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Product product) => db.Products.Add(product);

    public void Remove(Product product) => db.Products.Remove(product);
}

internal sealed class ProductGroupRepository(FinanceDbContext db) : IProductGroupRepository
{
    public async Task<IReadOnlyList<ProductGroup>> ListAsync(CancellationToken cancellationToken) =>
        await db.ProductGroups.ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(ProductGroup group) => db.ProductGroups.Add(group);

    public void Remove(ProductGroup group) => db.ProductGroups.Remove(group);
}

internal sealed class MerchantRepository(FinanceDbContext db) : IMerchantRepository
{
    public async Task<IReadOnlyList<Merchant>> ListAsync(CancellationToken cancellationToken) =>
        await db.Merchants.ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Merchant>> WithDefaultCategoryAsync(Guid categoryId, CancellationToken cancellationToken) =>
        await db.Merchants.Where(m => m.DefaultCategoryId == categoryId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Merchant merchant) => db.Merchants.Add(merchant);

    public void Remove(Merchant merchant) => db.Merchants.Remove(merchant);
}

internal sealed class AttachmentOrientationRepository(FinanceDbContext db) : IAttachmentOrientationRepository
{
    public async Task<IReadOnlyDictionary<string, int>> DegreesAsync(IEnumerable<string> keys, CancellationToken cancellationToken)
    {
        var wanted = keys.ToList();
        return await db.AttachmentOrientations.AsNoTracking()
            .Where(a => wanted.Contains(a.Key))
            .ToDictionaryAsync(a => a.Key, a => a.Degrees, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<Domain.Attachments.AttachmentOrientation?> GetAsync(string key, CancellationToken cancellationToken) =>
        await db.AttachmentOrientations.FindAsync([key], cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Attachments.AttachmentOrientation orientation) => db.AttachmentOrientations.Add(orientation);
}

internal sealed class InstrumentRepository(FinanceDbContext db) : IInstrumentRepository
{
    public async Task<IReadOnlyList<Domain.Investments.Instrument>> ListAsync(CancellationToken cancellationToken) =>
        await db.Instruments.ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Domain.Investments.Instrument?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Instruments.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public async Task<Domain.Investments.Instrument?> FindBySymbolAsync(string quoteSymbol, CancellationToken cancellationToken) =>
        await db.Instruments.FirstOrDefaultAsync(i => i.QuoteSymbol == quoteSymbol, cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Investments.Instrument instrument) => db.Instruments.Add(instrument);
}

internal sealed class HoldingRepository(FinanceDbContext db) : IHoldingRepository
{
    public async Task<IReadOnlyList<Domain.Investments.Holding>> ListAsync(CancellationToken cancellationToken) =>
        await db.Holdings.ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Domain.Investments.Holding?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Holdings.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public async Task<Domain.Investments.Holding?> FindAsync(Guid accountId, Guid instrumentId, CancellationToken cancellationToken) =>
        await db.Holdings.FirstOrDefaultAsync(h => h.AccountId == accountId && h.InstrumentId == instrumentId, cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Investments.Holding holding) => db.Holdings.Add(holding);

    public void Remove(Domain.Investments.Holding holding) => db.Holdings.Remove(holding);
}

internal sealed class BudgetRepository(FinanceDbContext db) : IBudgetRepository
{
    public async Task<Domain.Budgets.MonthlyBudget?> FindAsync(int year, int month, CancellationToken cancellationToken) =>
        await db.Budgets.FirstOrDefaultAsync(b => b.Year == year && b.Month == month, cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Budgets.MonthlyBudget budget) => db.Budgets.Add(budget);
}

internal sealed class PersonalAssetRepository(FinanceDbContext db) : IPersonalAssetRepository
{
    public async Task<IReadOnlyList<Domain.Assets.PersonalAsset>> ListAsync(CancellationToken cancellationToken) =>
        await db.PersonalAssets.ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Domain.Assets.PersonalAsset?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.PersonalAssets.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Assets.PersonalAsset asset) => db.PersonalAssets.Add(asset);

    public void Remove(Domain.Assets.PersonalAsset asset) => db.PersonalAssets.Remove(asset);
}

internal sealed class ImportProfileRepository(FinanceDbContext db) : IImportProfileRepository
{
    public async Task<IReadOnlyList<Domain.BankFiles.ImportProfile>> ListAsync(CancellationToken cancellationToken) =>
        await db.ImportProfiles.ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Domain.BankFiles.ImportProfile profile) => db.ImportProfiles.Add(profile);
}

internal sealed class HouseholdSettingsRepository(FinanceDbContext db) : Application.Currencies.IHouseholdSettingsRepository
{
    public Task<Domain.Household.HouseholdSettings?> GetAsync(CancellationToken cancellationToken) =>
        db.HouseholdSettings.FirstOrDefaultAsync(cancellationToken);

    public void Add(Domain.Household.HouseholdSettings settings) => db.HouseholdSettings.Add(settings);
}

internal sealed class StatutoryRatesRepository(FinanceDbContext db) : Application.Law.IStatutoryRatesRepository
{
    public async Task<IReadOnlyList<Domain.Law.StatutoryRates>> ListAsync(CancellationToken cancellationToken) =>
        await db.StatutoryRates.ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Law.StatutoryRates rates) => db.StatutoryRates.Add(rates);

    public void Remove(Domain.Law.StatutoryRates rates) => db.StatutoryRates.Remove(rates);
}

internal sealed class CurrencyRateRepository(FinanceDbContext db) : ICurrencyRateRepository
{
    public async Task<IReadOnlyList<Domain.Currencies.CurrencyRate>> ListAsync(CancellationToken cancellationToken) =>
        await db.CurrencyRates.ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Currencies.CurrencyRate rate) => db.CurrencyRates.Add(rate);

    public void Remove(Domain.Currencies.CurrencyRate rate) => db.CurrencyRates.Remove(rate);
}

internal sealed class ShoppingListRepository(FinanceDbContext db) : IShoppingListRepository
{
    public async Task<IReadOnlyList<Domain.Shopping.ShoppingList>> ListAsync(CancellationToken cancellationToken) =>
        await db.ShoppingLists.Include(l => l.Items).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Domain.Shopping.ShoppingList?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ShoppingLists.Include(l => l.Items).FirstOrDefaultAsync(l => l.Id == id, cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Shopping.ShoppingList list) => db.ShoppingLists.Add(list);

    public void Remove(Domain.Shopping.ShoppingList list) => db.ShoppingLists.Remove(list);
}

internal sealed class ShoppingGroupRepository(FinanceDbContext db) : IShoppingGroupRepository
{
    public async Task<IReadOnlyList<Domain.Shopping.ShoppingGroup>> ListAsync(CancellationToken cancellationToken) =>
        await db.Set<Domain.Shopping.ShoppingGroup>().OrderBy(g => g.Order).ThenBy(g => g.Name).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Shopping.ShoppingGroup group) => db.Add(group);

    public void Remove(Domain.Shopping.ShoppingGroup group) => db.Remove(group);

    public async Task<Domain.Shopping.ShoppingGroupChoice?> ChoiceAsync(string key, CancellationToken cancellationToken) =>
        await db.Set<Domain.Shopping.ShoppingGroupChoice>().FirstOrDefaultAsync(c => c.Key == key, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Domain.Shopping.ShoppingGroupChoice>> ChoicesInAsync(Guid groupId, CancellationToken cancellationToken) =>
        await db.Set<Domain.Shopping.ShoppingGroupChoice>().Where(c => c.GroupId == groupId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Shopping.ShoppingGroupChoice choice) => db.Add(choice);

    public void Remove(Domain.Shopping.ShoppingGroupChoice choice) => db.Remove(choice);
}

internal sealed class MonthlyReviewRepository(FinanceDbContext db) : IMonthlyReviewRepository
{
    public async Task<Domain.Reviews.MonthlyReview?> GetAsync(DateOnly month, CancellationToken cancellationToken) =>
        await db.MonthlyReviews.Where(r => r.Month == month).OrderBy(r => r.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Domain.Reviews.MonthlyReview>> BeforeAsync(DateOnly month, int count, CancellationToken cancellationToken) =>
        await db.MonthlyReviews.AsNoTracking().Where(r => r.Month < month).OrderByDescending(r => r.Month).Take(count).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Reviews.MonthlyReview review) => db.MonthlyReviews.Add(review);
}

internal sealed class PrincipleRepository(FinanceDbContext db) : IPrincipleRepository
{
    public async Task<IReadOnlyList<Domain.Reviews.Principle>> ListAsync(CancellationToken cancellationToken) =>
        (await db.Principles.ToListAsync(cancellationToken).ConfigureAwait(false)).OrderBy(p => p.CreatedAt).ToList();

    public async Task<Domain.Reviews.Principle?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Principles.FirstOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Reviews.Principle principle) => db.Principles.Add(principle);
}

internal sealed class GoalRepository(FinanceDbContext db) : IGoalRepository
{
    public async Task<IReadOnlyList<Domain.Goals.Goal>> ListAsync(CancellationToken cancellationToken) =>
        await db.Goals.ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Domain.Goals.Goal?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Goals.FirstOrDefaultAsync(g => g.Id == id, cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Goals.Goal goal) => db.Goals.Add(goal);

    public void Remove(Domain.Goals.Goal goal) => db.Goals.Remove(goal);
}

internal sealed class DividendRepository(FinanceDbContext db) : IDividendRepository
{
    public async Task<IReadOnlyList<Domain.Investments.Dividend>> ListAsync(CancellationToken cancellationToken) =>
        await db.Dividends.ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Domain.Investments.Dividend?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Dividends.FirstOrDefaultAsync(d => d.Id == id, cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Investments.Dividend dividend) => db.Dividends.Add(dividend);

    public void Remove(Domain.Investments.Dividend dividend) => db.Dividends.Remove(dividend);
}

internal sealed class AssetValuationRepository(FinanceDbContext db) : IAssetValuationRepository
{
    public async Task<IReadOnlyList<Domain.Assets.AssetValuation>> ListAsync(CancellationToken cancellationToken) =>
        await db.AssetValuations.ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Domain.Assets.AssetValuation valuation) => db.AssetValuations.Add(valuation);

    public void Remove(Domain.Assets.AssetValuation valuation) => db.AssetValuations.Remove(valuation);
}
