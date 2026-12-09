using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Insurance;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Insurance;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>Policy editor: contract, latest statement (units and prices) and the charges from the general conditions.</summary>
public sealed partial class InsurancePolicyEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private static readonly string[] DateFormats = ["dd.MM.yyyy", "yyyy-MM-dd"];

    private Guid? _editingId;

    [ObservableProperty] private OwnerOption? _owner;
    [ObservableProperty] private string _number = string.Empty;
    [ObservableProperty] private string _insurer = string.Empty;
    [ObservableProperty] private string _start = string.Empty;
    [ObservableProperty] private string _termYears = string.Empty;
    [ObservableProperty] private string _instalment = string.Empty;
    [ObservableProperty] private string _instalmentsPerYear = "4";
    [ObservableProperty] private string _sumInsured = string.Empty;
    [ObservableProperty] private string _valuationDate = string.Empty;
    [ObservableProperty] private string _cash = "0";
    [ObservableProperty] private string _yearlyFixedFee = "0";
    [ObservableProperty] private string _adminFeeEarly = "0";
    [ObservableProperty] private string _adminFeeLate = "0";
    [ObservableProperty] private string _earlyYears = "0";
    [ObservableProperty] private string _surrenderFees = string.Empty;
    [ObservableProperty] private string _surrenderAdmin = "0";
    [ObservableProperty] private string _riskRates = string.Empty;

    public override string Title => _editingId is null ? "Нова застраховка" : "Застраховка";

    public override double Width => 900;

    public bool IsEditing => _editingId is not null;

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public ObservableCollection<FundHoldingRow> Funds { get; } = [];

    public async Task InitializeForNewAsync()
    {
        await LoadOwnersAsync();
        Owner = Owners.FirstOrDefault(o => o.MemberId == state.Filter.MemberId) ?? Owners.FirstOrDefault();
        ValuationDate = DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        AddFund();
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadOwnersAsync();
        var p = await scopes.RunAsync(sp => sp.GetRequiredService<InsuranceService>().GetForEditAsync(id, CancellationToken.None));
        Owner = Owners.FirstOrDefault(o => o.MemberId == p.OwnerMemberId);
        Number = p.Number;
        Insurer = p.Insurer;
        Start = p.Start.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        TermYears = Text(p.TermYears);
        Instalment = Text(p.Instalment);
        InstalmentsPerYear = Text(p.InstalmentsPerYear);
        SumInsured = Text(p.SumInsured);
        ValuationDate = p.Valuation.AsOf.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        Cash = Text(p.Valuation.Cash);
        Funds.Clear();
        foreach (var f in p.Valuation.Funds)
        {
            Funds.Add(new FundHoldingRow(f.Fund, f.Isin ?? string.Empty, Text(f.Units), Text(f.Price), RemoveFund));
        }

        YearlyFixedFee = Text(p.Terms.YearlyFixedFee);
        AdminFeeEarly = Text(p.Terms.AdminFeeEarlyPercent);
        AdminFeeLate = Text(p.Terms.AdminFeeLatePercent);
        EarlyYears = Text(p.Terms.EarlyYears);
        SurrenderFees = string.Join("; ", p.Terms.SurrenderFeePercents.Select(Text));
        SurrenderAdmin = Text(p.Terms.SurrenderAdminPercent);
        RiskRates = string.Join("; ", p.Terms.RiskRates.Select(Text));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private void AddFund() => Funds.Add(new FundHoldingRow(string.Empty, string.Empty, "0", "0", RemoveFund));

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        InsurancePolicyInput input;
        try
        {
            input = Build();
        }
        catch (FormatException ex)
        {
            Error = ex.Message;
            return;
        }

        try
        {
            await scopes.RunAsync(async sp =>
            {
                var service = sp.GetRequiredService<InsuranceService>();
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
    private async Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<InsuranceService>().DeleteAsync(id, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }

    private void RemoveFund(FundHoldingRow row) => Funds.Remove(row);

    private InsurancePolicyInput Build()
    {
        var funds = Funds
            .Where(f => !string.IsNullOrWhiteSpace(f.Fund))
            .Select(f => new FundHolding(f.Fund.Trim(), string.IsNullOrWhiteSpace(f.Isin) ? null : f.Isin.Trim(), Dec(f.Units, $"дялове на {f.Fund}"), Dec(f.Price, $"цена на {f.Fund}")))
            .ToList();
        var terms = new PolicyTerms(
            Dec(YearlyFixedFee, "годишна такса"),
            Dec(AdminFeeEarly, "административна такса в първите години"),
            Dec(AdminFeeLate, "административна такса след това"),
            Int(EarlyYears, "брой първи години"),
            List(SurrenderFees, "откупни такси"),
            Dec(SurrenderAdmin, "такса при откуп след това"),
            List(RiskRates, "рискови ставки"));
        var valuation = new PolicyValuation(Date(ValuationDate, "дата на извлечението"), Dec(Cash, "сума в сметка"), funds);
        return new InsurancePolicyInput(Owner?.MemberId, Number, Insurer, Date(Start, "начало"), Int(TermYears, "срок"), Dec(Instalment, "вноска"),
            Int(InstalmentsPerYear, "вноски на година"), Dec(SumInsured, "застрахователна сума"), terms, valuation);
    }

    private static List<decimal> List(string text, string field) =>
        text.Split([';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(t => Dec(t, field)).ToList();

    private static DateOnly Date(string text, string field) =>
        DateOnly.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new FormatException($"„{field}“: въведи дата като 01.03.2021.");

    private static int Int(string text, string field) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : throw new FormatException($"„{field}“ трябва да е цяло число.");

    private static decimal Dec(string text, string field) =>
        PayslipEditorViewModel.Parse(text) ?? throw new FormatException($"„{field}“ трябва да е число.");

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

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

public sealed partial class FundHoldingRow : ObservableObject
{
    [ObservableProperty] private string _fund;
    [ObservableProperty] private string _isin;
    [ObservableProperty] private string _units;
    [ObservableProperty] private string _price;

    public FundHoldingRow(string fund, string isin, string units, string price, Action<FundHoldingRow> remove)
    {
        _fund = fund;
        _isin = isin;
        _units = units;
        _price = price;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public IRelayCommand RemoveCommand { get; }
}
