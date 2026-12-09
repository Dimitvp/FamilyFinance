using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Payroll;
using FamilyFinance.Ui.Controls;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>"Заплата": where each month's gross goes — net, tax, the two pension pillars, health — and what the employer adds.</summary>
public sealed partial class PayrollPageViewModel(
    AppState state,
    IScopeRunner scopes,
    IDialogHost dialogs,
    Func<PayslipEditorViewModel> newEditor,
    Func<IncomeSourceEditorViewModel> newIncomeEditor)
    : PageViewModel(state)
{
    private IReadOnlyList<int> _years = [];

    [ObservableProperty]
    private int _year = DateTime.Today.Year;

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private string _gross = string.Empty;

    [ObservableProperty]
    private string _net = string.Empty;

    [ObservableProperty]
    private string _withheld = string.Empty;

    [ObservableProperty]
    private string _withheldShare = string.Empty;

    [ObservableProperty]
    private string _labourCost = string.Empty;

    [ObservableProperty]
    private string _employerShare = string.Empty;

    [ObservableProperty]
    private string _secondPillarYear = string.Empty;

    [ObservableProperty]
    private string _statePensionYear = string.Empty;

    [ObservableProperty]
    private string _benefitsYear = string.Empty;

    public override string Title => "Заплата";

    public ObservableCollection<PaySegment> Per100 { get; } = [];

    public ObservableCollection<PayslipRow> Months { get; } = [];

    public ObservableCollection<IncomeRow> Incomes { get; } = [];

    public override async Task LoadAsync()
    {
        var overview = await scopes.RunAsync(sp => sp.GetRequiredService<PayrollService>().GetOverviewAsync(Year, State.Filter, CancellationToken.None));
        var incomes = await scopes.RunAsync(sp => sp.GetRequiredService<IncomeSourceService>().ListAsync(State.Filter, CancellationToken.None));
        Incomes.Clear();
        foreach (var income in incomes)
        {
            Incomes.Add(new IncomeRow(income, EditIncome));
        }

        _years = overview.Years;
        Year = overview.Year;
        PreviousYearCommand.NotifyCanExecuteChanged();
        NextYearCommand.NotifyCanExecuteChanged();

        Months.Clear();
        Per100.Clear();
        HasData = overview.Total is not null;
        if (overview.Total is not { } total)
        {
            return;
        }

        var deductions = total.Gross - total.Net;
        Gross = Formats.Money(total.Gross);
        Net = Formats.Money(total.Net);
        Withheld = Formats.Money(deductions);
        WithheldShare = $"{Percent(deductions, total.Gross)} от брутото";
        LabourCost = Formats.Money(total.TotalLabourCost);
        EmployerShare = $"работодателят добавя {Formats.Money(total.EmployerContributions)} отгоре";
        SecondPillarYear = $"{Formats.Money(total.SecondPillar + total.EmployerSecondPillar)}  (ти {Formats.Money(total.SecondPillar)} + работодател {Formats.Money(total.EmployerSecondPillar)})";
        StatePensionYear = Formats.Money(total.StatePension);
        BenefitsYear = Formats.Money(total.Benefits);

        foreach (var segment in Segments(total, perHundred: true))
        {
            Per100.Add(segment);
        }

        var scale = overview.Months.Max(m => (double)m.Gross);
        foreach (var month in overview.Months)
        {
            Months.Add(new PayslipRow(month, Segments(month, perHundred: false), scale, Edit));
        }
    }

    internal static IReadOnlyList<PaySegment> Segments(PayslipSummary s, bool perHundred)
    {
        (PayGroup Group, decimal Value)[] parts =
        [
            (PayVisuals.Net, s.Net),
            (PayVisuals.IncomeTax, s.IncomeTax),
            (PayVisuals.StatePension, s.StatePension),
            (PayVisuals.SecondPillar, s.SecondPillar),
            (PayVisuals.Health, s.Health),
            (PayVisuals.OtherSocial, s.OtherSocial),
            (PayVisuals.Insurance, s.Insurance),
        ];
        return parts
            .Where(p => p.Value > 0)
            .Select(p =>
            {
                var shown = perHundred && s.Gross > 0 ? p.Value * 100m / s.Gross : p.Value;
                return new PaySegment(p.Group.Name, p.Group.Color, (double)shown, Formats.Money(shown), Percent(p.Value, s.Gross));
            })
            .ToList();
    }

    private static string Percent(decimal part, decimal whole) =>
        whole == 0 ? "—" : (part / whole).ToString("P1", Formats.Bulgarian);

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private async Task PreviousYearAsync()
    {
        Year = _years.Where(y => y < Year).DefaultIfEmpty(Year).Max();
        await LoadAsync();
    }

    private bool CanGoPrevious() => _years.Any(y => y < Year);

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextYearAsync()
    {
        Year = _years.Where(y => y > Year).DefaultIfEmpty(Year).Min();
        await LoadAsync();
    }

    private bool CanGoNext() => _years.Any(y => y > Year);

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = newEditor();
        await editor.InitializeForNewAsync(Months.LastOrDefault()?.Id);
        dialogs.Show(editor);
    }

    [RelayCommand]
    private async Task AddIncomeAsync()
    {
        var editor = newIncomeEditor();
        await editor.InitializeForNewAsync();
        dialogs.Show(editor);
    }

    private async void EditIncome(Guid id)
    {
        var editor = newIncomeEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }

    private async void Edit(Guid id)
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }
}

public sealed class IncomeRow(IncomeSourceView income, Action<Guid> edit)
{
    public string Name { get; } = income.Name;

    public string Net { get; } = Formats.Money(income.NetMonthly);

    public string Gross { get; } = income.Gross switch
    {
        null => "бруто: неизвестно",
        var g when income.IsGrossEstimated => $"бруто ≈ {Formats.Money(g.Value)} (оценка)",
        var g => $"бруто {Formats.Money(g.Value)}",
    };

    public string Yearly { get; } = $"{Formats.Money(income.NetMonthly * 12)} нето за 12 месеца";

    public IRelayCommand EditCommand { get; } = new RelayCommand(() => edit(income.Id));
}

public sealed record PaySegment(string Name, string Color, double Value, string Amount, string Percent) : IDonutSlice
{
    public bool IsHighlighted => false;
}

public sealed class PayslipRow
{
    public PayslipRow(PayslipSummary s, IReadOnlyList<PaySegment> segments, double scale, Action<Guid> edit)
    {
        Id = s.Id;
        Month = Formats.Bulgarian.TextInfo.ToTitleCase(Formats.Bulgarian.DateTimeFormat.GetMonthName(s.Month));
        Gross = Formats.Money(s.Gross);
        Net = Formats.Money(s.Net);
        Segments = segments;
        Scale = scale;
        InsurableIncome = $"осиг. доход {Formats.Money(s.InsurableIncome)}";
        Benefits = s.Benefits > 0 ? $"+ {Formats.Money(s.Benefits)} в натура" : string.Empty;
        HasSlipError = s.NetDiscrepancy != 0;
        SlipError = HasSlipError ? $"Редовете не дават нетото: разлика {Formats.Money(s.NetDiscrepancy)}" : string.Empty;
        (Received, ReceivedState) = s.ReceivedDifference switch
        {
            null => ("няма приход „Salary“ следващия месец", ReceiptState.Missing),
            0m => ($"преведени {Formats.Money(s.ReceivedOnAccount!.Value)} ✓", ReceiptState.Matches),
            var d => ($"преведени {Formats.Money(s.ReceivedOnAccount!.Value)} ({(d > 0 ? "+" : string.Empty)}{Formats.Money(d.Value)})", ReceiptState.Differs),
        };
        EditCommand = new RelayCommand(() => edit(s.Id));
    }

    public Guid Id { get; }

    public string Month { get; }

    public string Gross { get; }

    public string Net { get; }

    public IReadOnlyList<PaySegment> Segments { get; }

    public double Scale { get; }

    public string InsurableIncome { get; }

    public string Benefits { get; }

    public bool HasSlipError { get; }

    public string SlipError { get; }

    public string Received { get; }

    public ReceiptState ReceivedState { get; }

    public bool ReceivedDiffers => ReceivedState != ReceiptState.Matches;

    public IRelayCommand EditCommand { get; }
}

public enum ReceiptState
{
    Matches,
    Differs,
    Missing,
}
