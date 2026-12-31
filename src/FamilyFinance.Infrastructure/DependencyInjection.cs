using Microsoft.Extensions.DependencyInjection.Extensions;
using PriceTicker.Infrastructure.DependencyInjection;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Pensions;
using FamilyFinance.Application.Insurance;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Setup;
using FamilyFinance.Application.SinkingFunds;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.SinkingFunds;
using FamilyFinance.Application.Import;
using FamilyFinance.Application.Queries;
using FamilyFinance.Infrastructure.Import;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Infrastructure;

public enum DatabaseProvider
{
    Sqlite,
    PostgreSql,
}

public static class DependencyInjection
{
    /// <summary>One connection pool for the AI services; a photo can take a while to read.</summary>
    private static readonly Lazy<HttpClient> AiHttp = new(() => new HttpClient { Timeout = TimeSpan.FromMinutes(2) });

    /// <summary>Tickers Money Manager used as pseudo-accounts for investments.</summary>
    private static readonly string[] KnownInstrumentTickers = ["VWCE", "IWDA", "EUNL", "CSPX", "SXR8", "VUAA", "SPYL", "XSX6", "LYP6", "EXSA", "SMH", "ISPY", "DEFS", "EIMI", "4GLD"];

    /// <param name="attachmentsFolder">Where attached photos and documents are kept.</param>
    /// <param name="readOnlyAttachmentsFolder">A trial copy's fallback for photos it lacks: the real app's folder, only read.</param>
    public static IServiceCollection AddFamilyFinanceInfrastructure(this IServiceCollection services, DatabaseProvider provider, string connectionString, string attachmentsFolder, string? readOnlyAttachmentsFolder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentsFolder);

        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContext<FinanceDbContext>((sp, options) =>
        {
            _ = provider switch
            {
                DatabaseProvider.Sqlite => options.UseSqlite(connectionString),
                DatabaseProvider.PostgreSql => options.UseNpgsql(connectionString),
                _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported database provider."),
            };
            options.AddInterceptors(sp.GetServices<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor>());
        });

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<FinanceDbContext>());
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<IMemberRepository, MemberRepository>();
        services.AddScoped<IScheduledPaymentRepository, ScheduledPaymentRepository>();
        services.AddScoped<IPayslipRepository, PayslipRepository>();
        services.AddScoped<IPayrollService, PayrollService>();
        services.AddScoped<IIncomeSourceRepository, IncomeSourceRepository>();
        services.AddScoped<IIncomeSourceService, IncomeSourceService>();
        services.AddScoped<IPensionProfileRepository, PensionProfileRepository>();
        services.AddScoped<IPensionService, PensionService>();
        services.AddScoped<IInsurancePolicyRepository, InsurancePolicyRepository>();
        services.AddScoped<IInsuranceService, InsuranceService>();
        services.AddScoped<IPolicyPaymentsService, PolicyPaymentsService>();
        services.AddScoped<IReceiptRepository, ReceiptRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IProductGroupRepository, ProductGroupRepository>();
        services.AddScoped<IMerchantRepository, MerchantRepository>();
        services.AddScoped<ReceiptImportService>();
        services.AddScoped<ReceiptService>();
        services.AddScoped<ReceiptEntryService>();
        services.AddScoped<ProductGroupService>();
        services.AddSingleton<AiReading.AnthropicVisionClient>(_ => new(AiHttp.Value));
        services.AddSingleton<AiReading.OpenAiVisionClient>(_ => new(AiHttp.Value));
        services.AddSingleton<AiReading.GeminiVisionClient>(_ => new(AiHttp.Value));
        services.AddSingleton<Application.Receipts.Reading.IVisionModelClient>(sp => sp.GetRequiredService<AiReading.AnthropicVisionClient>());
        services.AddSingleton<Application.Receipts.Reading.IVisionModelClient>(sp => sp.GetRequiredService<AiReading.OpenAiVisionClient>());
        services.AddSingleton<Application.Receipts.Reading.IVisionModelClient>(sp => sp.GetRequiredService<AiReading.GeminiVisionClient>());
        services.AddScoped<Application.Receipts.Reading.ReceiptReadingService>();
        services.AddScoped<ProductService>();
        services.AddScoped<ProductDuplicateService>();
        services.AddScoped<IStoreNameService, StoreNameService>();
        services.AddScoped<IStoreQueries, EfStoreQueries>();
        services.AddScoped<IReceiptQueries, EfReceiptQueries>();
        services.AddScoped<IDiscountQueries, EfReceiptQueries>();
        services.AddScoped<Application.Export.IReceiptExportQueries, EfReceiptQueries>();
        services.AddScoped<IReceiptLinkAudit, EfReceiptLinkAudit>();
        services.AddSingleton<Domain.Inflation.IPersonalInflationCalculator, Domain.Inflation.PersonalInflationCalculator>();
        services.AddSingleton<Domain.Receipts.IStorePriceComparer, Domain.Receipts.StorePriceComparer>();
        services.AddSingleton<IAllocationPolicy, EvenMonthlyAllocationPolicy>();
        services.AddScoped<TransactionService>();
        services.AddScoped<TransactionSplitService>();
        IAttachmentStore attachments = new Storage.FileAttachmentStore(attachmentsFolder);
        if (readOnlyAttachmentsFolder is not null)
        {
            attachments = new Storage.ReadOnlyFallbackAttachmentStore(attachments, new Storage.FileAttachmentStore(readOnlyAttachmentsFolder));
        }

        services.AddSingleton(attachments);
        if (provider == DatabaseProvider.Sqlite)
        {
            var archive = new Storage.ArchiveLocations(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).DataSource, attachmentsFolder);
            services.AddScoped<IDataArchive>(sp => new Storage.ZipDataArchive(sp.GetRequiredService<FinanceDbContext>(), archive, TimeProvider.System));
        }
        services.AddScoped<IAttachmentOrientationRepository, AttachmentOrientationRepository>();
        services.AddScoped<Application.Attachments.AttachmentService>();
        services.AddScoped<Sync.AttachmentCopies>(sp => new(
            sp.GetRequiredService<FinanceDbContext>(),
            sp.GetRequiredService<IAttachmentStore>(),
            sp.GetService<Sync.SyncConnection>(),
            sp.GetService<Sync.RelayHttp>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddScoped<Application.Attachments.IAttachmentCopies>(sp => sp.GetRequiredService<Sync.AttachmentCopies>());
        services.AddScoped<Application.Attachments.IAttachmentSharing>(sp => sp.GetRequiredService<Sync.AttachmentCopies>());
        services.AddScoped<Application.Categories.ICategoryService, Application.Categories.CategoryService>();
        services.AddScoped<Application.IncomeReview.IIncomeReviewService, Application.IncomeReview.IncomeReviewService>();
        services.AddScoped<IInstrumentRepository, InstrumentRepository>();
        services.AddScoped<IHoldingRepository, HoldingRepository>();
        services.AddScoped<Application.Investments.InvestmentService>();
        services.AddScoped<Application.Investments.LinkedTradeService>();
        services.AddScoped<Application.Investments.PortfolioService>();
        services.AddScoped<IRetirementInvestmentsService, RetirementInvestmentsService>(); // needs the portfolio's prices
        services.AddScoped<Application.Investments.PortfolioHistoryService>();
        services.AddScoped<Application.Investments.BrokerImportService>();
        services.AddScoped<AccountService>(); // the setup import reconciles balances through it (internal)
        services.AddScoped<IAccountService>(sp => sp.GetRequiredService<AccountService>());
        services.AddScoped<IAccountDeletionService, AccountDeletionService>();
        services.AddScoped<IScheduledPaymentService, ScheduledPaymentService>();
        services.AddScoped<SetupImportService>();
        services.AddScoped<ILookupQueries, EfLookupQueries>();

        services.AddSingleton<IMoneyManagerExportReader, ClosedXmlMoneyManagerReader>();
        services.AddSingleton<IAccountTypeClassifier>(new KeywordAccountTypeClassifier(KnownInstrumentTickers));
        services.AddSingleton(TimeZoneInfo.Local);
        services.AddScoped<MoneyManagerImportService>();
        services.AddSingleton<Application.Import.Statements.ISpreadsheetReader, ClosedXmlSpreadsheetReader>();
        services.AddScoped<Application.Import.Statements.StatementImportService>();
        services.AddSingleton<Application.Import.Statements.ITableFileReader, TableFileReader>();
        services.AddSingleton<Application.Import.Statements.IStatementFormat, Application.Import.Statements.RevolutStatementFormat>();
        services.AddScoped<Application.Import.ImportDetector>();
        services.AddScoped<ITransactionQueries, EfTransactionQueries>();
        services.AddScoped<Application.Reports.IReportQueries, EfReportQueries>();
        services.AddScoped<IBudgetRepository, BudgetRepository>();
        services.AddScoped<Application.Reports.BudgetService>();
        services.AddScoped<IPersonalAssetRepository, PersonalAssetRepository>();
        services.AddScoped<ICurrencyRateRepository, CurrencyRateRepository>();
        services.AddScoped<Application.Law.IStatutoryRatesRepository, StatutoryRatesRepository>();
        services.AddScoped<Application.Household.IMemberUsage, Queries.EfMemberUsage>();
        services.AddScoped<Application.Household.IMemberService, Application.Household.MemberService>();
        services.AddSingleton<Application.Currencies.BaseCurrency>();
        services.AddScoped<Application.Currencies.IHouseholdSettingsRepository, HouseholdSettingsRepository>();
        services.AddScoped<Application.Currencies.BaseCurrencyService>();
        services.AddScoped<Application.Currencies.IBaseCurrencyService>(sp => sp.GetRequiredService<Application.Currencies.BaseCurrencyService>());
        services.AddScoped<Application.Law.IStatutoryRatesService, Application.Law.StatutoryRatesService>();
        services.AddScoped<IImportProfileRepository, ImportProfileRepository>();
        services.AddScoped<Application.Currencies.CurrencyService>(); // still resolved by its class in places not moved to IScoped yet
        services.AddScoped<Application.Currencies.ICurrencyService>(sp => sp.GetRequiredService<Application.Currencies.CurrencyService>());
        services.AddScoped<Application.Reports.IBalanceSheetService, Application.Reports.BalanceSheetService>();
        services.AddScoped<IAccountQueries, EfAccountQueries>();
        services.AddScoped<IShoppingListRepository, ShoppingListRepository>();
        services.AddScoped<IShoppingGroupRepository, ShoppingGroupRepository>();
        services.AddScoped<Application.Shopping.ShoppingListService>();
        services.AddScoped<Application.Shopping.ShoppingGroupService>();
        services.AddScoped<IMonthlyReviewRepository, MonthlyReviewRepository>();
        services.AddScoped<IPrincipleRepository, PrincipleRepository>();
        services.AddScoped<Application.Reviews.MonthlyReviewService>();
        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<Application.Goals.IGoalService, Application.Goals.GoalService>();
        services.AddScoped<IDividendRepository, DividendRepository>();
        services.AddScoped<Application.Investments.IDividendService, Application.Investments.DividendService>();
        services.AddScoped<IAssetValuationRepository, AssetValuationRepository>();
        services.AddScoped<Application.Assets.AssetValuationRecorder>();
        services.AddScoped<Application.Assets.IPropertyService, Application.Assets.PropertyService>();
        services.AddScoped<Application.Investments.TaxYearService>();
        services.AddScoped<Application.Investments.CakeService>();
        services.AddSingleton<Application.Export.ITableWriter, Export.CsvTableWriter>();
        services.AddSingleton<Application.Export.ITableWriter, Export.XlsxTableWriter>();
        services.AddScoped<Application.Export.ITransactionExportService, Application.Export.TransactionExportService>();
        services.AddScoped<Application.Export.IReceiptExportService, Application.Export.ReceiptExportService>();
        return services;
    }

    /// <summary>
    /// The change log and sync between copies of the database through a shared folder (stage 2 of
    /// docs/security/sync-design.md: no server and no encryption yet). Once added, every save is logged.
    /// </summary>
    /// <summary>
    /// Sync through the relay at <paramref name="relay"/>. Changes are logged only while this device is connected;
    /// <paramref name="identityFile"/> is null where identities cannot be kept safely, and then sync is unavailable.
    /// </summary>
    /// <param name="deviceName">How this device is shown to the family; the computer's name when not given.</param>
    public static IServiceCollection AddFamilyFinanceSync(this IServiceCollection services, Uri relay, Sync.SyncIdentityFile? identityFile, string? deviceName = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(relay);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<Sync.SyncSwitch>();
        services.AddSingleton<Application.Sync.ILocalChangeNotifier>(sp => sp.GetRequiredService<Sync.SyncSwitch>());
        services.AddSingleton<Sync.SyncClock>();
        services.AddSingleton<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor, Sync.ChangeCaptureInterceptor>();
        services.AddSingleton(sp => new Sync.SyncConnection(identityFile, sp.GetRequiredService<Sync.SyncSwitch>()));
        services.AddSingleton<Application.Sync.ISyncConnection>(sp => sp.GetRequiredService<Sync.SyncConnection>());
        services.AddSingleton<Application.Sync.ISyncCodeFormat, Sync.SyncCodeFormat>();
        services.AddSingleton(new Sync.RelayHttp(new HttpClient { BaseAddress = relay, Timeout = TimeSpan.FromMinutes(2) }));
        services.AddScoped<Sync.EfSyncStore>();
        services.AddScoped<Application.Sync.ISyncStore>(sp => sp.GetRequiredService<Sync.EfSyncStore>());
        services.AddScoped<Application.Sync.ISyncCheckup, Sync.SyncCheckup>();
        services.AddScoped<Sync.SyncSnapshot>();
        services.AddScoped<Sync.SpaceRouter>();
        services.AddSingleton<Sync.JoinState>();
        services.AddSingleton<Sync.RelayNotifications>();
        services.AddSingleton<Application.Sync.IFamilyChangeNotifications>(sp => sp.GetRequiredService<Sync.RelayNotifications>());
        services.AddScoped<Sync.MemberInvitations>();
        services.AddScoped<Application.Sync.IMemberInvitations>(sp => sp.GetRequiredService<Sync.MemberInvitations>());
        services.AddSingleton(new Sync.DeviceName(string.IsNullOrWhiteSpace(deviceName) ? Environment.MachineName : deviceName.Trim()));
        services.AddScoped<Sync.DeviceRegistry>(sp => new(
            sp.GetRequiredService<Persistence.FinanceDbContext>(),
            sp.GetRequiredService<Sync.SyncConnection>(),
            sp.GetRequiredService<Sync.RelayHttp>(),
            sp.GetRequiredService<Sync.DeviceName>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddScoped<Application.Sync.IFamilyDevices>(sp => sp.GetRequiredService<Sync.DeviceRegistry>());
        services.AddScoped<Sync.RelaySetup>(sp => new(sp.GetRequiredService<Sync.RelayHttp>().Client, sp.GetRequiredService<Sync.SyncConnection>(), sp.GetRequiredService<Sync.SyncSnapshot>(), sp.GetRequiredService<TimeProvider>()));
        services.AddScoped<Application.Sync.IFamilySetup>(sp => sp.GetRequiredService<Sync.RelaySetup>());
        services.AddScoped<Application.Sync.ISyncChannel>(sp => new Sync.RelaySyncChannel(
            sp.GetRequiredService<Persistence.FinanceDbContext>(),
            sp.GetRequiredService<Sync.RelayHttp>().Client,
            sp.GetRequiredService<Sync.SyncConnection>().Identity ?? throw new InvalidOperationException("This device is not connected to a family."),
            sp.GetRequiredService<Sync.SpaceRouter>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddScoped<Application.Sync.SyncService>();
        return services;
    }

    /// <summary>The grocery brochures of Lidl, Kaufland and Fantastico, read once each and kept in <paramref name="cacheFolder"/>.</summary>
    public static IServiceCollection AddFamilyFinanceBrochures(this IServiceCollection services, string cacheFolder)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new Brochures.BrochureOptions(cacheFolder));
        services.AddSingleton(new Brochures.BrochureHttp(Brochures.HttpFiles.NewClient()));
        services.AddSingleton(sp => new Brochures.SchwarzLeaflets(sp.GetRequiredService<Brochures.BrochureHttp>().Client));
        services.AddSingleton<Application.Brochures.IBrochureCatalog>(sp => new Brochures.LidlCatalog(sp.GetRequiredService<Brochures.BrochureHttp>().Client, sp.GetRequiredService<Brochures.SchwarzLeaflets>()));
        services.AddSingleton<Application.Brochures.IBrochureCatalog>(sp => new Brochures.KauflandCatalog(sp.GetRequiredService<Brochures.BrochureHttp>().Client, sp.GetRequiredService<Brochures.SchwarzLeaflets>()));
        services.AddSingleton<Application.Brochures.IBrochureCatalog>(sp => new Brochures.FantasticoCatalog(sp.GetRequiredService<Brochures.BrochureHttp>().Client, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<Application.Brochures.IPdfPageReader, Brochures.PdfPigPageReader>();
        services.AddSingleton<Application.Brochures.IBrochureReadings, Brochures.JsonBrochureReadings>();
        services.AddScoped<Application.Brochures.IBrochureService, Application.Brochures.BrochureService>();
        return services;
    }

    /// <summary>
    /// Live prices through the PriceTicker providers (Yahoo for ETFs, Twelve Data for crypto with an API key
    /// in <c>Providers:TwelveData:ApiKey</c>). Without configuration the providers use their defaults.
    /// </summary>
    /// <summary>Today's shop prices from the KZP open data, cached in <paramref name="cacheFolder"/>.</summary>
    public static IServiceCollection AddFamilyFinanceShopPrices(this IServiceCollection services, string cacheFolder)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new ShopPrices.KzpOptions(cacheFolder));
        services.AddSingleton<Application.ShopPrices.ShopSettlement>();
        services.AddSingleton(sp => new ShopPrices.KzpShopPriceSource(
            new HttpClient { Timeout = TimeSpan.FromMinutes(3) },
            sp.GetRequiredService<ShopPrices.KzpOptions>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Application.ShopPrices.ShopSettlement>()));
        services.AddSingleton<Application.ShopPrices.IShopPriceSource>(sp => sp.GetRequiredService<ShopPrices.KzpShopPriceSource>());
        services.AddSingleton<Application.ShopPrices.ISettlementFinder>(sp => sp.GetRequiredService<ShopPrices.KzpShopPriceSource>());
        services.AddScoped<Application.ShopPrices.ShopSettlementService>();
        services.AddScoped<Application.ShopPrices.IShopSettlementService>(sp => sp.GetRequiredService<Application.ShopPrices.ShopSettlementService>());
        services.AddScoped<Application.ShopPrices.ShopPriceService>();
        return services;
    }

    public static IServiceCollection AddFamilyFinanceMarketPrices(this IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddLogging();
        services.TryAddSingleton(TimeProvider.System);
        services.AddPriceTickerQuotes(configuration ?? new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        services.AddSingleton<Application.Investments.IMarketPrices, Prices.PriceTickerMarketPrices>();
        services.AddSingleton<Prices.PriceTickerHistory>();
        services.AddSingleton<Application.Investments.IPriceHistory>(sp => sp.GetRequiredService<Prices.PriceTickerHistory>());
        services.AddSingleton<Application.Investments.IIntradayPrices>(sp => sp.GetRequiredService<Prices.PriceTickerHistory>());
        services.AddPriceTickerBullion(configuration ?? new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        services.AddSingleton<Application.Assets.IBullionPrices, Prices.PriceTickerBullionPrices>();
        services.AddScoped<Application.Assets.GoldValuationService>();
        return services;
    }
}
