using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Insurance;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>"Застраховки": unit-linked life policies — paid, left, value today, on surrender and at the end.</summary>
public sealed partial class InsurancePageViewModel(AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<InsurancePolicyEditorViewModel> newEditor,
    Func<PolicyStatementEditorViewModel> newStatement)
    : PageViewModel(state)
{
    [ObservableProperty]
    private bool _hasData;

    public override string Title => "Застраховки";

    public ObservableCollection<PolicyCard> Policies { get; } = [];

    public override async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (overviews, payments) = await scopes.RunAsync(async sp =>
        {
            var list = await sp.GetRequiredService<InsuranceService>().GetOverviewAsync(State.Filter, today, CancellationToken.None);
            var checks = new Dictionary<Guid, PolicyMoney>();
            foreach (var o in list)
            {
                checks[o.Id] = await sp.GetRequiredService<PolicyPaymentsService>().CheckAsync(o.Id, CancellationToken.None);
            }

            return (list, checks);
        });
        Policies.Clear();
        foreach (var o in overviews)
        {
            Policies.Add(new PolicyCard(o, Edit, payments.GetValueOrDefault(o.Id), AddStatement, RemoveStatement, today));
        }

        HasData = Policies.Count > 0;
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = newEditor();
        await editor.InitializeForNewAsync();
        dialogs.Show(editor);
    }

    private async void AddStatement(Guid id)
    {
        var editor = newStatement();
        await editor.InitializeAsync(id);
        dialogs.Show(editor);
    }

    private async void RemoveStatement(Guid id, DateOnly asOf)
    {
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<PolicyPaymentsService>().RemoveStatementAsync(id, asOf, CancellationToken.None);
            return true;
        });
        State.NotifyDataChanged();
    }

    private async void Edit(Guid id)
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }
}

public sealed class PolicyCard
{
    public string PaymentsSummary { get; } = string.Empty;

    public IReadOnlyList<string> Payments { get; } = [];

    public bool HasPayments => PaymentsSummary.Length > 0;

    /// <summary>What the insurer holds now: the last statement plus the transfers after it.</summary>
    public string MoneyNow { get; } = string.Empty;

    /// <summary>Paid in so far, waiting to be invested and the gain — from the last statement plus the transfers after it.</summary>
    public string MoneyBreakdown { get; } = string.Empty;

    /// <summary>One point per yearly statement plus today: value against premiums paid.</summary>
    public IReadOnlyList<ChartPoint> Growth { get; } = [];

    public bool HasGrowth => Growth.Count > 1;

    public IReadOnlyList<PolicyStatementRow> Statements { get; } = [];

    public IRelayCommand? AddStatementCommand { get; }

    public PolicyCard(InsuranceOverview o, Action<Guid> edit, PolicyMoney? payments = null,
        Action<Guid>? addStatement = null, Action<Guid, DateOnly>? removeStatement = null, DateOnly? today = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (addStatement is not null)
        {
            AddStatementCommand = new RelayCommand(() => addStatement(o.Id));
        }

        if (payments is not null)
        {
            MoneyNow = Formats.Money(payments.Now);
            MoneyBreakdown = $"Чакат инвестиция: {Formats.Money(payments.WaitingNow)}"
                + (payments.PaidInNow is { } paidNow
                    ? $" · внесени премии: {Formats.Money(paidNow)} · {GainText(payments.Now - paidNow, paidNow)}"
                    : " · за доходност въведи „Внесени премии общо“ в извлечението");
            var canRemove = payments.Statements.Count > 1 && removeStatement is not null;
            Statements = payments.Statements
                .Reverse()
                .Select(s => new PolicyStatementRow(s, canRemove ? new RelayCommand(() => removeStatement!(o.Id, s.AsOf)) : null))
                .ToList();
            var points = payments.Statements
                .Where(s => s.PaidIn is not null)
                .Select(s => new ChartPoint(s.AsOf, (double)s.Total, (double)s.PaidIn!.Value))
                .ToList();
            if (payments.PaidInNow is { } paid && today is { } day && points.Count > 0 && day > points[^1].Day)
            {
                points.Add(new ChartPoint(day, (double)payments.Now, (double)paid));
            }

            Growth = points;
            Payments = payments.TransfersSince.Select(t => $"{t.On:dd.MM.yyyy}  {Formats.Money(t.Amount)}" + (t.From is { } from ? $"  от {from}" : string.Empty)).ToList();
            PaymentsSummary = payments.AccountName is null
                ? "Не намирам сметка от вид „Застраховка с инвестиция“ за полицата — преводите към нея се добавят към извлечението."
                : $"Извлечение от {payments.StatementDate:dd.MM.yyyy}: {Formats.Money(payments.StatementTotal)}"
                  + (payments.TransfersSince.Count == 0
                      ? $" + няма преводи към „{payments.AccountName}“ след него."
                      : $" + {payments.TransfersSince.Count} превода към „{payments.AccountName}“ след него ({Formats.Money(payments.TransfersSince.Sum(t => t.Amount))}).")
                  + " Без промяната в цените на фондовете от датата на извлечението — застрахователят не ги публикува.";
        }

        Title = $"{o.Insurer} · полица {o.Number}";
        PricesHint = $"Цените на дяловете публикува {o.Insurer} на сайта си (стойности на инвестиционните фондове), а точното състояние е в годишното извлечение.";
        Subtitle = $"{o.Start:dd.MM.yyyy} – {o.End:dd.MM.yyyy} · {o.InsuranceYear}-та година от {o.TotalInstalments / o.InstalmentsPerYear} · застрахователна сума {Formats.Money(o.SumInsured)}";
        Progress = o.InstalmentsPaid;
        ProgressMax = o.TotalInstalments;
        Paid = Formats.Money(o.Paid);
        PaidDetail = $"{o.InstalmentsPaid} от {o.TotalInstalments} вноски по {Formats.Money(o.Instalment)} (по графика)";
        Remaining = Formats.Money(o.Remaining);
        RemainingDetail = $"{o.TotalInstalments - o.InstalmentsPaid} вноски до {o.End:MM.yyyy}";
        Value = Formats.Money(o.Valuation.Total);
        var gain = o.Valuation.Total - o.PaidByValuation;
        ValueDetail = $"към {o.Valuation.AsOf:dd.MM.yyyy}; {(gain >= 0 ? "+" : "−")}{Formats.Money(Math.Abs(gain))} спрямо платеното дотогава ({Formats.Money(o.PaidByValuation)})";
        Surrender = Formats.Money(o.SurrenderToday.Value);
        SurrenderDetail = $"удръжка {Pct(o.SurrenderToday.FeePercent)} от дяловете = {Formats.Money(o.SurrenderToday.Fee)}";

        HasFeeChange = o.FeeChange is not null;
        if (o.FeeChange is { } change && o.UntilFeeChange is { } until)
        {
            FeeChangeTitle = $"На {change.Date:dd.MM.yyyy} започва {change.InsuranceYear}-та година и таксите падат";
            FeeChangeText =
                $"Сега: откупна такса {Pct(o.SurrenderToday.FeePercent)} от дяловете и годишна административна такса {Pct(o.AdminFeeNowPercent)} от стойността. "
                + $"От {change.Date:dd.MM.yyyy}: при откуп {Pct(change.FeePercent)}, годишно {Pct(o.AdminFeeLaterPercent)}. "
                + $"Ако изчакаш дотогава (при 0 % доходност): ще платиш още {Formats.Money(until.Paid)}, ще бъдат удържани {Formats.Money(until.Charges)} такси "
                + $"(вкл. {Pct(o.AdminFeeNowPercent)} в края на годината) и откупът би бил ≈ {Formats.Money(change.Value)}. "
                + $"Без новите вноски това са ≈ {Formats.Money(change.Value - until.Paid)} срещу {Formats.Money(o.SurrenderToday.Value)} при откуп днес. "
                + $"Не е ясно от условията дали таксата в края на годината се взема и при откуп преди нея — питай {o.Insurer}.";
        }

        Scenarios = o.Scenarios.Select(s => new PolicyScenarioRow(s, o.AlternativeName)).ToList();
        ScenarioNote =
            $"Доходността е годишна, след разходите на самите фондове, и е допускане. В полицата се приспадат таксите по условията ({Formats.Money(o.YearlyFixedFee)} годишно, "
            + $"{Pct(o.AdminFeeNowPercent)} до {o.EarlyYears}-та година и {Pct(o.AdminFeeLaterPercent)} след това) и рисковата премия (рискова ставка × застрахователна сума минус сметката — допускане за базата). "
            + $"{o.AlternativeName}: откупната стойност днес + същите вноски, TER {Pct(o.AlternativeTerPercent)}, без брокерски комисиони. "
            + $"{o.AlternativeName} няма покритие при смърт ({Formats.Money(o.SumInsured)} по полицата). Сценарий, не препоръка.";

        Funds = o.Valuation.Funds.Select(f => new PolicyFundRow(f.Fund, f.Isin ?? string.Empty, f.Units.ToString("N4", Formats.Bulgarian), Formats.Money(f.Price), Formats.Money(f.Value))).ToList();
        Cash = Formats.Money(o.Valuation.Cash);
        EditCommand = new RelayCommand(() => edit(o.Id));
    }

    public string Title { get; }

    public string PricesHint { get; } = string.Empty;

    public string Subtitle { get; }

    public double Progress { get; }

    public double ProgressMax { get; }

    public string Paid { get; }

    public string PaidDetail { get; }

    public string Remaining { get; }

    public string RemainingDetail { get; }

    public string Value { get; }

    public string ValueDetail { get; }

    public string Surrender { get; }

    public string SurrenderDetail { get; }

    public bool HasFeeChange { get; }

    public string FeeChangeTitle { get; } = string.Empty;

    public string FeeChangeText { get; } = string.Empty;

    public IReadOnlyList<PolicyScenarioRow> Scenarios { get; }

    public string ScenarioNote { get; }

    public IReadOnlyList<PolicyFundRow> Funds { get; }

    public string Cash { get; }

    public IRelayCommand EditCommand { get; }

    internal static string GainText(decimal gain, decimal paid) =>
        $"доходност {(gain >= 0 ? "+" : "−")}{Formats.Money(Math.Abs(gain))}" + (paid > 0 ? $" ({(gain / paid).ToString("+0.0%;−0.0%", Formats.Bulgarian)})" : string.Empty);

    internal static string Pct(decimal percent) => (percent / 100m).ToString("0.##%", Formats.Bulgarian);
}

public sealed class PolicyScenarioRow(PolicyScenario s, string alternativeName)
{
    public string Return { get; } = $"{s.AnnualReturnPercent.ToString("0.#", Formats.Bulgarian)} % годишно";

    public string PolicyValue { get; } = Formats.Money(s.Policy.Value);

    public string PolicyDetail { get; } = $"още {Formats.Money(s.Policy.Paid)} вноски · {Formats.Money(s.Policy.Charges)} такси";

    public string Alternative { get; } = $"{alternativeName}: {Formats.Money(s.Alternative)}";
}

public sealed record PolicyFundRow(string Fund, string Isin, string Units, string Price, string Value);

/// <summary>One yearly statement: date, value, waiting cash, premiums paid and the gain over them.</summary>
public sealed class PolicyStatementRow(PolicyValuation s, IRelayCommand? remove)
{
    public string AsOf { get; } = s.AsOf.ToString("dd.MM.yyyy", Formats.Bulgarian);

    public string Total { get; } = Formats.Money(s.Total);

    public string Cash { get; } = Formats.Money(s.Cash);

    public string PaidIn { get; } = s.PaidIn is { } p ? Formats.Money(p) : "—";

    public string Gain { get; } = s.Gain is { } g ? PolicyCard.GainText(g, s.PaidIn!.Value).Replace("доходност ", string.Empty, StringComparison.Ordinal) : "—";

    public bool IsLoss { get; } = s.Gain < 0;

    public IRelayCommand? RemoveCommand { get; } = remove;

    public bool CanRemove => RemoveCommand is not null;
}
