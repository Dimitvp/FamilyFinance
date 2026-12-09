using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>A dividend typed in by hand — from Revolut or any broker without an import.</summary>
public sealed partial class DividendEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private IReadOnlyList<AccountOption> _options = [];

    [ObservableProperty]
    private AccountChoice? _account;

    [ObservableProperty]
    private string _symbol = string.Empty;

    [ObservableProperty]
    private string _isin = string.Empty;

    [ObservableProperty]
    private DateTime? _paidOn = DateTime.Today;

    [ObservableProperty]
    private string _currency = string.Empty;

    [ObservableProperty]
    private string _gross = string.Empty;

    [ObservableProperty]
    private string _withheld = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    public override string Title => "Нов дивидент";

    public ObservableCollection<AccountChoice> Accounts { get; } = [];

    public async Task InitializeAsync()
    {
        _options = await scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().AccountsAsync(CancellationToken.None));
        Accounts.Clear();
        foreach (var a in _options.Where(a => a.Type is "Brokerage" or "Card" or "BankCurrent" or "Savings").OrderBy(a => a.Type != "Brokerage"))
        {
            Accounts.Add(new AccountChoice(a.Id, a.Name));
        }

        Account = Accounts.FirstOrDefault();
    }

    partial void OnAccountChanged(AccountChoice? value) =>
        Currency = _options.FirstOrDefault(a => a.Id == value?.Id)?.Currency ?? Currency;

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (Account is null || PaidOn is null)
        {
            Error = "Избери сметка и дата.";
            return;
        }

        if (Numbers.Parse(Gross) is not { } gross || gross <= 0m)
        {
            Error = "Въведи брутния дивидент (преди удържания данък).";
            return;
        }

        var withheld = string.IsNullOrWhiteSpace(Withheld) ? 0m : Numbers.Parse(Withheld) ?? -1m;
        if (withheld < 0m)
        {
            Error = "Удържаният данък трябва да е сума (или празно, ако няма).";
            return;
        }

        var input = new DividendInput(Account.Id, Symbol, Isin, DateOnly.FromDateTime(PaidOn.Value), gross, withheld, Currency, Note);
        try
        {
            await scopes.RunAsync(sp => sp.GetRequiredService<DividendService>().AddAsync(input, CancellationToken.None));
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }
}
