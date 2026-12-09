using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Infrastructure.Persistence.Encryption;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// Shown at start when the database is encrypted and this computer has no key that opens it: after Windows was
/// reinstalled, on another computer, or after restoring an archive made elsewhere.
/// </summary>
public sealed partial class DatabaseUnlockViewModel(LocalDatabase database, Action<DatabaseUnlock.Unlocked> unlocked, Action quit) : ViewModelBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UnlockCommand))]
    private string _keyText = string.Empty;

    [ObservableProperty]
    private string? _error;

    private bool CanUnlock => !string.IsNullOrWhiteSpace(KeyText);

    [RelayCommand(CanExecute = nameof(CanUnlock))]
    private void Unlock()
    {
        DatabaseKey key;
        try
        {
            key = DatabaseKey.Parse(KeyText);
        }
        catch (FormatException)
        {
            Error = "Това не е ключ за базата. Започва с FFDB1 и има още 52 знака (тиретата и интервалите не са важни).";
            return;
        }

        if (database.UnlockWith(key) is { } opened)
        {
            unlocked(opened);
        }
        else
        {
            Error = "Този ключ не отваря базата. Провери дали е от същия компютър или от същия архив.";
        }
    }

    [RelayCommand]
    private void Quit() => quit();
}
