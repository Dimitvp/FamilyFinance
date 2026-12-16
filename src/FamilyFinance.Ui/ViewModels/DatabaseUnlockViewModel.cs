using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// Shown at start when the database is encrypted and this computer has no key that opens it: after Windows was
/// reinstalled, on another computer, or after restoring an archive made elsewhere.
/// </summary>
/// <param name="unlocker">Opens the database with the typed key and goes on into the app.</param>
public sealed partial class DatabaseUnlockViewModel(IDatabaseUnlocker unlocker, Action quit) : ViewModelBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UnlockCommand))]
    private string _keyText = string.Empty;

    [ObservableProperty]
    private string? _error;

    private bool CanUnlock => !string.IsNullOrWhiteSpace(KeyText);

    [RelayCommand(CanExecute = nameof(CanUnlock))]
    private void Unlock() => Error = unlocker.UnlockWith(KeyText) switch
    {
        DatabaseUnlockResult.NotAKey => "Това не е ключ за базата. Започва с FFDB1 и има още 52 знака (тиретата и интервалите не са важни).",
        DatabaseUnlockResult.WrongKey => "Този ключ не отваря базата. Провери дали е от същия компютър или от същия архив.",
        _ => null,
    };

    [RelayCommand]
    private void Quit() => quit();
}
