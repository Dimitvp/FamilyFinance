using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Insurance;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Insurance;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// The yearly statement from the insurer ("Състояние на личната сметка"): money waiting to be invested, the units and
/// price of each fund, and the premiums paid so far. Prefilled from the last one, so only the new numbers are typed.
/// </summary>
public sealed partial class PolicyStatementEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private Guid _policyId;

    [ObservableProperty] private string _asOf = string.Empty;
    [ObservableProperty] private string _cash = string.Empty;
    [ObservableProperty] private string _paidIn = string.Empty;
    [ObservableProperty] private string _paidInHint = string.Empty;

    public override string Title => "Ново извлечение";

    public override double Width => 720;

    public ObservableCollection<StatementFundRow> Funds { get; } = [];

    public async Task InitializeAsync(Guid policyId)
    {
        _policyId = policyId;
        var money = await scopes.RunAsync(sp => sp.GetRequiredService<PolicyPaymentsService>().CheckAsync(policyId, CancellationToken.None));
        var last = money.Statements[^1];
        AsOf = DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        Cash = string.Empty;
        PaidIn = money.PaidInNow?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        PaidInHint = money.PaidInNow is { } p
            ? $"Предложено: внесеното до {last.AsOf:dd.MM.yyyy} + преводите след това = {Formats.Money(p)}. Провери със сбора на „Платена сума“ в погасителния план."
            : "Сборът на „Платена сума“ в погасителния план до датата на извлечението.";
        Funds.Clear();
        foreach (var f in last.Funds)
        {
            Funds.Add(new StatementFundRow(f.Fund, f.Isin, f.Units, f.Price));
        }
    }

    [RelayCommand]
    private void AddFund() => Funds.Add(new StatementFundRow(string.Empty, null, null, null));

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (!DateOnly.TryParseExact(AsOf.Trim(), ["dd.MM.yyyy", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var asOf))
        {
            Error = "Датата е като 27.02.2027.";
            return;
        }

        if (Numbers.Parse(Cash) is not { } cash || cash < 0m)
        {
            Error = "Въведи „Суми, които изчакват инвестиция“ (0, ако няма).";
            return;
        }

        var funds = new List<FundHolding>();
        foreach (var f in Funds.Where(f => !string.IsNullOrWhiteSpace(f.Name)))
        {
            if (Numbers.Parse(f.Units) is not { } units || Numbers.Parse(f.Price) is not { } price)
            {
                Error = $"„{f.Name}“: въведи брой дялове и стойност на дял.";
                return;
            }

            funds.Add(new FundHolding(f.Name.Trim(), f.Isin, units, price));
        }

        var paid = string.IsNullOrWhiteSpace(PaidIn) ? null : Numbers.Parse(PaidIn);
        try
        {
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<PolicyPaymentsService>().RecordStatementAsync(_policyId, new PolicyValuation(asOf, cash, funds, paid), CancellationToken.None);
                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
        }
    }
}

/// <summary>One fund of the statement: units and the price of one unit.</summary>
public sealed partial class StatementFundRow(string name, string? isin, decimal? units, decimal? price) : ObservableObject
{
    [ObservableProperty] private string _name = name;
    [ObservableProperty] private string _units = units?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty;
    [ObservableProperty] private string _price = price?.ToString("0.00##", CultureInfo.InvariantCulture) ?? string.Empty;

    public string? Isin { get; } = isin;
}
