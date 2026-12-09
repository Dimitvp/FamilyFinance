using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// Deleting an account for good: says what goes with it, offers hiding instead, makes an archive of all data first
/// and deletes only after the account's name is typed.
/// </summary>
public sealed partial class AccountDeleteViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private AccountDeletionPreview? _preview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameMatches))]
    private string _typedName = string.Empty;

    [ObservableProperty]
    private string _what = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    public override string Title => "Изтриване на сметка";

    public override double Width => 620;

    public string AccountName => _preview?.Name ?? string.Empty;

    public ObservableCollection<string> Partners { get; } = [];

    public bool HasPartners => Partners.Count > 0;

    public bool NameMatches => _preview is not null && string.Equals(TypedName.Trim(), _preview.Name.Trim(), StringComparison.Ordinal);

    public async Task InitializeAsync(Guid accountId)
    {
        _preview = await scopes.RunAsync(sp => sp.GetRequiredService<AccountDeletionService>().PreviewAsync(accountId, CancellationToken.None));
        What = $"Изтрива сметката „{_preview.Name}“ завинаги заедно с {_preview.Records} {(_preview.Records == 1 ? "запис" : "записа")} по нея"
            + (_preview.Positions > 0 ? $" и {_preview.Positions} инвестиционни позиции" : string.Empty) + ".";
        Partners.Clear();
        foreach (var p in _preview.TransfersWith)
        {
            Partners.Add($"{p.Name} — {p.Transfers} {(p.Transfers == 1 ? "превод" : "превода")}");
        }

        OnPropertyChanged(nameof(AccountName));
        OnPropertyChanged(nameof(HasPartners));
    }

    /// <summary>The safer choice: the account disappears from the lists, its history stays.</summary>
    [RelayCommand]
    private async Task HideInsteadAsync()
    {
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<AccountService>().ArchiveAsync(_preview!.AccountId, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        Error = null;
        if (_preview is null || !NameMatches)
        {
            Error = $"Напиши точно името на сметката: {AccountName}";
            return;
        }

        IsBusy = true;
        try
        {
            var backup = await BackupAsync();
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<AccountDeletionService>().DeleteAsync(_preview.AccountId, TypedName, CancellationToken.None);
                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
            state.Announce($"Сметката „{_preview.Name}“ е изтрита. Архив отпреди изтриването: {backup}");
        }
        catch (Exception ex) when (ex is DomainException or IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>All data as it is now, in the app's "backups" folder: the only way back after a delete.</summary>
    private async Task<string> BackupAsync()
    {
        var folder = Path.Combine(AppPaths.DataFolder, "backups");
        Directory.CreateDirectory(folder);
        var safeName = string.Concat(_preview!.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var file = Path.Combine(folder, $"преди изтриване на {safeName} {DateTime.Now:yyyy-MM-dd HH-mm}.zip");
        await using var stream = File.Create(file);
        await scopes.RunAsync(sp => sp.GetRequiredService<IDataArchive>().CreateAsync(stream, CancellationToken.None));
        return file;
    }
}
