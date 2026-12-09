using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Assets;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Calculators;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>„Имоти“: each home or property to let — value over time, what is owed, rent, costs and return.</summary>
public sealed partial class PropertiesPageViewModel(AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<AssetEditorViewModel> newEditor)
    : PageViewModel(state)
{
    [ObservableProperty]
    private bool _hasProperties;

    public override string Title => "Имоти";

    public ObservableCollection<PropertyCard> Properties { get; } = [];

    public override async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var filter = State.Filter;
        var properties = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<PropertyService>().ListAsync(filter, today, CancellationToken.None));
        Properties.Clear();
        foreach (var p in properties)
        {
            Properties.Add(new PropertyCard(p, EditAsync));
        }

        HasProperties = Properties.Count > 0;
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = newEditor();
        await editor.InitializeAsync(null, AssetKind.RealEstate);
        dialogs.Show(editor);
    }

    private async Task EditAsync(Guid id)
    {
        var editor = newEditor();
        await editor.InitializeAsync(id);
        dialogs.Show(editor);
    }
}

public sealed class PropertyCard
{
    public PropertyCard(PropertyView property, Func<Guid, Task> edit)
    {
        ArgumentNullException.ThrowIfNull(property);
        var p = property;
        Name = p.Name;
        Kind = p.Kind == AssetKind.Home ? "жилище" : "под наем";
        Value = Formats.Money(p.Value);
        ValuedOn = $"оценка към {p.ValuedOn.ToString("dd.MM.yyyy", Formats.Bulgarian)}";
        Gain = p.Gain is { } gain
            ? $"{(gain >= 0m ? "+" : "−")}{Formats.Money(Math.Abs(gain))} ({p.GainPercent!.Value.ToString("0.#", Formats.Bulgarian)} %)"
              + (p.GainPercentPerYear is { } perYear ? $" · {perYear.ToString("0.#", Formats.Bulgarian)} % на година" : string.Empty)
            : "въведи цена на покупка";
        IsGainUp = p.Gain is not < 0m;
        Owed = p.LoanRemaining is { } owed ? $"{Formats.Money(owed)} ({p.LoanName})" : "без кредит";
        Equity = Formats.Money(p.Equity);
        HasRent = p.Rent > 0m;
        Rent = $"{Formats.Money(p.Rent)} наем · {Formats.Money(p.Costs)} разходи за {PropertyService.Months} месеца";
        if (p.Yield is { } y)
        {
            NetYield = $"{y.NetYieldPercent.ToString("0.00", Formats.Bulgarian)} % нетно";
            Payback = y.PaybackYears is { } years ? $"изплаща се за {years.ToString("0.0", Formats.Bulgarian)} г." : "не се изплаща";
            IsGoodYield = y.IsGood;
            Verdict = y.IsGood
                ? $"Над {RentalYield.GoodNetYieldPercent:0} % нетно — по „Умни пари“ това е добра доходност."
                : $"Под {RentalYield.GoodNetYieldPercent:0} % нетно — по „Умни пари“ добре е над {RentalYield.GoodNetYieldPercent:0} % и изплащане до {RentalYield.GoodPaybackYears:0} г.";
        }

        RentTax = $"Данък върху наема ≈ {Formats.Money(p.RentTax)} за годината: 10 % върху наема след 10 % признати разходи (чл. 31 ЗДДФЛ), авансово всяко тримесечие, ако наемателят не е фирма (чл. 44). Ориентир, не данъчен съвет.";
        NoRentNote = p.Kind == AssetKind.RealEstate && p.Details.RentCategoryId is null
            ? "Избери категорията на наема в „Промени“, за да се види доходността."
            : null;
        History = [.. p.History.OrderByDescending(h => h.ValuedOn).Select(h => $"{h.ValuedOn.ToString("dd.MM.yyyy", Formats.Bulgarian)} — {Formats.Money(h.Value)}")];
        EditCommand = new AsyncRelayCommand(() => edit(p.Id));
    }

    public string Name { get; }

    public string Kind { get; }

    public string Value { get; }

    public string ValuedOn { get; }

    public string Gain { get; }

    public bool IsGainUp { get; }

    public string Owed { get; }

    public string Equity { get; }

    public bool HasRent { get; }

    public string Rent { get; }

    public string NetYield { get; } = string.Empty;

    public string Payback { get; } = string.Empty;

    public bool IsGoodYield { get; }

    public string Verdict { get; } = string.Empty;

    public string RentTax { get; }

    public string? NoRentNote { get; }

    public bool HasNoRentNote => NoRentNote is not null;

    public IReadOnlyList<string> History { get; }

    public bool HasHistory => History.Count > 1;

    public IAsyncRelayCommand EditCommand { get; }
}
