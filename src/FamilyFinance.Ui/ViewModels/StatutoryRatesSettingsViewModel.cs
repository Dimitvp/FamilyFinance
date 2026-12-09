using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Law;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// Settings → Законови стойности: the yearly figures of the social-security and tax laws, one set per date they apply
/// from. A new budget is a new row, not a new version of the app.
/// </summary>
public sealed partial class StatutoryRatesSettingsViewModel(IScopeRunner scopes, AppState state) : ViewModelBase
{
    [ObservableProperty] private string? _status;

    public ObservableCollection<StatutoryRatesRow> Rows { get; } = [];

    public async Task LoadAsync()
    {
        var views = await scopes.RunAsync(sp => sp.GetRequiredService<StatutoryRatesService>().ListAsync(CancellationToken.None));
        Rows.Clear();
        foreach (var v in views)
        {
            Rows.Add(new StatutoryRatesRow(v.Id, v.Values, v.InForce, this));
        }
    }

    /// <summary>A new row from today, copied from the figures in force, to correct with the new budget's ones.</summary>
    [RelayCommand]
    private async Task AddAsync()
    {
        var draft = await scopes.RunAsync(sp => sp.GetRequiredService<StatutoryRatesService>().DraftNextAsync(CancellationToken.None));
        Rows.Insert(0, new StatutoryRatesRow(null, draft, inForce: false, this));
        Status = "Нов ред от днес с досегашните стойности — поправи ги по новия бюджет и запази.";
    }

    internal async Task SaveAsync(StatutoryRatesRow row)
    {
        if (row.ToInput() is not { } input)
        {
            Status = "Попълни всички числа (процентите като 14,8) и дата във вида дд.мм.гггг.";
            return;
        }

        await RunAsync(async s =>
        {
            await s.SaveAsync(row.Id, input, CancellationToken.None);
            return $"Запазено: стойностите от {input.ValidFrom.ToString("dd.MM.yyyy", Formats.Bulgarian)}.";
        });
    }

    internal async Task DeleteAsync(StatutoryRatesRow row)
    {
        if (row.Id is not { } id)
        {
            Rows.Remove(row);
            Status = null;
            return;
        }

        await RunAsync(async s =>
        {
            await s.DeleteAsync(id, CancellationToken.None);
            return "Редът е изтрит.";
        });
    }

    private async Task RunAsync(Func<StatutoryRatesService, Task<string>> work)
    {
        try
        {
            Status = await scopes.RunAsync(sp => work(sp.GetRequiredService<StatutoryRatesService>()));
            state.NotifyDataChanged();
            await LoadAsync();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Status = ex.Message;
        }
    }
}

/// <summary>One set of figures, editable in place; percentages as the laws print them (14,8).</summary>
public sealed partial class StatutoryRatesRow : ObservableObject
{
    private readonly StatutoryRatesSettingsViewModel _owner;

    [ObservableProperty] private string _validFrom;
    [ObservableProperty] private string _minimumInsurableIncome;
    [ObservableProperty] private string _pensionsFundPercent;
    [ObservableProperty] private string _employeePercent;
    [ObservableProperty] private string _taxPercent;
    [ObservableProperty] private string _maximumInsurableIncome;
    [ObservableProperty] private string _source;

    public StatutoryRatesRow(Guid? id, StatutoryRatesInput values, bool inForce, StatutoryRatesSettingsViewModel owner)
    {
        _owner = owner;
        Id = id;
        InForce = inForce;
        _validFrom = values.ValidFrom.ToString("dd.MM.yyyy", Formats.Bulgarian);
        _minimumInsurableIncome = Number(values.MinimumInsurableIncome);
        _pensionsFundPercent = Number(values.PensionsFundPercent);
        _employeePercent = Number(values.EmployeeContributionsPercent);
        _taxPercent = Number(values.IncomeTaxPercent);
        _maximumInsurableIncome = Number(values.MaximumInsurableIncome);
        _source = values.Source ?? string.Empty;
    }

    public Guid? Id { get; }

    public bool InForce { get; }

    public StatutoryRatesInput? ToInput() =>
        DateOnly.TryParseExact(ValidFrom.Trim(), "dd.MM.yyyy", Formats.Bulgarian, System.Globalization.DateTimeStyles.None, out var from)
        && Numbers.Parse(MinimumInsurableIncome) is { } min && Numbers.Parse(PensionsFundPercent) is { } pensions
        && Numbers.Parse(EmployeePercent) is { } employee && Numbers.Parse(TaxPercent) is { } tax && Numbers.Parse(MaximumInsurableIncome) is { } max
            ? new StatutoryRatesInput(from, min, pensions, employee, tax, max, Source)
            : null;

    [RelayCommand]
    private Task Save() => _owner.SaveAsync(this);

    [RelayCommand]
    private Task Delete() => _owner.DeleteAsync(this);

    private static string Number(decimal value) => value.ToString("0.####", Formats.Bulgarian);
}
