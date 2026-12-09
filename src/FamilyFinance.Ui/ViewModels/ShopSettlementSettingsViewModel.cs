using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.ShopPrices;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// Settings → Цени в магазините: the town whose shops the prices compare. The KZP data names settlements only by code,
/// so the name typed is looked up in the shops' addresses and the user picks the match.
/// </summary>
public sealed partial class ShopSettlementSettingsViewModel(IScopeRunner scopes, AppState state, ShopSettlement current) : ViewModelBase
{
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private string? _status;
    [ObservableProperty] private bool _isSearching;

    public string Current => $"{current.Name} (код по ЕКАТТЕ {current.Code})";

    public ObservableCollection<SettlementChoice> Matches { get; } = [];

    [RelayCommand]
    private async Task FindAsync()
    {
        Matches.Clear();
        Status = "Търся в адресите на магазините (при първото търсене се тегли файлът на КЗП)…";
        IsSearching = true;
        try
        {
            var name = Search.Trim();
            var found = await scopes.RunAsync(sp => sp.GetRequiredService<ShopSettlementService>().FindAsync(name, CancellationToken.None));
            foreach (var m in found.Take(4))
            {
                Matches.Add(new SettlementChoice(m, name, this));
            }

            Status = found.Count == 0 ? $"Няма магазини с „{name}“ в адреса. Провери името или опитай по-кратко." : "Избери реда, при който има най-много магазини:";
        }
        catch (DomainException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsSearching = false;
        }
    }

    internal async Task ChooseAsync(SettlementChoice choice)
    {
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<ShopSettlementService>().ChooseAsync(choice.Code, choice.Name, CancellationToken.None);
            return true;
        });
        Matches.Clear();
        Search = string.Empty;
        Status = $"Цените вече са за магазините в {choice.Name}.";
        OnPropertyChanged(nameof(Current));
        state.NotifyDataChanged();
    }
}

public sealed class SettlementChoice(SettlementMatch match, string name, ShopSettlementSettingsViewModel owner)
{
    public string Code { get; } = match.Code;

    public string Name { get; } = string.Concat(name[..1].ToUpperInvariant(), name[1..]);

    public string Detail { get; } = $"код {match.Code} · {match.Stores} магазина · напр. {match.ExampleStore}";

    public IAsyncRelayCommand ChooseCommand => new AsyncRelayCommand(() => owner.ChooseAsync(this));
}
