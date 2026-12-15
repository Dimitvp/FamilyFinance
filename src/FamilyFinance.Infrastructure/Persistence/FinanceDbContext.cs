using FamilyFinance.Domain.Attachments;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.Pensions;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Domain.SinkingFunds;
using FamilyFinance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FamilyFinance.Infrastructure.Persistence;

public sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options), IUnitOfWork
{
    public DbSet<Member> Members => Set<Member>();

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Transaction> Transactions => Set<Transaction>();

    public DbSet<ScheduledPayment> ScheduledPayments => Set<ScheduledPayment>();

    public DbSet<Payslip> Payslips => Set<Payslip>();

    public DbSet<IncomeSource> IncomeSources => Set<IncomeSource>();

    public DbSet<PensionProfile> PensionProfiles => Set<PensionProfile>();

    public DbSet<InsurancePolicy> InsurancePolicies => Set<InsurancePolicy>();

    public DbSet<Receipt> Receipts => Set<Receipt>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductGroupCategory> ProductGroupCategories => Set<ProductGroupCategory>();

    public DbSet<Merchant> Merchants => Set<Merchant>();

    public DbSet<AttachmentOrientation> AttachmentOrientations => Set<AttachmentOrientation>();

    public DbSet<Instrument> Instruments => Set<Instrument>();

    public DbSet<Holding> Holdings => Set<Holding>();

    public DbSet<Domain.Budgets.MonthlyBudget> Budgets => Set<Domain.Budgets.MonthlyBudget>();

    public DbSet<Domain.Assets.PersonalAsset> PersonalAssets => Set<Domain.Assets.PersonalAsset>();

    public DbSet<Domain.BankFiles.ImportProfile> ImportProfiles => Set<Domain.BankFiles.ImportProfile>();

    public DbSet<Domain.Currencies.CurrencyRate> CurrencyRates => Set<Domain.Currencies.CurrencyRate>();

    public DbSet<Domain.Law.StatutoryRates> StatutoryRates => Set<Domain.Law.StatutoryRates>();

    public DbSet<Domain.Household.HouseholdSettings> HouseholdSettings => Set<Domain.Household.HouseholdSettings>();

    public DbSet<Domain.Shopping.ShoppingList> ShoppingLists => Set<Domain.Shopping.ShoppingList>();

    public DbSet<Domain.Reviews.MonthlyReview> MonthlyReviews => Set<Domain.Reviews.MonthlyReview>();

    public DbSet<Domain.Reviews.Principle> Principles => Set<Domain.Reviews.Principle>();

    public DbSet<Domain.Goals.Goal> Goals => Set<Domain.Goals.Goal>();

    public DbSet<Domain.Investments.Dividend> Dividends => Set<Domain.Investments.Dividend>();

    public DbSet<Domain.Assets.AssetValuation> AssetValuations => Set<Domain.Assets.AssetValuation>();

    /// <remarks>
    /// A second record where only one may be (the same name, the same date…) is told to the person like any other rule,
    /// instead of reaching the screen as a database error. Other database errors stay what they are.
    /// </remarks>
    async Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex))
        {
            throw new DomainException("Вече има такъв запис (същото име или същата стойност). Промени го и опитай пак.", ex);
        }
    }

    /// <summary>SQLite's "UNIQUE constraint failed" (2067) or "PRIMARY KEY must be unique" (1555).</summary>
    internal static bool IsDuplicate(DbUpdateException ex) =>
        ex.InnerException is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 2067 or 1555 };

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<Currency>().HaveConversion<CurrencyConverter>().HaveMaxLength(3);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 4);

        // SQLite cannot order by DateTimeOffset; store it as UTC ticks + offset-free text-free long.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceDbContext).Assembly);
    }

    private sealed class CurrencyConverter() : ValueConverter<Currency, string>(c => c.Code, code => new Currency(code));
}
