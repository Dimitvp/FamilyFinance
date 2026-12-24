using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>Version, update check and "Обнови" - shared by the banner in the shell and the settings page.</summary>
public sealed partial class UpdatesViewModel(IUpdateService updates, IUiThread screen) : ViewModelBase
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

    public string CurrentVersion => updates.IsInstalled ? $"Версия {updates.CurrentVersion}" : "Стартирано от кода (dotnet run) - обновява се с git pull";

    /// <summary>False on Android: a new version comes as an APK, so there is no check.</summary>
    public bool UpdatesItself => updates.HowToUpdate is null;

    public string? HowToUpdate => updates.HowToUpdate;

    /// <summary>Called on startup; stays quiet on errors (no network).</summary>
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
        }
    }

    [RelayCommand]
    private async Task CheckAsync()
    {
        try
        {
            await CheckCoreAsync();
            Status ??= updates.IsInstalled ? "Имаш последната версия." : "Тази версия е стартирана от кода - няма какво да се обновява.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
            Status = $"Проверката не успя. Провери връзката и опитай пак. ({ex.Message})";
        }
    }

    [RelayCommand]
    private async Task UpdateAsync()
    {
        IsBusy = true;
        try
        {
            Status = "Изтегляне…";
            await updates.DownloadAndRestartAsync(p => screen.Post(() => Progress = p), CancellationToken.None);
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
