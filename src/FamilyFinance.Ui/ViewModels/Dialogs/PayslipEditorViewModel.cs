using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Payroll;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

public sealed record Choice<T>(T Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Payslip editor: header fields plus an editable table of lines, with live totals that must match the slip.</summary>
public sealed partial class PayslipEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private Guid? _editingId;

    [ObservableProperty]
    private string _employer = string.Empty;

    [ObservableProperty]
    private string _year = DateTime.Today.Year.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    private Choice<int>? _month;

    [ObservableProperty]
    private string _baseSalary = string.Empty;

    [ObservableProperty]
    private string _insurableIncome = string.Empty;

    [ObservableProperty]
    private string _statedNet = string.Empty;

    [ObservableProperty]
    private OwnerOption? _owner;

    [ObservableProperty]
    private string _totals = string.Empty;

    [ObservableProperty]
    private bool _totalsMatch;

    public override string Title => _editingId is null ? "Нов фиш" : "Фиш за заплата";

    public override double Width => 980;

    public bool IsEditing => _editingId is not null;

    public IReadOnlyList<Choice<int>> MonthChoices { get; } =
        Enumerable.Range(1, 12).Select(m => new Choice<int>(m, Formats.Bulgarian.DateTimeFormat.GetMonthName(m))).ToList();

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public ObservableCollection<PayslipLineRow> Lines { get; } = [];

    /// <summary>New slip: copies the lines of the latest one (amounts kept), since most months repeat.</summary>
    public async Task InitializeForNewAsync(Guid? copyFrom)
    {
        await LoadOwnersAsync();
        Owner = Owners.FirstOrDefault(o => o.MemberId == state.Filter.MemberId) ?? Owners.FirstOrDefault();
        Month = MonthChoices[DateTime.Today.Month - 1];
        if (copyFrom is { } id)
        {
            var source = await scopes.RunAsync(sp => sp.GetRequiredService<PayrollService>().GetForEditAsync(id, CancellationToken.None));
            Fill(source with { Month = source.Month % 12 + 1, Year = source.Month == 12 ? source.Year + 1 : source.Year });
        }
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadOwnersAsync();
        Fill(await scopes.RunAsync(sp => sp.GetRequiredService<PayrollService>().GetForEditAsync(id, CancellationToken.None)));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private void AddLine(string? kind)
    {
        var lineKind = Enum.TryParse<PayslipLineKind>(kind, out var parsed) ? parsed : PayslipLineKind.Earning;
        AddRow(new PayslipLine(0, string.Empty, lineKind, PayPurpose.None, 0m));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (!TryBuild(out var input, out var problem))
        {
            Error = problem;
            return;
        }

        try
        {
            await scopes.RunAsync(async sp =>
            {
                var service = sp.GetRequiredService<PayrollService>();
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
            await sp.GetRequiredService<PayrollService>().DeleteAsync(id, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }

    private void Fill(PayslipInput input)
    {
        Owner = Owners.FirstOrDefault(o => o.MemberId == input.OwnerMemberId) ?? Owners.FirstOrDefault();
        Employer = input.Employer;
        Year = input.Year.ToString(CultureInfo.InvariantCulture);
        Month = MonthChoices[input.Month - 1];
        BaseSalary = Number(input.BaseSalary);
        InsurableIncome = Number(input.InsurableIncome);
        StatedNet = Number(input.StatedNet);
        Lines.Clear();
        foreach (var line in input.Lines)
        {
            AddRow(line);
        }

        Recalculate();
    }

    private void AddRow(PayslipLine line)
    {
        var row = new PayslipLineRow(line, Remove);
        row.PropertyChanged += OnLineChanged;
        Lines.Add(row);
        Recalculate();
    }

    private void Remove(PayslipLineRow row)
    {
        row.PropertyChanged -= OnLineChanged;
        Lines.Remove(row);
        Recalculate();
    }

    private void OnLineChanged(object? sender, PropertyChangedEventArgs e) => Recalculate();

    partial void OnStatedNetChanged(string value) => Recalculate();

    private void Recalculate()
    {
        decimal Sum(PayslipLineKind kind) => Lines.Where(l => l.Kind.Value == kind).Sum(l => Parse(l.Amount) ?? 0m);
        var gross = Sum(PayslipLineKind.Earning);
        var deductions = Sum(PayslipLineKind.Deduction);
        var net = gross - deductions;
        TotalsMatch = Parse(StatedNet) == net;
        Totals = $"Бруто {Formats.Money(gross)} − удръжки {Formats.Money(deductions)} = нето {Formats.Money(net)}"
            + (TotalsMatch ? "  ✓ съвпада с фиша" : $"  ≠ {Formats.Money(Parse(StatedNet) ?? 0m)} на фиша");
    }

    private bool TryBuild(out PayslipInput input, out string problem)
    {
        input = null!;
        if (!int.TryParse(Year, NumberStyles.None, CultureInfo.InvariantCulture, out var year) || Month is null)
        {
            problem = "Избери година и месец.";
            return false;
        }

        if (Parse(BaseSalary) is not { } baseSalary || Parse(InsurableIncome) is not { } insurable || Parse(StatedNet) is not { } net)
        {
            problem = "Попълни основна заплата, осигурителен доход и сума за получаване.";
            return false;
        }

        var lines = new List<PayslipLine>();
        foreach (var row in Lines)
        {
            if (Parse(row.Amount) is not { } amount)
            {
                problem = $"Сумата на ред „{row.Name}“ не е число.";
                return false;
            }

            var code = int.TryParse(row.Code, NumberStyles.None, CultureInfo.InvariantCulture, out var c) ? c : 0;
            lines.Add(new PayslipLine(code, row.Name, row.Kind.Value, row.Purpose.Value, amount, Parse(row.Rate), string.IsNullOrWhiteSpace(row.Quantity) ? null : row.Quantity.Trim()));
        }

        input = new PayslipInput(Owner?.MemberId, Employer, year, Month.Value, baseSalary, insurable, net, lines);
        problem = string.Empty;
        return true;
    }

    internal static decimal? Parse(string? text) =>
        decimal.TryParse(text?.Replace(" ", string.Empty, StringComparison.Ordinal).Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string Number(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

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

/// <summary>One editable line of the slip.</summary>
public sealed partial class PayslipLineRow : ObservableObject
{
    public static IReadOnlyList<Choice<PayslipLineKind>> KindChoices { get; } =
    [
        new(PayslipLineKind.Earning, "Начисление"),
        new(PayslipLineKind.Benefit, "В натура"),
        new(PayslipLineKind.Deduction, "Удръжка"),
        new(PayslipLineKind.EmployerContribution, "Работодател"),
    ];

    public static IReadOnlyList<Choice<PayPurpose>> PurposeChoices { get; } =
    [
        new(PayPurpose.None, "—"),
        new(PayPurpose.IncomeTax, "Данък ДДФЛ"),
        new(PayPurpose.StatePension, "I стълб (ДОО пенсия)"),
        new(PayPurpose.SecondPillarPension, "II стълб (УПФ)"),
        new(PayPurpose.Health, "Здравно"),
        new(PayPurpose.SicknessAndMaternity, "Болнични и майчинство"),
        new(PayPurpose.Unemployment, "Безработица"),
        new(PayPurpose.WorkAccident, "Трудова злополука"),
        new(PayPurpose.SocialSecurity, "ДОО общо"),
        new(PayPurpose.Insurance, "Застраховка"),
    ];

    [ObservableProperty]
    private string _code;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private Choice<PayslipLineKind> _kind;

    [ObservableProperty]
    private Choice<PayPurpose> _purpose;

    [ObservableProperty]
    private string _amount;

    [ObservableProperty]
    private string _rate;

    [ObservableProperty]
    private string _quantity;

    public PayslipLineRow(PayslipLine line, Action<PayslipLineRow> remove)
    {
        ArgumentNullException.ThrowIfNull(line);
        _code = line.Code == 0 ? string.Empty : line.Code.ToString(CultureInfo.InvariantCulture);
        _name = line.Name;
        _kind = KindChoices.First(k => k.Value == line.Kind);
        _purpose = PurposeChoices.First(p => p.Value == line.Purpose);
        _amount = line.Amount.ToString("0.00", CultureInfo.InvariantCulture);
        _rate = line.Rate?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _quantity = line.Quantity ?? string.Empty;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public IRelayCommand RemoveCommand { get; }
}
