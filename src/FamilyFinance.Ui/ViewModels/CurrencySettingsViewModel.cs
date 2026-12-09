using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// Settings → Валути: the base currency (changeable until the first transaction) and the other currencies with the
/// rate each converts by, as in Money Manager.
/// </summary>
public sealed partial class CurrencySettingsViewModel(IScopeRunner scopes, AppState state) : ViewModelBase
{
    [ObservableProperty] private string _baseCurrency = Formats.BaseCurrency;
    [ObservableProperty] private bool _canChangeBase;

    /// <summary>"1 € =" before each rate.</summary>
    public string RatePrefix => $"1 {Formats.Symbol(BaseCurrency)} =";

    public string BaseNote => CanChangeBase
        ? "Основната валута е тази, в която се смятат всички отчети. Може да се смени, докато няма въведени транзакции."
        : $"Основната валута е {BaseCurrency}: в нея се смятат всички отчети. Вече има транзакции, затова не се сменя.";

    partial void OnBaseCurrencyChanged(string value) => OnPropertyChanged(nameof(RatePrefix));

    partial void OnCanChangeBaseChanged(bool value) => OnPropertyChanged(nameof(BaseNote));

    [RelayCommand]
    private async Task ChangeBaseAsync()
    {
        try
        {
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<BaseCurrencyService>().ChangeAsync(BaseCurrency, CancellationToken.None);
                return true;
            });
            Status = $"Основната валута е {Formats.BaseCurrency}. Курсовете към старата валута са махнати.";
            state.NotifyDataChanged();
            await LoadAsync();
        }
        catch (DomainException ex)
        {
            Status = ex.Message;
        }
    }

    [ObservableProperty] private string _newCode = string.Empty;
    [ObservableProperty] private string _newRate = string.Empty;
    [ObservableProperty] private string? _status;

    public ObservableCollection<CurrencyRow> Rates { get; } = [];

    public async Task LoadAsync()
    {
        (var rates, CanChangeBase) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<CurrencyService>().ListAsync(CancellationToken.None),
            await sp.GetRequiredService<BaseCurrencyService>().CanChangeAsync(CancellationToken.None)));
        BaseCurrency = Formats.BaseCurrency;
        Rates.Clear();
        foreach (var r in rates)
        {
            Rates.Add(new CurrencyRow(r, this));
        }
    }

    [RelayCommand]
    private Task AddAsync() => SaveAsync(NewCode, NewRate, clearInput: true);

    internal Task SaveAsync(CurrencyRow row) => SaveAsync(row.Code, row.Rate, clearInput: false);

    internal Task DeleteAsync(CurrencyRow row) => RunAsync(async s =>
    {
        await s.DeleteAsync(row.Code, CancellationToken.None);
        return $"{row.Code} е махната. Вече изчислените суми в {Formats.BaseCurrency} остават.";
    });

    internal Task FillAsync(CurrencyRow row) => RunAsync(async s =>
    {
        var count = await s.FillMissingBaseAsync(row.Code, CancellationToken.None);
        state.NotifyDataChanged();
        return $"{count} транзакции в {row.Code} получиха сума в {Formats.BaseCurrency} по курс {row.Rate}.";
    });

    private Task SaveAsync(string code, string rateText, bool clearInput)
    {
        if (Numbers.Parse(rateText) is not { } rate || rate <= 0m)
        {
            Status = $"Курсът е колко единици от валутата струва 1 {Formats.BaseCurrency}, напр. 5,09 леи за 1 EUR.";
            return Task.CompletedTask;
        }

        return RunAsync(async s =>
        {
            await s.SaveAsync(code, rate, CancellationToken.None);
            if (clearInput)
            {
                NewCode = string.Empty;
                NewRate = string.Empty;
            }

            return $"{RatePrefix} {rate.ToString("0.####", Formats.Bulgarian)} {code.Trim().ToUpperInvariant()}. Важи за новите записи; вече въведените не се променят.";
        });
    }

    private async Task RunAsync(Func<CurrencyService, Task<string>> work)
    {
        try
        {
            Status = await scopes.RunAsync(sp => work(sp.GetRequiredService<CurrencyService>()));
            await LoadAsync();
        }
        catch (DomainException ex)
        {
            Status = ex.Message;
        }
    }
}

/// <summary>One currency: its rate (editable in place) and the transactions in it still without a euro amount.</summary>
public sealed partial class CurrencyRow(CurrencyRateView view, CurrencySettingsViewModel owner) : ObservableObject
{
    [ObservableProperty]
    private string _rate = view.UnitsPerBase.ToString("0.####", Formats.Bulgarian);

    public string Code { get; } = view.Code;

    public string RatePrefix { get; } = $"1 {Formats.Symbol(Formats.BaseCurrency)} =";

    public string Detail { get; } = $"обновен {view.UpdatedOn.ToString("dd.MM.yyyy", Formats.Bulgarian)}"
        + (view.WithoutBaseAmount > 0 ? $" · {view.WithoutBaseAmount} транзакции без сума в {Formats.BaseCurrency}" : string.Empty);

    public bool HasMissing { get; } = view.WithoutBaseAmount > 0;

    [RelayCommand]
    private Task Save() => owner.SaveAsync(this);

    [RelayCommand]
    private Task Delete() => owner.DeleteAsync(this);

    [RelayCommand]
    private Task Fill() => owner.FillAsync(this);
}
