using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>Version, update check and "Обнови" — shared by the banner in the shell and the settings page.</summary>
public sealed partial class UpdatesViewModel(IUpdateService updates, IAppSettingsStore settings) : ViewModelBase
{
    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    private string _availableVersion = string.Empty;

    [ObservableProperty]
    private string? _notes;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private int _progress;

    [ObservableProperty]
    private string _token = string.Empty;

    public string CurrentVersion => updates.IsInstalled ? $"Версия {updates.CurrentVersion}" : "Стартирано от кода (dotnet run) — обновява се с git pull";

    public bool HasToken => !string.IsNullOrEmpty(settings.GitHubToken);

    /// <summary>The check failed without a token: the releases may be in a private repository.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowToken))]
    private bool _needsToken;

    /// <summary>The token field is for a private repository only, so it is shown just when it is or may be needed.</summary>
    public bool ShowToken => UpdatesItself && updates.FromGitHub && (HasToken || NeedsToken);

    /// <summary>False on Android: a new version comes as an APK, so there is no check and no token.</summary>
    public bool UpdatesItself => updates.HowToUpdate is null;

    public string? HowToUpdate => updates.HowToUpdate;

    /// <summary>Called on startup; stays quiet on errors (no network, no token).</summary>
    public async Task CheckSilentlyAsync()
    {
        if (!UpdatesItself)
        {
            return;
        }

        try
        {
            await CheckCoreAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
            Status = null;
            NeedsToken = updates.FromGitHub && !HasToken;
        }
    }

    [RelayCommand]
    private async Task CheckAsync()
    {
        try
        {
            await CheckCoreAsync();
            Status ??= updates.IsInstalled ? "Имаш последната версия." : "Тази версия е стартирана от кода — няма какво да се обновява.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
            NeedsToken = updates.FromGitHub && !HasToken;
            Status = HasToken || !updates.FromGitHub
                ? $"Проверката не успя: {ex.Message}"
                : "Проверката не успя. Провери връзката. Ако обновленията са в частно хранилище в GitHub, въведи токен по-долу.";
        }
    }

    [RelayCommand]
    private async Task UpdateAsync()
    {
        IsBusy = true;
        try
        {
            Status = "Изтегляне…";
            await updates.DownloadAndRestartAsync(p => Avalonia.Threading.Dispatcher.UIThread.Post(() => Progress = p), CancellationToken.None);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            Status = $"Обновяването не успя: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveTokenAsync()
    {
        settings.SaveGitHubToken(Token);
        Token = string.Empty;
        OnPropertyChanged(nameof(HasToken));
        OnPropertyChanged(nameof(ShowToken));
        await CheckAsync();
    }

    private async Task CheckCoreAsync()
    {
        Status = null;
        var update = await updates.CheckAsync(CancellationToken.None);
        IsUpdateAvailable = update is not null;
        AvailableVersion = update?.Version ?? string.Empty;
        Notes = string.IsNullOrWhiteSpace(update?.Notes) ? null : update.Notes.Trim();
        if (update is not null)
        {
            Status = $"Има нова версия {update.Version}.";
        }
    }
}
