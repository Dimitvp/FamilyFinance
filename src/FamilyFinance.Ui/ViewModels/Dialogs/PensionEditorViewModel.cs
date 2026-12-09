using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Pensions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Pensions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>All pension inputs, as NOI and the УПФ statement report them.</summary>
public sealed partial class PensionEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private static readonly string[] DateFormats = ["dd.MM.yyyy", "MM.yyyy", "yyyy-MM-dd", "yyyy-MM"];

    private Guid? _editingId;

    [ObservableProperty] private OwnerOption? _owner;
    [ObservableProperty] private string _retirementDate = string.Empty;
    [ObservableProperty] private string _requiredServiceYears = "40";
    [ObservableProperty] private string _stateAsOf = string.Empty;
    [ObservableProperty] private string _serviceYears = string.Empty;
    [ObservableProperty] private string _serviceMonths = "0";
    [ObservableProperty] private string _coefficient = string.Empty;
    [ObservableProperty] private string _reducedCoefficient = string.Empty;
    [ObservableProperty] private string _nationalAverageIncome = string.Empty;
    [ObservableProperty] private string _accrualPercent = "1.35";
    [ObservableProperty] private bool _hasSecondPillar = true;
    [ObservableProperty] private string _fund = string.Empty;
    [ObservableProperty] private string _pillarAsOf = string.Empty;
    [ObservableProperty] private string _balance = string.Empty;
    [ObservableProperty] private string _feePercent = "3.75";
    [ObservableProperty] private string _payoutYears = "18";

    public override string Title => "Данни за пенсията";

    public override double Width => 760;

    public bool IsEditing => _editingId is not null;

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public async Task InitializeForNewAsync()
    {
        await LoadOwnersAsync();
        Owner = Owners.FirstOrDefault(o => o.MemberId == state.Filter.MemberId) ?? Owners.FirstOrDefault();
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadOwnersAsync();
        var p = await scopes.RunAsync(sp => sp.GetRequiredService<PensionService>().GetForEditAsync(id, CancellationToken.None));
        Owner = Owners.FirstOrDefault(o => o.MemberId == p.OwnerMemberId);
        RetirementDate = p.RetirementDate.ToString("MM.yyyy", CultureInfo.InvariantCulture);
        RequiredServiceYears = Text(p.RequiredServiceYears);
        StateAsOf = p.State.AsOf.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        ServiceYears = Text(p.State.ServiceYears);
        ServiceMonths = Text(p.State.ServiceMonths);
        Coefficient = Text(p.State.IndividualCoefficient);
        ReducedCoefficient = Text(p.State.ReducedCoefficient);
        NationalAverageIncome = Text(p.State.NationalAverageIncome);
        AccrualPercent = Text(p.State.AccrualPercentPerYear);
        HasSecondPillar = p.SecondPillar is not null;
        if (p.SecondPillar is { } pillar)
        {
            Fund = pillar.Fund;
            PillarAsOf = pillar.AsOf.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            Balance = Text(pillar.Balance);
            FeePercent = Text(pillar.FeePercent);
            PayoutYears = Text(pillar.PayoutYears);
        }

        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        PensionProfileInput input;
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
                var service = sp.GetRequiredService<PensionService>();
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
            await sp.GetRequiredService<PensionService>().DeleteAsync(id, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }

    private PensionProfileInput Build()
    {
        var stateData = new StatePensionData(
            Date(StateAsOf, "дата на данните от НОИ"),
            Int(ServiceYears, "стаж — години"),
            Int(ServiceMonths, "стаж — месеци"),
            Dec(Coefficient, "индивидуален коефициент"),
            Dec(ReducedCoefficient, "намален коефициент"),
            Dec(NationalAverageIncome, "СОД"),
            Dec(AccrualPercent, "% за година стаж"));
        var pillar = HasSecondPillar
            ? new SecondPillarData(Fund.Trim(), Date(PillarAsOf, "дата на партидата"), Dec(Balance, "натрупани средства"), Dec(FeePercent, "такса"), Int(PayoutYears, "години изплащане"))
            : null;
        return new PensionProfileInput(Owner?.MemberId, Date(RetirementDate, "пенсиониране"), Int(RequiredServiceYears, "нужен стаж"), stateData, pillar);
    }

    private static DateOnly Date(string text, string field) =>
        DateOnly.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new FormatException($"„{field}“: въведи дата като 01.06.2026 или 06.2026.");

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
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }
    }
}
