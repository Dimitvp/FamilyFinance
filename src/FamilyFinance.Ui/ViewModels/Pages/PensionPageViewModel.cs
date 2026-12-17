using FamilyFinance.Application.Queries;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Law;
using FamilyFinance.Application.Pensions;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Pensions;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>"Пенсия": state pension (I pillar) and the УПФ account (II pillar), projected to retirement in today's money.</summary>
public sealed partial class PensionPageViewModel(
    AppState state,
    IScoped<IPensionService> pensions,
    IScoped<IStatutoryRatesService> statutoryRates,
    IScoped<IRetirementInvestmentsService> retirementInvestments,
    IDialogHost dialogs, Func<PensionEditorViewModel> newEditor)
    : PageViewModel(state)
{
    private Guid? _profileId;

    private BuyBackRates _buyBackRates = Domain.Law.StatutoryRates.BulgariaDefaults()[^1].BuyBack;

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private string _todayPension = string.Empty;

    [ObservableProperty]
    private string _todayDetail = string.Empty;

    [ObservableProperty]
    private string _serviceNow = string.Empty;

    [ObservableProperty]
    private string _serviceDetail = string.Empty;

    [ObservableProperty]
    private string _pillarBalance = string.Empty;

    [ObservableProperty]
    private string _pillarDetail = string.Empty;

    [ObservableProperty]
    private string _retirement = string.Empty;

    [ObservableProperty]
    private string _retirementDetail = string.Empty;

    [ObservableProperty]
    private string _stateNote = string.Empty;

    [ObservableProperty]
    private bool _hasPillar;

    [ObservableProperty]
    private string _pillarContribution = string.Empty;

    [ObservableProperty]
    private string _pillarNote = string.Empty;

    [ObservableProperty]
    private string _totalRange = string.Empty;

    [ObservableProperty]
    private string _totalNote = string.Empty;

    [ObservableProperty]
    private bool _hasShortfall;

    [ObservableProperty]
    private string _shortfall = string.Empty;

    public override string Title => "Пенсия";

    public ObservableCollection<StateScenarioRow> StateScenarios { get; } = [];

    public ObservableCollection<PillarScenarioRow> PillarScenarios { get; } = [];

    /// <summary>I + II pillar + investments per real-return scenario.</summary>
    public ObservableCollection<RetirementIncomeRow> IncomeRows { get; } = [];

    [ObservableProperty]
    private string _incomeNote = string.Empty;

    public override async Task LoadAsync()
    {
        var overviews = await pensions.RunAsync(service => service.GetOverviewAsync(State.Filter, CancellationToken.None));
        _buyBackRates = (await statutoryRates.RunAsync(service => service.InForceAsync(CancellationToken.None))).BuyBack;
        StateScenarios.Clear();
        PillarScenarios.Clear();
        var o = overviews.Count > 0 ? overviews[0] : null;
        HasData = o is not null;
        _profileId = o?.ProfileId;
        if (o is null)
        {
            return;
        }

        TodayPension = Formats.Money(o.Today.MonthlyPension);
        TodayDetail = $"по НОИ към {o.StateAsOf:dd.MM.yyyy}: ИК {Number(o.Today.Coefficient, 4)} × {Number(o.Today.Percent, 2)} %";
        ServiceNow = Duration(o.ServiceNowMonths);
        ServiceDetail = $"при пенсиониране: {Duration(o.ServiceAtRetirementMonths)} от нужни {o.RequiredServiceYears} г.";
        Retirement = Formats.Bulgarian.TextInfo.ToTitleCase(o.RetirementDate.ToString("MMMM yyyy", Formats.Bulgarian));
        RetirementDetail = $"след {Duration(o.MonthsToRetirement)}";

        StateScenarios.Add(new StateScenarioRow($"ИК остава {Number(o.IndividualCoefficient, 4)}, както е днес", o.KeepCoefficient));
        if (o.CurrentTrend is { } trend && o.CurrentIncomeRatio is { } ratio)
        {
            StateScenarios.Add(new StateScenarioRow($"доходът остава {Number(ratio, 2)} × средния, както по последния фиш", trend));
        }

        StateNote = $"Пенсия = СОД × ИК × % за стаж ({Number(o.AccrualPercentPerYear, 2)} % на година). "
            + $"СОД {Formats.Money(o.NationalAverageIncome)} по НОИ; ИК е намален ×{Number(o.Reduction, 3)} заради II стълб. "
            + "Всичко е в днешни пари; приема се осигуряване без прекъсване до пенсията.";

        HasShortfall = o.ShortfallMonths > 0;
        var buyBack = ServiceBuyBack.For(o.ShortfallMonths, o.KeepCoefficient.MonthlyPension, _buyBackRates);
        Shortfall = !HasShortfall ? string.Empty
            : $"Към датата на пенсиониране недостигат {Duration(o.ShortfallMonths)} стаж (нужни {o.RequiredServiceYears} г.). Възможности по КСО:\n"
              + (buyBack.Allowed
                  ? $"• Откупуване (чл. 9а, ал. 2): до 5 г., заявява се в заявлението за пенсия, НОИ изчислява сумата, плаща се изцяло от теб и се брои за стаж III категория. "
                    + $"По сегашните параметри - {Formats.Money(buyBack.CostPerMonth)} на месец ({Number(_buyBackRates.PensionsFundRate * 100m, 1)} % от {Formats.Money(_buyBackRates.MinimumInsurableIncome)} минимален осигурителен доход за самоосигуряващите се; сменя се в Настройки → Законови стойности) "
                    + $"× {buyBack.MissingMonths} месеца ≈ {Formats.Money(buyBack.Cost)}"
                    + (buyBack.PaybackMonths is { } back ? $", колкото {Number(back, 1)} месечни пенсии. " : ". ")
                    + "Сумата ще е по-голяма, когато минималният доход порасне до тогава.\n"
                  : "• Откупуване (чл. 9а, ал. 2): не е възможно - може най-много 5 г.\n")
              + $"• Работа до пълния стаж: с осигуряване без прекъсване {o.RequiredServiceYears} г. се събират през {o.FullServiceDate.ToString("MMMM yyyy", Formats.Bulgarian)}.\n"
              + "• Пенсия на 67 г. с поне 15 г. действителен стаж (чл. 68, ал. 3).\n"
              + "Пенсията може да се получава и при продължаване на работа.";

        HasPillar = o.SecondPillar is not null;
        if (o.SecondPillar is { } pillar)
        {
            PillarBalance = Formats.Money(pillar.Balance);
            PillarDetail = $"{pillar.Fund}, към {pillar.AsOf:dd.MM.yyyy}";
            PillarContribution = $"Вноска {Formats.Money(pillar.MonthlyContribution)} на месец ({pillar.ContributionSource}), минус такса {Number(pillar.FeePercent, 2)} %.";
            PillarNote = $"Доходността е реална (над инфлацията, след таксите) и е допускане, не прогноза. Месечната сума приема изплащане за {pillar.PayoutYears} г. - точната пожизнена пенсия фондът смята по своите таблици.";
            foreach (var s in pillar.Scenarios)
            {
                PillarScenarios.Add(new PillarScenarioRow(s));
            }
        }
        else
        {
            PillarBalance = "-";
            PillarDetail = "няма данни за II стълб";
        }

        var stateLow = StateScenarios.Min(s => s.Value);
        var stateHigh = StateScenarios.Max(s => s.Value);
        var pillarLow = o.SecondPillar?.Scenarios.Min(s => s.MonthlyPayout) ?? 0m;
        var pillarHigh = o.SecondPillar?.Scenarios.Max(s => s.MonthlyPayout) ?? 0m;
        TotalRange = $"{Formats.Money(stateLow + pillarLow)} - {Formats.Money(stateHigh + pillarHigh)}";
        TotalNote = "Най-ниското съчетание от двата стълба до най-високото. Без инвестициите - те са в „Доход при пенсиониране“ отдолу.";

        var investments = await retirementInvestments.RunAsync(service => service.ProjectAsync(o.RetirementDate, CancellationToken.None, o.OwnerMemberId is { } member ? OwnerFilter.Of(member) : null));
        var keep = o.KeepCoefficient.MonthlyPension;
        IncomeRows.Clear();
        foreach (var inv in investments.Scenarios)
        {
            var upf = o.SecondPillar?.Scenarios.FirstOrDefault(s => s.RealReturnPercent == inv.RealReturnPercent)?.MonthlyPayout ?? 0m;
            IncomeRows.Add(new RetirementIncomeRow(inv.RealReturnPercent, keep, upf, inv));
        }

        IncomeNote = $"Инвестиции днес {Formats.Money(investments.ValueToday)} + {Formats.Money(investments.MonthlyInvesting)} на месец "
            + $"(средно от нетните покупки за последните 12 месеца или от първата покупка) още {Duration(investments.Months)}, със същата реална доходност като II стълб. "
            + $"Месечният доход е {Number(investments.WithdrawalRatePercent, 0)} % от сумата годишно („правилото на 4 %“ - допускане, не гаранция). "
            + "Държавната пенсия е при ИК както е днес. Всичко е в днешни пари."
            + (investments.Excluded.Count > 0 ? " Не са включени: " + string.Join(", ", investments.Excluded) + "." : string.Empty);
    }

    [RelayCommand]
    private async Task EditAsync()
    {
        var editor = newEditor();
        if (_profileId is { } id)
        {
            await editor.InitializeForEditAsync(id);
        }
        else
        {
            await editor.InitializeForNewAsync();
        }

        dialogs.Show(editor);
    }

    internal static string Duration(int months) => (months / 12, months % 12) switch
    {
        (var y, 0) => $"{y} г.",
        (0, var m) => $"{m} м.",
        var (y, m) => $"{y} г. {m} м.",
    };

    private static string Number(decimal value, int decimals) => value.ToString("N" + decimals, Formats.Bulgarian);
}

public sealed class StateScenarioRow(string title, StatePensionEstimate estimate)
{
    public string Title { get; } = title;

    public decimal Value { get; } = estimate.MonthlyPension;

    public string Pension { get; } = Formats.Money(estimate.MonthlyPension);

    public string Detail { get; } = $"ИК след намалението {estimate.Coefficient.ToString("N4", Formats.Bulgarian)} · {estimate.ServiceYears.ToString("N2", Formats.Bulgarian)} г. стаж = {estimate.Percent.ToString("N2", Formats.Bulgarian)} %";
}

public sealed class PillarScenarioRow(SecondPillarEstimate estimate)
{
    public string Return { get; } = $"{estimate.RealReturnPercent.ToString("N1", Formats.Bulgarian)} % реална доходност";

    public string Balance { get; } = Formats.Money(estimate.BalanceAtRetirement);

    public string Monthly { get; } = Formats.Money(estimate.MonthlyPayout);
}

/// <summary>Monthly income at retirement in one scenario: the state pension, the УПФ and the investments.</summary>
public sealed class RetirementIncomeRow(decimal realReturn, decimal state, decimal pillar, InvestmentScenario investments)
{
    public string Scenario { get; } = $"{realReturn.ToString("0.#", Formats.Bulgarian)} % реално";

    public string State { get; } = Formats.Money(state);

    public string Pillar { get; } = Formats.Money(pillar);

    public string Investments { get; } = Formats.Money(investments.MonthlyIncome);

    public string InvestmentsDetail { get; } = $"от {Formats.Money(investments.ValueAtRetirement)}";

    public string Total { get; } = Formats.Money(state + pillar + investments.MonthlyIncome);
}
