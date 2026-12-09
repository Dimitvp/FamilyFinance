using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

public sealed partial class SettingsPageViewModel(
    AppState state,
    IScopeRunner scopes,
    IFilePicker filePicker,
    UpdatesViewModel updates,
    IDialogHost dialogs,
    Func<Dialogs.IncomeReviewViewModel> newIncomeReview,
    IAppSettingsStore settings,
    CurrencySettingsViewModel currencies,
    StatutoryRatesSettingsViewModel statutoryRates,
    ShopSettlementSettingsViewModel shopSettlement,
    AiReaderSettingsViewModel aiReader,
    FileImportCoordinator imports,
    Func<Dialogs.SetupWizardViewModel> newWizard,
    IAppLifetime lifetime,
    IThemeStore themes,
    DatabaseKeyInfo databaseKey,
    SyncViewModel sync,
    FamilyDevicesViewModel devices,
    LogViewModel log)
    : PageViewModel(state)
{
    public static IReadOnlyList<ThemeChoice> Themes { get; } =
    [
        new(AppTheme.Dark, "Тъмна"),
        new(AppTheme.Light, "Светла"),
        new(AppTheme.System, "Като системата"),
    ];

    /// <summary>Takes effect at once and is remembered.</summary>
    public ThemeChoice Theme
    {
        get => Themes.First(t => t.Value == themes.Theme);
        set
        {
            if (value is not null && value.Value != themes.Theme)
            {
                themes.SaveTheme(value.Value);
                App.ApplyTheme(value.Value);
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Set when an archive is waiting to be restored on the next start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRestorePending))]
    private string? _pendingRestore;

    public bool IsRestorePending => PendingRestore is not null;

    /// <summary>The whole family's data in one .zip: for another computer or to go back to this moment.</summary>
    [RelayCommand]
    private async Task CreateArchiveAsync()
    {
        await using var file = await filePicker.SaveAsync("Архив на всички данни", $"Семейни финанси {DateTime.Now:yyyy-MM-dd}.zip", "zip");
        if (file is null)
        {
            return;
        }

        IsBusy = true;
        Status = "Създавам архива…";
        try
        {
            var r = await scopes.RunAsync(sp => sp.GetRequiredService<IDataArchive>().CreateAsync(file, CancellationToken.None));
            Status = $"Архивът е готов: база {r.DatabaseBytes / 1024d / 1024d:0.0} MB и {r.Attachments} прикачени файла. Ключовете и токените не влизат в него.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Status = $"Архивът не успя: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Checks the archive and keeps it; it replaces the data on the next start (the current data is kept aside).</summary>
    [RelayCommand]
    private async Task RestoreArchiveAsync()
    {
        await using var file = await filePicker.OpenAsync("Архив за възстановяване", "zip");
        if (file is null)
        {
            return;
        }

        try
        {
            var r = await scopes.RunAsync(sp => sp.GetRequiredService<IDataArchive>().StageRestoreAsync(file, CancellationToken.None));
            PendingRestore = $"Архивът от {r.CreatedAt.ToLocalTime():dd.MM.yyyy HH:mm} ({r.Attachments} прикачени файла) ще замени сегашните данни при следващото пускане. "
                + "Сегашните не се изтриват — местят се в папка „before-restore“ до базата.";
            Status = null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Status = $"Архивът не може да се възстанови: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task CancelRestoreAsync()
    {
        await scopes.RunAsync(sp =>
        {
            sp.GetRequiredService<IDataArchive>().CancelRestore();
            return Task.FromResult(true);
        });
        PendingRestore = null;
    }

    /// <summary>The first-start wizard again, to add members, accounts (with today's balance) or the starter categories.</summary>
    [RelayCommand]
    private async Task OpenSetupAsync()
    {
        var wizard = newWizard();
        await wizard.InitializeAsync();
        wizard.Saved = message => Status = message;
        dialogs.Show(wizard);
    }

    [RelayCommand]
    private void ClearStatus() => Status = null;

    [RelayCommand]
    private void CloseApp() => lifetime.Shutdown();

    public UpdatesViewModel Updates { get; } = updates;

    public CurrencySettingsViewModel Currencies { get; } = currencies;

    public StatutoryRatesSettingsViewModel StatutoryRates { get; } = statutoryRates;

    public ShopSettlementSettingsViewModel ShopSettlement { get; } = shopSettlement;

    public AiReaderSettingsViewModel AiReader { get; } = aiReader;

    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    private bool _isBusy;

    public override string Title => "Настройки";

    public string DatabasePath { get; } = AppPaths.DatabaseFile;

    public bool IsDatabaseEncrypted => databaseKey.IsEncrypted;

    public SyncViewModel Sync { get; } = sync;

    public FamilyDevicesViewModel Devices { get; } = devices;

    public LogViewModel Log { get; } = log;

    /// <summary>Null until asked for, so the key is not on screen by accident.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatabaseKeyButtonText))]
    private string? _databaseKeyText;

    public string DatabaseKeyButtonText => DatabaseKeyText is null ? "Покажи ключа" : "Скрий ключа";

    [RelayCommand]
    private void ToggleDatabaseKey() => DatabaseKeyText = DatabaseKeyText is null ? databaseKey.ToKitText() : null;

    public override Task LoadAsync() => Task.WhenAll(
        Currencies.LoadAsync(),
        StatutoryRates.LoadAsync(),
        CountReceiptPhotosToImportAsync(),
        Sync.IsConnected ? Devices.LoadCommand.ExecuteAsync(null) : Task.CompletedTask);

    /// <summary>
    /// Receipts from Money Manager name their photo, but the photo itself stays in Money Manager's folder. Only while
    /// some of them are on no device of the family is the folder import shown.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReceiptPhotosToImport), nameof(ReceiptPhotosToImportText))]
    private int _receiptPhotosToImport;

    public bool HasReceiptPhotosToImport => ReceiptPhotosToImport > 0;

    public string ReceiptPhotosToImportText =>
        $"{ReceiptPhotosToImport} бележки, внесени от Money Manager, са без снимка: в експорта им е само името ѝ. Избери папката със снимките на Money Manager — "
        + "всяка се закача към бележката със същото име (може да се пусне за няколко папки). Снимките, правени в приложението, не минават оттук — те стигат до другите устройства сами чрез синхронизацията.";

    private async Task CountReceiptPhotosToImportAsync() =>
        ReceiptPhotosToImport = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<Application.Attachments.AttachmentService>().ReceiptPhotosToImportAsync(CancellationToken.None));

    /// <summary>
    /// One button for every file: a bank statement (.csv/.xlsx), Money Manager, Interactive Brokers, receipts or the
    /// starting data — recognised by what is in the file.
    /// </summary>
    [RelayCommand]
    private async Task ImportFileAsync()
    {
        var file = await filePicker.PickFileAsync("Файл за внасяне", "Извлечения и експорти", [".csv", ".xlsx", ".txt", ".json"]);
        if (file is null)
        {
            return;
        }

        IsBusy = true;
        Status = null;
        try
        {
            // Direct imports report at once; a dialog (bank statement, IBKR) reports when it closes.
            await imports.ImportAsync(file, message => Status = message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Shown masked; typing a new key and saving replaces it.</summary>
    [ObservableProperty]
    private string _twelveDataKey = string.Empty;

    [ObservableProperty]
    private string _twelveDataStatus = string.Empty;

    public bool HasTwelveDataKey => !string.IsNullOrEmpty(settings.TwelveDataApiKey);

    [RelayCommand]
    private void SaveTwelveDataKey()
    {
        settings.SaveTwelveDataApiKey(TwelveDataKey);
        TwelveDataKey = string.Empty;
        OnPropertyChanged(nameof(HasTwelveDataKey));
        TwelveDataStatus = HasTwelveDataKey ? "Ключът е запазен. Важи след рестарт на приложението." : "Ключът е изтрит.";
    }

    [RelayCommand]
    private async Task ReviewIncomesAsync()
    {
        var review = newIncomeReview();
        await review.InitializeAsync();
        dialogs.Show(review);
    }

    [RelayCommand]
    private async Task ImportReceiptPhotosAsync()
    {
        var folder = await filePicker.PickFolderAsync("Папка със снимките на Money Manager");
        if (folder is null)
        {
            return;
        }

        IsBusy = true;
        Status = "Внасям снимките…";
        try
        {
            var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList();
            var r = await scopes.RunAsync(sp => sp.GetRequiredService<Application.Attachments.AttachmentService>().ImportReceiptPhotosAsync(files, CancellationToken.None));
            await CountReceiptPhotosToImportAsync();
            Status = $"Снимки от Money Manager: внесени {r.Added}, вече внесени {r.AlreadyStored}, пропуснати (не са към внесена бележка) {r.NotOnAnyReceipt}."
                + (ReceiptPhotosToImport > 0 ? $" Още {ReceiptPhotosToImport} бележки са без снимка — избери и другата папка." : " Всички бележки имат снимка.");
            State.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Внасянето на снимките не успя: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}

public sealed record ThemeChoice(AppTheme Value, string Label)
{
    public override string ToString() => Label;
}
