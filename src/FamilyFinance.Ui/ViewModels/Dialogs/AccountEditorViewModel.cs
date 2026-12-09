using FamilyFinance.Ui.Visuals;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Pages;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

public sealed partial class AccountEditorViewModel(IScopeRunner scopes, AppState state, IDialogHost dialogs, Func<AccountDeleteViewModel> newDelete) : DialogViewModel
{
    private Guid? _editingId;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private TypeOption? _type;

    [ObservableProperty]
    private string _currency = Formats.BaseCurrency;

    [ObservableProperty]
    private OwnerOption? _owner;

    [ObservableProperty]
    private string _currentBalance = string.Empty;

    [ObservableProperty]
    private bool _isEmergencyFund;

    /// <summary>"Само моя": with sync, other members do not get this account.</summary>
    [ObservableProperty]
    private bool _isPrivate;

    public override string Title => _editingId is null ? "Нова сметка" : "Сметка";

    public bool IsEditing => _editingId is not null;

    public IReadOnlyList<TypeOption> Types { get; } = AccountsPageViewModel.Types
        .OrderBy(t => t.Value.Order)
        .Select(t => new TypeOption(Enum.Parse<AccountType>(t.Key), t.Value.Title))
        .ToList();

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public string BalanceHint => Type?.Value == AccountType.Loan
        ? "Остатък по кредита днес (положително число)."
        : "Сумата, която банката показва днес. Приложението ще изравни началното салдо.";

    /// <summary>Yearly interest in percent, for a loan; empty when unknown.</summary>
    [ObservableProperty]
    private string _interestRate = string.Empty;

    public bool IsLoan => Type?.Value == AccountType.Loan;

    partial void OnTypeChanged(TypeOption? value)
    {
        OnPropertyChanged(nameof(BalanceHint));
        OnPropertyChanged(nameof(IsLoan));
    }

    /// <param name="ownerMemberId">Whose the new account is when opened from that member's section; null = shared.</param>
    public async Task InitializeForNewAsync(Guid? ownerMemberId = null)
    {
        await LoadOwnersAsync();
        Type = Types[0];
        Owner = Owners.FirstOrDefault(o => o.MemberId == ownerMemberId) ?? Owners[0];
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadOwnersAsync();
        var (account, balance) = await scopes.RunAsync(async sp =>
        {
            var a = await sp.GetRequiredService<IAccountRepository>().GetAsync(id, CancellationToken.None) ?? throw new NotFoundException("Account", id);
            return (a, await sp.GetRequiredService<AccountService>().BalanceAsync(a, CancellationToken.None));
        });

        Name = account.Name;
        Type = Types.FirstOrDefault(t => t.Value == account.Type);
        Currency = account.Currency.Code;
        Owner = Owners.FirstOrDefault(o => o.MemberId == account.Owner.MemberId);
        CurrentBalance = (account.IsLiability ? Math.Abs(balance.Amount) : balance.Amount).ToString("0.00", CultureInfo.InvariantCulture);
        IsEmergencyFund = account.IsEmergencyFund;
        IsPrivate = account.IsPrivate;
        InterestRate = account.InterestRate is { } rate ? rate.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        decimal? balance = null;
        if (!string.IsNullOrWhiteSpace(CurrentBalance))
        {
            if (!decimal.TryParse(CurrentBalance.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            {
                Error = "Салдото не е число.";
                return;
            }

            balance = parsed;
        }

        decimal? interest = null;
        if (IsLoan && !string.IsNullOrWhiteSpace(InterestRate))
        {
            if (!decimal.TryParse(InterestRate.Replace(',', '.').TrimEnd('%', ' '), NumberStyles.Number, CultureInfo.InvariantCulture, out var percent) || percent is < 0m or > 100m)
            {
                Error = "Лихвата е процент между 0 и 100, напр. 3,25.";
                return;
            }

            interest = percent;
        }

        var input = new AccountInput(Name, Type?.Value ?? AccountType.BankCurrent, Currency, Owner?.MemberId, balance, IsEmergencyFund, interest, IsPrivate);
        try
        {
            await scopes.RunAsync(async sp =>
            {
                var service = sp.GetRequiredService<AccountService>();
                if (_editingId is { } id)
                {
                    await service.UpdateAsync(id, input, CancellationToken.None);
                }
                else
                {
                    await service.CreateAsync(input, CancellationToken.None);
                }

                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ArchiveAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<AccountService>().ArchiveAsync(id, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }

    /// <summary>Opens the delete confirmation in place of the editor.</summary>
    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        var delete = newDelete();
        await delete.InitializeAsync(id);
        dialogs.Show(delete);
    }

    private async Task LoadOwnersAsync()
    {
        var members = await scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None));
        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }
    }
}

public sealed record TypeOption(AccountType Value, string Name)
{
    public override string ToString() => Name;
}
