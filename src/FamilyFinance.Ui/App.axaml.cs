using Avalonia.VisualTree;
using Microsoft.Extensions.Configuration;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Infrastructure.Storage;
using FamilyFinance.Ui.ViewModels.Pages;
using FamilyFinance.Ui.Views;
using FamilyFinance.Infrastructure;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Persistence.Encryption;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui;

public sealed partial class App : Avalonia.Application
{
    private ServiceProvider? _services;

    /// <summary>
    /// EF's model, built in the background from the moment the app object exists - while Avalonia sets up the screen
    /// and the database is unlocked - instead of on the screen's thread when the first page needs it.
    /// </summary>
    private readonly Task _modelWarmUp = Infrastructure.Persistence.DatabaseWarmUp.StartAsync();

    private readonly System.Diagnostics.Stopwatch _sinceCreated = System.Diagnostics.Stopwatch.StartNew();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>Set by the head (Windows or Android) before the app starts.</summary>
    public static AppPlatform Platform { get; set; } = AppPlatform.Plain;

    /// <summary>The diary, from the very start, so errors before anything else is ready are written down too.</summary>
    private readonly AppLog _log = new(AppPaths.LogFile);
    private readonly System.Diagnostics.Stopwatch _started = new();

    public override void OnFrameworkInitializationCompleted()
    {
        _log.WatchUnhandled();
        _started.Start();
        _log.Info($"Старт ({Environment.OSVersion}, {Environment.ProcessorCount} ядра)");
        ApplyTheme(new JsonAppSettingsStore().Theme);
        MarkTestEnvironment();
        var root = new ContentControl();
        Open(root);

        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                var window = new MainWindow { Content = root };
                desktop.MainWindow = window;
                desktop.Exit += (_, _) => _services?.Dispose();
                window.Opened += (_, _) => Platform.WindowShown?.Invoke(window);
                break;
            case IActivityApplicationLifetime phone:
                KeyboardRoom.Keep(root, this, Platform.KeyboardShown, Platform.WhenBack, _log);
                // Android may build the view again for a new activity; the same app moves over to it.
                phone.MainViewFactory = () =>
                {
                    if (root.Parent is ContentControl previous)
                    {
                        previous.Content = null;
                    }

                    return root;
                };
                break;
            case ISingleViewApplicationLifetime single:
                single.MainView = root;
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private const string EncryptedNowNotice = "Базата данни вече е криптирана. Запиши ключа ѝ от Настройки → Ключ за базата и го пази на хартия: без него данните не се отварят след преинсталиране или на друго устройство.";

    /// <summary>Opens the database (asking for its key when this device has none that fits) and shows the app in <paramref name="root"/>.</summary>
    private void Open(ContentControl root)
    {
        var restoreNotice = ApplyPendingRestore().Message;
        var opening = System.Diagnostics.Stopwatch.StartNew();
        var database = Platform.KeyProtector is { } protector
            ? new LocalDatabase(AppPaths.DatabaseFile, new DatabaseKeyFile(AppPaths.DatabaseKeyFile, protector))
            : null;
        if (database is null)
        {
            Show(root, $"Data Source={AppPaths.DatabaseFile}", null, restoreNotice); // no way to keep a key safely here
        }
        else if (database.Unlock() is DatabaseUnlock.Unlocked unlocked)
        {
            _log.Info($"Базата е отключена за {opening.ElapsedMilliseconds} ms");
            Show(root, unlocked.ConnectionString, unlocked.Key, JoinNotices(restoreNotice, unlocked.EncryptedNow ? EncryptedNowNotice : null));
        }
        else
        {
            root.Content = new DatabaseUnlockView
            {
                DataContext = new DatabaseUnlockViewModel(new LocalDatabaseUnlocker(database, opened => Show(root, opened.ConnectionString, opened.Key, restoreNotice)), Quit),
            };
        }
    }

    private void Quit()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
        else
        {
            Environment.Exit(0);
        }
    }

    /// <summary>Lets the background build of EF's model finish (a failed one is only logged: the first context builds it then).</summary>
    private void WaitForModel()
    {
        var waiting = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            _modelWarmUp.GetAwaiter().GetResult();
            _log.Info($"Моделът на базата е готов {_sinceCreated.ElapsedMilliseconds} ms след старта (чакано {waiting.ElapsedMilliseconds} ms)");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Info($"Предварителното изграждане на модела не успя: {ex.Message}");
        }
    }

    private static string? JoinNotices(params string?[] notices) =>
        notices.Any(n => n is not null) ? string.Join(Environment.NewLine + Environment.NewLine, notices.Where(n => n is not null)) : null;

    private void Show(ContentControl root, string connectionString, DatabaseKey? key, string? notice)
    {
        TopLevel? OnScreen() => TopLevel.GetTopLevel(root);
        var starting = System.Diagnostics.Stopwatch.StartNew();
        WaitForModel();
        _services = BuildServices(new AvaloniaFilePicker(OnScreen), connectionString, notice: new StartupNotice(notice), databaseKey: new DatabaseKeyInfo(key), topLevel: OnScreen, log: _log);
        _ = _services.GetRequiredService<Infrastructure.Sync.SyncConnection>(); // turns change logging on before the first save, when connected
        EnsureDatabase(_services);
        _log.Info($"Базата е готова (миграции и настройки) за {starting.ElapsedMilliseconds} ms");
        var shell = _services.GetRequiredService<ShellViewModel>();
        root.Content = new ShellView { DataContext = shell };
        // An error no screen caught is written to the diary (AppLog.WatchUnhandled) and shown - it no longer closes the app.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            shell.ShowUnexpected(e.Exception);
        };
        Dispatcher.UIThread.Post(() =>
        {
            _log.Info($"Първият екран е на място за {_started.ElapsedMilliseconds} ms от старта");
            _log.WatchStalls(Dispatcher.UIThread, CancellationToken.None);
        }, DispatcherPriority.Background);
        _services.GetRequiredService<AppActivity>().Watch(this);
        _services.GetRequiredService<SyncViewModel>().StartAutomatic();
    }

    /// <summary>Switches the colours at once; every brush is a theme resource.</summary>
    public static void ApplyTheme(AppTheme theme)
    {
        if (Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                AppTheme.Light => Avalonia.Styling.ThemeVariant.Light,
                AppTheme.System => Avalonia.Styling.ThemeVariant.Default,
                _ => Avalonia.Styling.ThemeVariant.Dark,
            };
        }
    }

    /// <summary>
    /// A test environment (FAMILYFINANCE_ENVIRONMENT) is red at a glance: the background and the side bar, in both
    /// themes (entries of the app's own resources come before its theme dictionaries), with a banner on top.
    /// </summary>
    private void MarkTestEnvironment()
    {
        if (AppPaths.TestEnvironment is null)
        {
            return;
        }

        Resources["BgColor"] = Avalonia.Media.Color.Parse("#3A0D12");
        Resources["BgBrush"] = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#3A0D12"));
        Resources["SidebarBrush"] = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#4A1118"));
    }

    /// <summary>An archive chosen in Settings → "Възстанови" is applied here, before anything opens the database.</summary>
    private static StartupNotice ApplyPendingRestore()
    {
        var outcome = PendingRestore.Apply(new ArchiveLocations(AppPaths.DatabaseFile, AppPaths.AttachmentsFolder), DateTimeOffset.Now);
        return new StartupNotice(outcome switch
        {
            null => null,
            { Restored: { } r } => $"Данните са възстановени от архива от {r.CreatedAt.ToLocalTime():dd.MM.yyyy HH:mm}. Предишните са запазени в {outcome.ReplacedFolder}.",
            _ => $"Възстановяването не успя и данните не са променени: {outcome.Error}",
        });
    }

    /// <summary>
    /// Composition root: the only place that knows concrete types. Public so UI tests can build the same graph;
    /// <paramref name="replace"/> lets a test swap a service at the edge (an AI service, a camera) for a fake.
    /// </summary>
    public static ServiceProvider BuildServices(IFilePicker filePicker, string connectionString, string? attachmentsFolder = null, StartupNotice? notice = null, DatabaseKeyInfo? databaseKey = null, Func<TopLevel?>? topLevel = null, AppLog? log = null, Action<IServiceCollection>? replace = null)
    {
        var services = new ServiceCollection();
        services.AddFamilyFinanceInfrastructure(DatabaseProvider.Sqlite, connectionString, attachmentsFolder ?? AppPaths.AttachmentsFolder, attachmentsFolder is null ? AppPaths.ReadOnlyAttachmentsFolder : null);
        // Sync needs the identity locked to this user, like the database key.
        services.AddFamilyFinanceSync(AppPaths.RelayAddress, Platform.KeyProtector is { } protector
            ? new Infrastructure.Sync.SyncIdentityFile(AppPaths.SyncIdentityFile, protector)
            : null, Platform.DeviceName);
        services.AddSingleton<SyncViewModel>();
        services.AddSingleton<FamilyDevicesViewModel>();
        // The Twelve Data key (crypto prices) is read once at start; a changed key applies after a restart.
        var priceSettings = new Dictionary<string, string?> { ["Providers:TwelveData:ApiKey"] = new JsonAppSettingsStore().TwelveDataApiKey };
        services.AddFamilyFinanceMarketPrices(new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(priceSettings).Build());
        services.AddFamilyFinanceShopPrices(AppPaths.ShopPricesFolder);
        services.AddFamilyFinanceBrochures(AppPaths.BrochuresFolder);
        services.AddSingleton(filePicker);
        services.AddSingleton<IAppLifetime, AvaloniaAppLifetime>();
        services.AddSingleton(notice ?? new StartupNotice(null));
        services.AddSingleton(databaseKey ?? new DatabaseKeyInfo(null));
        services.AddSingleton<IFileLauncher>(new AvaloniaFileLauncher(topLevel ?? (() => null)));
        services.AddSingleton<ICameraCapture, NoCamera>(); // the phone replaces it (Platform.AddServices, below)
        services.AddSingleton<ITextClipboard>(new AvaloniaTextClipboard(topLevel ?? (() => null)));
        services.AddSingleton(log ?? new AppLog(AppPaths.LogFile));
        services.AddSingleton<IUiThread>(new AvaloniaUiThread(Dispatcher.UIThread)); // built on the screen's thread
        services.AddSingleton<LogViewModel>();
        services.AddSingleton<IScopeRunner, ScopeRunner>();
        services.AddSingleton(typeof(IScoped<>), typeof(Scoped<>));
        services.AddSingleton<AppState>();
        services.AddSingleton<DialogHost>();
        services.AddSingleton<IDialogHost>(sp => sp.GetRequiredService<DialogHost>());

        services.AddSingleton<TransactionsPageViewModel>();
        services.AddSingleton<StatisticsPageViewModel>();
        services.AddSingleton<AccountsPageViewModel>();
        services.AddSingleton<ProductGroupsViewModel>(); // the third segment of „Категории“
        services.AddSingleton<CategoriesPageViewModel>();
        services.AddSingleton<InvestmentsPageViewModel>();
        services.AddSingleton<ReportsPageViewModel>();
        services.AddSingleton<SinkingFundsPageViewModel>();
        services.AddSingleton<PayrollPageViewModel>();
        services.AddSingleton<ReceiptsPageViewModel>();
        services.AddSingleton<PricesPageViewModel>();
        services.AddSingleton<BrochureOffersViewModel>();
        services.AddSingleton<ShoppingPageViewModel>();
        services.AddSingleton<ShoppingListPageViewModel>();
        services.AddSingleton<QuickEntryViewModel>();
        services.AddTransient<ReceiptDetailViewModel>();
        services.AddSingleton<Func<ReceiptDetailViewModel>>(sp => sp.GetRequiredService<ReceiptDetailViewModel>);
        services.AddTransient<ReceiptEditorViewModel>();
        services.AddSingleton<Func<ReceiptEditorViewModel>>(sp => sp.GetRequiredService<ReceiptEditorViewModel>);
        services.AddTransient<ReceiptExportViewModel>();
        services.AddSingleton<Func<ReceiptExportViewModel>>(sp => sp.GetRequiredService<ReceiptExportViewModel>);
        services.AddTransient<TransactionExportViewModel>();
        services.AddSingleton<Func<TransactionExportViewModel>>(sp => sp.GetRequiredService<TransactionExportViewModel>);
        services.AddSingleton<TransactionSearchViewModel>();
        services.AddSingleton<PensionPageViewModel>();
        services.AddSingleton<CalculatorsPageViewModel>();
        services.AddSingleton<MonthlyReviewPageViewModel>();
        services.AddSingleton<GoalsPageViewModel>();
        services.AddSingleton<DividendsPageViewModel>();
        services.AddSingleton<PropertiesPageViewModel>();
        services.AddSingleton<TaxesPageViewModel>();
        services.AddSingleton<CakePageViewModel>();
        services.AddSingleton<JsonAppSettingsStore>();
        services.AddSingleton<IAppSettingsStore>(sp => sp.GetRequiredService<JsonAppSettingsStore>());
        services.AddSingleton<IShopFilterStore>(sp => sp.GetRequiredService<JsonAppSettingsStore>());
        services.AddSingleton<IBrochureChainsStore>(sp => sp.GetRequiredService<JsonAppSettingsStore>());
        services.AddSingleton<ISidebarStore>(sp => sp.GetRequiredService<JsonAppSettingsStore>());
        services.AddSingleton<IThemeStore>(sp => sp.GetRequiredService<JsonAppSettingsStore>());
        services.AddSingleton<IShoppingListViewStore>(sp => sp.GetRequiredService<JsonAppSettingsStore>());
        services.AddSingleton<AppActivity>();
        services.AddSingleton<Application.Receipts.Reading.IAiReaderSettingsStore>(sp => sp.GetRequiredService<JsonAppSettingsStore>());
        services.AddSingleton<AiReaderSettingsViewModel>();
        Platform.AddServices(services);
        services.AddSingleton<UpdatesViewModel>();
        services.AddSingleton<InsurancePageViewModel>();
        services.AddSingleton<CurrencySettingsViewModel>();
        services.AddSingleton<StatutoryRatesSettingsViewModel>();
        services.AddSingleton<ShopSettlementSettingsViewModel>();
        services.AddSingleton<SettingsPageViewModel>();
        services.AddSingleton<ShellViewModel>();

        // Dialogs are created fresh each time they open.
        services.AddTransient<TransactionEditorViewModel>();
        services.AddTransient<TransactionAttachmentsViewModel>();
        services.AddTransient<AccountEditorViewModel>();
        services.AddTransient<AccountDeleteViewModel>();
        services.AddSingleton<Func<AccountDeleteViewModel>>(sp => sp.GetRequiredService<AccountDeleteViewModel>);
        services.AddTransient<CategoryEditorViewModel>();
        services.AddTransient<MemberEditorViewModel>();
        services.AddTransient<PriceSourceEditorViewModel>();
        services.AddTransient<IncomeReviewViewModel>();
        services.AddTransient<TradeEditorViewModel>();
        services.AddTransient<BrokerImportViewModel>();
        services.AddTransient<ColumnMappingViewModel>();
        services.AddTransient<SetupWizardViewModel>();
        services.AddSingleton<Func<SetupWizardViewModel>>(sp => sp.GetRequiredService<SetupWizardViewModel>);
        services.AddSingleton<Func<ColumnMappingViewModel>>(sp => sp.GetRequiredService<ColumnMappingViewModel>);
        services.AddSingleton<FileImportCoordinator>();
        services.AddTransient<StatementImportViewModel>();
        services.AddTransient<SplitEditorViewModel>();
        services.AddSingleton<Func<SplitEditorViewModel>>(sp => sp.GetRequiredService<SplitEditorViewModel>);
        services.AddSingleton<Func<StatementImportViewModel>>(sp => sp.GetRequiredService<StatementImportViewModel>);
        services.AddTransient<AssetEditorViewModel>();
        services.AddTransient<ProductEditorViewModel>();
        services.AddTransient<PolicyStatementEditorViewModel>();
        services.AddSingleton<Func<PolicyStatementEditorViewModel>>(sp => sp.GetRequiredService<PolicyStatementEditorViewModel>);
        services.AddTransient<ProductDuplicatesViewModel>();
        services.AddSingleton<Func<ProductDuplicatesViewModel>>(sp => sp.GetRequiredService<ProductDuplicatesViewModel>);
        services.AddTransient<StoreNamesViewModel>();
        services.AddSingleton<Func<StoreNamesViewModel>>(sp => sp.GetRequiredService<StoreNamesViewModel>);
        services.AddSingleton<Func<ProductEditorViewModel>>(sp => sp.GetRequiredService<ProductEditorViewModel>);
        services.AddSingleton<Func<AssetEditorViewModel>>(sp => sp.GetRequiredService<AssetEditorViewModel>);
        services.AddSingleton<Func<BrokerImportViewModel>>(sp => sp.GetRequiredService<BrokerImportViewModel>);
        services.AddSingleton<Func<TradeEditorViewModel>>(sp => sp.GetRequiredService<TradeEditorViewModel>);
        services.AddSingleton<Func<IncomeReviewViewModel>>(sp => sp.GetRequiredService<IncomeReviewViewModel>);
        services.AddSingleton<Func<CategoryEditorViewModel>>(sp => sp.GetRequiredService<CategoryEditorViewModel>);
        services.AddSingleton<Func<MemberEditorViewModel>>(sp => sp.GetRequiredService<MemberEditorViewModel>);
        services.AddSingleton<Func<PriceSourceEditorViewModel>>(sp => sp.GetRequiredService<PriceSourceEditorViewModel>);
        services.AddTransient<SinkingFundEditorViewModel>();
        services.AddTransient<GoalEditorViewModel>();
        services.AddTransient<DividendEditorViewModel>();
        services.AddTransient<PayslipEditorViewModel>();
        services.AddTransient<IncomeSourceEditorViewModel>();
        services.AddTransient<PensionEditorViewModel>();
        services.AddTransient<InsurancePolicyEditorViewModel>();
        services.AddSingleton<Func<InsurancePolicyEditorViewModel>>(sp => sp.GetRequiredService<InsurancePolicyEditorViewModel>);
        services.AddSingleton<Func<PensionEditorViewModel>>(sp => sp.GetRequiredService<PensionEditorViewModel>);
        services.AddSingleton<Func<IncomeSourceEditorViewModel>>(sp => sp.GetRequiredService<IncomeSourceEditorViewModel>);
        services.AddSingleton<Func<TransactionEditorViewModel>>(sp => sp.GetRequiredService<TransactionEditorViewModel>);
        services.AddSingleton<Func<AccountEditorViewModel>>(sp => sp.GetRequiredService<AccountEditorViewModel>);
        services.AddSingleton<Func<SinkingFundEditorViewModel>>(sp => sp.GetRequiredService<SinkingFundEditorViewModel>);
        services.AddSingleton<Func<GoalEditorViewModel>>(sp => sp.GetRequiredService<GoalEditorViewModel>);
        services.AddSingleton<Func<DividendEditorViewModel>>(sp => sp.GetRequiredService<DividendEditorViewModel>);
        services.AddSingleton<Func<PayslipEditorViewModel>>(sp => sp.GetRequiredService<PayslipEditorViewModel>);
        replace?.Invoke(services);
        return services.BuildServiceProvider();
    }

    public static void EnsureDatabase(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        // Startup has no async context yet; migrating a local SQLite file takes milliseconds.
        DatabaseInitializer.MigrateAsync(scope.ServiceProvider.GetRequiredService<FinanceDbContext>(), CancellationToken.None).GetAwaiter().GetResult();

        // Amounts are formatted in the household's base currency; keep the formatter in step with the setting.
        var baseCurrency = services.GetRequiredService<Application.Currencies.BaseCurrency>();
        baseCurrency.Changed += (_, _) => Visuals.Formats.BaseCurrency = baseCurrency.Code;
        scope.ServiceProvider.GetRequiredService<Application.Currencies.BaseCurrencyService>().LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
        Visuals.Formats.BaseCurrency = baseCurrency.Code;
        scope.ServiceProvider.GetRequiredService<Application.ShopPrices.ShopSettlementService>().LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
    }
}
