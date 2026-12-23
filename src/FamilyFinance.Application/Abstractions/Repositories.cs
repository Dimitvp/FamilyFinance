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

namespace FamilyFinance.Application.Abstractions;

public interface IAccountRepository
{
    Task<IReadOnlyList<Account>> ListAsync(CancellationToken cancellationToken);

    Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(Account account);

    void Remove(Account account);
}

public interface ICategoryRepository
{
    Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken);

    Task<Category?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(Category category);

    void Remove(Category category);
}

public interface ITransactionRepository
{
    /// <summary>External references already imported, so a re-import skips them.</summary>
    Task<IReadOnlySet<string>> ExternalReferencesAsync(string prefix, CancellationToken cancellationToken);

    Task<Transaction?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Transaction>> ForAccountAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>What was paid from (or into) the account from <paramref name="since"/> up to, not including, <paramref name="until"/>.</summary>
    Task<IReadOnlyList<Transaction>> OnAccountBetweenAsync(Guid accountId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken);

    Task<IReadOnlyList<Transaction>> ListSharedAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Transaction>> ListExpensesAsync(CancellationToken cancellationToken);

    /// <summary>The expenses a receipt is attached to.</summary>
    Task<IReadOnlyList<Transaction>> PayingReceiptAsync(Guid receiptId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Transaction>> ListIncomesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Transaction>> WithCategoryAsync(Guid categoryId, CancellationToken cancellationToken);

    /// <summary>All parts of a split payment (tracked).</summary>
    Task<IReadOnlyList<Transaction>> InSplitGroupAsync(Guid splitGroupId, CancellationToken cancellationToken);

    /// <summary>True while nothing has been entered or imported yet.</summary>
    Task<bool> NoneAsync(CancellationToken cancellationToken);

    /// <summary>The fee charged for a transfer (tracked), if one was entered.</summary>
    Task<Transaction?> FeeOfAsync(Guid transferId, CancellationToken cancellationToken);

    /// <summary>The fee of the latest transfer between these two accounts, to suggest it again.</summary>
    Task<decimal?> LastFeeAsync(Guid fromAccountId, Guid toAccountId, CancellationToken cancellationToken);

    /// <summary>Transactions in the currency that have no base-currency amount yet (tracked, so they can be filled in).</summary>
    Task<IReadOnlyList<Transaction>> WithoutBaseAmountAsync(Currency currency, CancellationToken cancellationToken);

    void Add(Transaction transaction);

    void Remove(Transaction transaction);
}

public interface IMemberRepository
{
    Task<IReadOnlyList<Member>> ListAsync(CancellationToken cancellationToken);

    void Add(Member member);

    void Remove(Member member);
}

public interface IScheduledPaymentRepository
{
    Task<IReadOnlyList<ScheduledPayment>> ListAsync(CancellationToken cancellationToken);

    Task<ScheduledPayment?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(ScheduledPayment payment);

    void Remove(ScheduledPayment payment);
}

public interface IPayslipRepository
{
    Task<IReadOnlyList<Payslip>> ListAsync(CancellationToken cancellationToken);

    Task<Payslip?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(Payslip payslip);

    void Remove(Payslip payslip);
}

public interface IIncomeSourceRepository
{
    Task<IReadOnlyList<IncomeSource>> ListAsync(CancellationToken cancellationToken);

    Task<IncomeSource?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(IncomeSource source);

    void Remove(IncomeSource source);
}

public interface IPensionProfileRepository
{
    Task<IReadOnlyList<PensionProfile>> ListAsync(CancellationToken cancellationToken);

    Task<PensionProfile?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(PensionProfile profile);

    void Remove(PensionProfile profile);
}

public interface IInsurancePolicyRepository
{
    Task<IReadOnlyList<InsurancePolicy>> ListAsync(CancellationToken cancellationToken);

    Task<InsurancePolicy?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(InsurancePolicy policy);

    void Remove(InsurancePolicy policy);
}

public interface IReceiptRepository
{
    /// <summary>Photo references of all imported receipts, so a re-import skips them.</summary>
    Task<IReadOnlySet<string>> ImageReferencesAsync(CancellationToken cancellationToken);

    Task<Receipt?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Receipts with at least one of the given lines, lines included.</summary>
    Task<IReadOnlyList<Receipt>> WithLinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken);

    /// <summary>Receipts with a line counted as the product, lines included.</summary>
    Task<IReadOnlyList<Receipt>> WithProductAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>Receipts from any of the given merchants, without their lines.</summary>
    Task<IReadOnlyList<Receipt>> WithMerchantsAsync(IReadOnlyCollection<Guid> merchantIds, CancellationToken cancellationToken);

    void Add(Receipt receipt);

    void Remove(Receipt receipt);
}

public interface IProductRepository
{
    Task<IReadOnlyList<Product>> ListAsync(CancellationToken cancellationToken);

    void Add(Product product);

    void Remove(Product product);
}

/// <summary>The named product groups and the budget category each counts in (<see cref="ProductGroup"/>).</summary>
public interface IProductGroupRepository
{
    Task<IReadOnlyList<ProductGroup>> ListAsync(CancellationToken cancellationToken);

    void Add(ProductGroup group);

    void Remove(ProductGroup group);
}

public interface IMerchantRepository
{
    Task<IReadOnlyList<Merchant>> ListAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Merchant>> WithDefaultCategoryAsync(Guid categoryId, CancellationToken cancellationToken);

    void Add(Merchant merchant);

    void Remove(Merchant merchant);
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Raised when a requested record does not exist (deleted on another device, stale UI).</summary>
public sealed class NotFoundException(string what, Guid id) : Exception($"{what} {id} was not found.");

public interface IAttachmentOrientationRepository
{
    /// <summary>Saved turns by attachment key; keys never turned are absent.</summary>
    Task<IReadOnlyDictionary<string, int>> DegreesAsync(IEnumerable<string> keys, CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Attachments.AttachmentOrientation?> GetAsync(string key, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Attachments.AttachmentOrientation orientation);
}

public interface IInstrumentRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.Investments.Instrument>> ListAsync(CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Investments.Instrument?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Investments.Instrument?> FindBySymbolAsync(string quoteSymbol, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Investments.Instrument instrument);
}

public interface IHoldingRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.Investments.Holding>> ListAsync(CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Investments.Holding?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Investments.Holding?> FindAsync(Guid accountId, Guid instrumentId, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Investments.Holding holding);

    void Remove(FamilyFinance.Domain.Investments.Holding holding);
}

public interface IBudgetRepository
{
    Task<FamilyFinance.Domain.Budgets.MonthlyBudget?> FindAsync(int year, int month, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Budgets.MonthlyBudget budget);
}

public interface IPersonalAssetRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.Assets.PersonalAsset>> ListAsync(CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Assets.PersonalAsset?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Assets.PersonalAsset asset);

    void Remove(FamilyFinance.Domain.Assets.PersonalAsset asset);
}

/// <summary>The bank table layouts the user set up, recognised by their header on the next import.</summary>
public interface IImportProfileRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.BankFiles.ImportProfile>> ListAsync(CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.BankFiles.ImportProfile profile);
}

public interface ICurrencyRateRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.Currencies.CurrencyRate>> ListAsync(CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Currencies.CurrencyRate rate);

    void Remove(FamilyFinance.Domain.Currencies.CurrencyRate rate);
}

public interface IShoppingListRepository
{
    /// <summary>All lists with their items.</summary>
    Task<IReadOnlyList<FamilyFinance.Domain.Shopping.ShoppingList>> ListAsync(CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Shopping.ShoppingList?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Shopping.ShoppingList list);

    void Remove(FamilyFinance.Domain.Shopping.ShoppingList list);
}

/// <summary>The parts of the shop and which group each thing to buy went in.</summary>
public interface IShoppingGroupRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.Shopping.ShoppingGroup>> ListAsync(CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Shopping.ShoppingGroup group);

    void Remove(FamilyFinance.Domain.Shopping.ShoppingGroup group);

    /// <summary>The group remembered for a thing, by <see cref="FamilyFinance.Domain.Shopping.ShoppingGroupChoice.KeyOf"/>.</summary>
    Task<FamilyFinance.Domain.Shopping.ShoppingGroupChoice?> ChoiceAsync(string key, CancellationToken cancellationToken);

    Task<IReadOnlyList<FamilyFinance.Domain.Shopping.ShoppingGroupChoice>> ChoicesInAsync(Guid groupId, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Shopping.ShoppingGroupChoice choice);

    void Remove(FamilyFinance.Domain.Shopping.ShoppingGroupChoice choice);
}

public interface IMonthlyReviewRepository
{
    /// <summary>The review of the month starting on <paramref name="month"/>, if one was written.</summary>
    Task<FamilyFinance.Domain.Reviews.MonthlyReview?> GetAsync(DateOnly month, CancellationToken cancellationToken);

    /// <summary>The written reviews before <paramref name="month"/>, newest first.</summary>
    Task<IReadOnlyList<FamilyFinance.Domain.Reviews.MonthlyReview>> BeforeAsync(DateOnly month, int count, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Reviews.MonthlyReview review);
}

public interface IPrincipleRepository
{
    /// <summary>All principles, retired ones too, oldest first.</summary>
    Task<IReadOnlyList<FamilyFinance.Domain.Reviews.Principle>> ListAsync(CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Reviews.Principle?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Reviews.Principle principle);
}

public interface IGoalRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.Goals.Goal>> ListAsync(CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Goals.Goal?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Goals.Goal goal);

    void Remove(FamilyFinance.Domain.Goals.Goal goal);
}

public interface IDividendRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.Investments.Dividend>> ListAsync(CancellationToken cancellationToken);

    Task<FamilyFinance.Domain.Investments.Dividend?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Investments.Dividend dividend);

    void Remove(FamilyFinance.Domain.Investments.Dividend dividend);
}

public interface IAssetValuationRepository
{
    Task<IReadOnlyList<FamilyFinance.Domain.Assets.AssetValuation>> ListAsync(CancellationToken cancellationToken);

    void Add(FamilyFinance.Domain.Assets.AssetValuation valuation);

    void Remove(FamilyFinance.Domain.Assets.AssetValuation valuation);
}
