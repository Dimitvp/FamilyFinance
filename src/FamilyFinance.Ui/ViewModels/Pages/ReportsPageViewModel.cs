using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>Стойне's monthly statements: „Отчет за приходите и разходите“ (what happened) and „Месечен бюджет“ (plan against actual).</summary>
public enum ReportKind
{
    Statement,
    Budget,
    Balance,
    Health,
}

public sealed partial class ReportsPageViewModel(AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<Dialogs.AssetEditorViewModel> newAssetEditor)
    : PageViewModel(state)
{
    [ObservableProperty]
    private ReportKind _kind;

    [ObservableProperty]
    private string _netWorth = string.Empty;

    [ObservableProperty]
    private bool _isNetWorthNegative;

    [ObservableProperty]
    private string _liquidNetWorth = string.Empty;

    [ObservableProperty]
    private bool _isLiquidNegative;

    [ObservableProperty]
    private string _liquidDetail = string.Empty;

    [ObservableProperty]
    private string _balanceSummary = string.Empty;

    [ObservableProperty]
    private string _notIncluded = string.Empty;

    [ObservableProperty]
    private string _totalIncome = string.Empty;

    [ObservableProperty]
    private string _totalExpenses = string.Empty;

    [ObservableProperty]
    private string _netCashFlow = string.Empty;

    [ObservableProperty]
    private string _savingsRate = string.Empty;

    [ObservableProperty]
    private bool _isNegative;

    [ObservableProperty]
    private string _budgetNote = string.Empty;

    [ObservableProperty]
    private string? _error;

    public override string Title => "Отчети по Стойне";

    public bool ShowsStatement
    {
        get => Kind == ReportKind.Statement;
        set => Select(value, ReportKind.Statement);
    }

    public bool ShowsBudget
    {
        get => Kind == ReportKind.Budget;
        set => Select(value, ReportKind.Budget);
    }

    /// <summary>„Личен баланс“ is a snapshot of today, not of the chosen month.</summary>
    public bool ShowsBalance
    {
        get => Kind == ReportKind.Balance;
        set => Select(value, ReportKind.Balance);
    }

    /// <summary>„Финансово здраве“: like the balance, a picture of today.</summary>
    public bool ShowsHealth
    {
        get => Kind == ReportKind.Health;
        set => Select(value, ReportKind.Health);
    }

    public bool ShowsMonth => Kind is not (ReportKind.Balance or ReportKind.Health);

    [ObservableProperty]
    private string _healthScore = "—";

    [ObservableProperty]
    private string _healthVerdict = string.Empty;

    public ObservableCollection<HealthPartRow> HealthParts { get; } = [];

    public ObservableCollection<BalanceGroupRow> FinancialAssets { get; } = [];

    public ObservableCollection<BalanceGroupRow> PersonalAssets { get; } = [];

    public ObservableCollection<BalanceGroupRow> Liabilities { get; } = [];

    public ObservableCollection<LoanRow> Loans { get; } = [];

    /// <summary>"Кой кредит първо": shown when at least one loan has an installment and a rate.</summary>
    public DebtPayoffCard Payoff { get; } = new();

    [ObservableProperty]
    private string _financialTotal = string.Empty;

    [ObservableProperty]
    private string _personalTotal = string.Empty;

    [ObservableProperty]
    private string _liabilitiesTotal = string.Empty;

    public ObservableCollection<StatementRow> Income { get; } = [];

    public ObservableCollection<StatementRow> Expenses { get; } = [];

    public ObservableCollection<BudgetRowViewModel> BudgetIncome { get; } = [];

    public ObservableCollection<BudgetRowViewModel> BudgetExpenses { get; } = [];

    public override async Task LoadAsync()
    {
        var (statement, budget, balance) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<IReportQueries>().IncomeStatementAsync(State.Month.Year, State.Month.Month, State.Filter, CancellationToken.None),
            await sp.GetRequiredService<BudgetService>().GetAsync(State.Month.Year, State.Month.Month, State.Filter, CancellationToken.None),
            await sp.GetRequiredService<IBalanceSheetService>().GetAsync(State.Filter, DateOnly.FromDateTime(DateTime.Today), CancellationToken.None)));
        ShowBalance(balance);
        await ShowHealthAsync(balance);

        Income.Clear();
        foreach (var line in statement.Income)
        {
            Income.Add(new StatementRow(line, isIncome: true));
        }

        Expenses.Clear();
        foreach (var line in statement.Expenses)
        {
            Expenses.Add(new StatementRow(line, isIncome: false));
        }

        TotalIncome = Formats.Money(statement.TotalIncome);
        TotalExpenses = Formats.Money(statement.TotalExpenses);
        NetCashFlow = Formats.Money(statement.NetCashFlow);
        IsNegative = statement.NetCashFlow < 0m;
        SavingsRate = statement.SavingsRatePercent is { } rate
            ? $"{rate.ToString("0.0", Formats.Bulgarian)} % от приходите остават" + (rate < 10m ? " — Стойне съветва поне 10 %" : string.Empty)
            : string.Empty;

        BudgetIncome.Clear();
        BudgetExpenses.Clear();
        foreach (var row in budget.Rows)
        {
            (row.IsIncome ? BudgetIncome : BudgetExpenses).Add(new BudgetRowViewModel(row));
        }

        BudgetNote = budget.IsSaved
            ? $"План: остават {Formats.Money(budget.PlannedNet)} · реално: {Formats.Money(budget.ActualNet)}"
            : "Още няма бюджет за този месец. „Средно“ е средното от предните 3 месеца — натисни „Попълни от средното“ и коригирай.";
    }

    partial void OnKindChanged(ReportKind value)
    {
        OnPropertyChanged(nameof(ShowsStatement));
        OnPropertyChanged(nameof(ShowsBudget));
        OnPropertyChanged(nameof(ShowsBalance));
        OnPropertyChanged(nameof(ShowsHealth));
        OnPropertyChanged(nameof(ShowsMonth));
    }

    [ObservableProperty]
    private string? _goldStatus;

    /// <summary>Revalues gold and silver at the best buyback among each product's dealer pages today.</summary>
    [RelayCommand]
    private async Task RefreshGoldAsync()
    {
        GoldStatus = "Чета цените от търговците…";
        var result = await scopes.RunAsync(sp => sp.GetRequiredService<Application.Assets.GoldValuationService>().RefreshAsync(CancellationToken.None));
        GoldStatus = result.Assets.Count == 0
            ? "Няма злато или сребро с цена от търговец — отвори актива и попълни брой и страница на продукта."
            : string.Join(Environment.NewLine, result.Assets.Select(Describe));
        if (result.Updated > 0)
        {
            await LoadAsync();
        }
    }

    private static string Describe(Application.Assets.AssetBuyback a)
    {
        var dealers = string.Join(" · ", a.Dealers.Select(d => d.Buyback is { } b
            ? $"{d.Dealer}: изкупува {Formats.Money(b, "EUR")}, продава {Formats.Money(d.Buy ?? 0m, "EUR")}"
            : $"{d.Dealer}: {d.Problem}"));
        return a.Best is null ? $"{a.Asset}: не успях да прочета цената ({dealers})." : $"{a.Asset}: {dealers} → по {a.Best.Dealer}.";
    }

    [RelayCommand]
    private async Task AddAssetAsync()
    {
        var editor = newAssetEditor();
        await editor.InitializeAsync(null);
        dialogs.Show(editor);
    }

    private async void EditAsset(Guid id)
    {
        var editor = newAssetEditor();
        await editor.InitializeAsync(id);
        dialogs.Show(editor);
    }

    private void Select(bool selected, ReportKind kind)
    {
        if (selected)
        {
            Kind = kind;
        }
    }

    private async Task ShowHealthAsync(BalanceSheet sheet)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var last = EmergencyCoverage.LastCompleteMonth(today);
        var (trend, balances) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<ITransactionQueries>().GetTrendAsync(last.Year, last.Month, EmergencyCoverage.Window, State.Filter, CancellationToken.None),
            await sp.GetRequiredService<IAccountQueries>().GetBalancesAsync(State.Filter, CancellationToken.None)));
        var fund = balances.Where(b => b.IsEmergencyFund && b.Currency == Formats.BaseCurrency).Sum(b => b.Value);
        var invested = sheet.Lines
            .Where(l => l.Section == BalanceSection.FinancialAssets && (l.Group.StartsWith("Инвестиции", StringComparison.Ordinal) || l.Group.StartsWith("Застраховки", StringComparison.Ordinal)))
            .Sum(l => l.AmountEur);
        var health = FinancialHealth.Assess(new HealthInputs(
            EmergencyCoverage.Of(fund, trend).Months, trend, sheet.Loans.Sum(l => l.LastInstallment ?? 0m), invested));
        HealthScore = health.Score is { } score ? score.ToString(Formats.Bulgarian) : "—";
        HealthVerdict = health.Verdict;
        HealthParts.Clear();
        foreach (var part in health.Parts)
        {
            HealthParts.Add(new HealthPartRow(part));
        }
    }

    private void ShowBalance(BalanceSheet sheet)
    {
        Fill(FinancialAssets, sheet, BalanceSection.FinancialAssets);
        Fill(PersonalAssets, sheet, BalanceSection.PersonalAssets);
        Fill(Liabilities, sheet, BalanceSection.Liabilities);
        Loans.Clear();
        foreach (var loan in sheet.Loans)
        {
            Loans.Add(new LoanRow(loan));
        }

        Payoff.Show(sheet.Loans);

        FinancialTotal = Formats.Money(sheet.FinancialAssets);
        PersonalTotal = Formats.Money(sheet.PersonalAssets);
        LiabilitiesTotal = Formats.Money(sheet.Liabilities);
        NetWorth = Formats.Money(sheet.NetWorth);
        IsNetWorthNegative = sheet.NetWorth < 0m;
        BalanceSummary = sheet.FinancialSharePercent is { } share
            ? $"Финансовите активи са {share.ToString("0.0", Formats.Bulgarian)} % от всички активи — Стойне съветва делът им да расте."
            : string.Empty;
        if (sheet.Liquidity is { } liquidity)
        {
            LiquidNetWorth = Formats.Money(liquidity.LiquidNetWorth);
            IsLiquidNegative = liquidity.LiquidNetWorth < 0m;
            LiquidDetail = $"Бързи пари {Formats.Money(liquidity.Cash)} + инвестиции {Formats.Money(liquidity.Investments)} − задължения {Formats.Money(liquidity.Debts)}. "
                + $"Отделно, бавно за продаване: {Formats.Money(sheet.Illiquid)} (имоти, злато, застраховки, вещи).";
        }

        NotIncluded = sheet.NotIncluded.Count == 0 ? string.Empty : "Не са включени (друга валута): " + string.Join(", ", sheet.NotIncluded);
    }

    private void Fill(ObservableCollection<BalanceGroupRow> target, BalanceSheet sheet, BalanceSection section)
    {
        target.Clear();
        foreach (var group in sheet.Lines.Where(l => l.Section == section).GroupBy(l => l.Group))
        {
            target.Add(new BalanceGroupRow(group.Key, group.Select(l => new BalanceItemRow(l, EditAsset)).ToList()));
        }
    }

    /// <summary>Empties every planned amount of the month and saves, so the month has no budget again.</summary>
    [RelayCommand]
    private async Task ClearBudgetAsync()
    {
        foreach (var row in BudgetIncome.Concat(BudgetExpenses))
        {
            row.Planned = string.Empty;
        }

        await SaveBudgetAsync();
    }

    [RelayCommand]
    private void FillFromAverage()
    {
        foreach (var row in BudgetIncome.Concat(BudgetExpenses).Where(r => string.IsNullOrWhiteSpace(r.Planned)))
        {
            row.UseSuggestion();
        }
    }

    [RelayCommand]
    private async Task SaveBudgetAsync()
    {
        Error = null;
        var rows = BudgetIncome.Concat(BudgetExpenses).ToList();
        if (rows.FirstOrDefault(r => !r.IsValid) is { } bad)
        {
            Error = $"„{bad.Name}“: въведи сума, напр. 450 или 450,50.";
            return;
        }

        // "Other" sits on both sides; the plan keeps one amount per row, so other income is not planned separately.
        var planned = rows.GroupBy(r => r.Group).ToDictionary(g => g.Key, g => g.Select(r => r.PlannedAmount).FirstOrDefault(a => a is not null));
        try
        {
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<BudgetService>().SaveAsync(State.Month.Year, State.Month.Month, planned, CancellationToken.None);
                return true;
            });
            await LoadAsync();
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
        }
    }
}

public sealed class StatementRow(StatementLine line, bool isIncome)
{
    public string Name { get; } = BudgetGroupNames.Of(line.Group, isIncome);

    public string Amount { get; } = Formats.Money(line.AmountEur);

    public string Share { get; } = line.SharePercent.ToString("0.0", Formats.Bulgarian) + " %";

    /// <summary>Bar width as a share (0–1) for the inline bar.</summary>
    public double Bar { get; } = (double)Math.Clamp(line.SharePercent / 100m, 0m, 1m);
}

public sealed partial class BudgetRowViewModel : ObservableObject
{
    private readonly BudgetRow _row;

    [ObservableProperty]
    private string _planned;

    public BudgetRowViewModel(BudgetRow row)
    {
        _row = row;
        Name = BudgetGroupNames.Of(row.Group, row.IsIncome);
        Actual = Formats.Money(row.Actual);
        Suggested = row.Suggested == 0m ? "—" : Formats.Money(row.Suggested);
        _planned = row.Planned is { } p ? p.ToString("0.##", Formats.Bulgarian) : string.Empty;
    }

    public BudgetGroup Group => _row.Group;

    public string Name { get; }

    public string Actual { get; }

    public string Suggested { get; }

    public bool IsValid => string.IsNullOrWhiteSpace(Planned) || Numbers.TryParse(Planned, out var v) && v >= 0m;

    public decimal? PlannedAmount => string.IsNullOrWhiteSpace(Planned) ? null : Numbers.Parse(Planned);

    /// <summary>Planned minus actual, as saved; blue when on plan, orange when over (expenses) or short (income).</summary>
    public string Difference => _row.Difference is { } d ? (d >= 0m ? "+" : "−") + Formats.Money(Math.Abs(d)) : string.Empty;

    public bool IsOff => _row.IsOff;

    public bool HasDifference => _row.Difference is not null;

    public void UseSuggestion()
    {
        if (_row.Suggested > 0m)
        {
            Planned = _row.Suggested.ToString("0", Formats.Bulgarian);
        }
    }
}

public sealed class BalanceGroupRow(string name, IReadOnlyList<BalanceItemRow> items)
{
    public string Name { get; } = name;

    public string Total { get; } = Formats.Money(items.Sum(i => i.Value));

    public IReadOnlyList<BalanceItemRow> Items { get; } = items;
}

public sealed class BalanceItemRow
{
    public BalanceItemRow(BalanceLine line, Action<Guid> edit)
    {
        Name = line.Name;
        Value = line.AmountEur;
        Amount = Formats.Money(line.AmountEur);
        Note = line.Note ?? string.Empty;
        IsEditable = line.AssetId is not null;
        EditCommand = new RelayCommand(() => edit(line.AssetId!.Value), () => IsEditable);
    }

    public string Name { get; }

    public decimal Value { get; }

    public string Amount { get; }

    public string Note { get; }

    public bool IsEditable { get; }

    public IRelayCommand EditCommand { get; }
}

public sealed class LoanRow(LoanLine loan)
{
    public string Name { get; } = loan.Name;

    public string Remaining { get; } = Formats.Money(loan.Remaining);

    public string Installment { get; } = loan.LastInstallment is { } i ? Formats.Money(i) + " / мес." : "няма вноски";

    public string End { get; } = loan.MonthsLeft is { } m && loan.EstimatedEnd is { } end
        ? $"≈ {m} вноски, до {end.ToString("MM.yyyy", Formats.Bulgarian)}"
        : string.Empty;
}

/// <summary>
/// Which loan to pay off first: the bank's schedule against two ways of adding an extra monthly amount.
/// Recomputed as the amount is typed.
/// </summary>
public sealed partial class DebtPayoffCard : ObservableObject
{
    private IReadOnlyList<Debt> _debts = [];

    [ObservableProperty]
    private string _extraPerMonth = "100";

    public bool IsVisible => _debts.Count > 0;

    public ObservableCollection<PayoffRow> Plans { get; } = [];

    [ObservableProperty]
    private string _order = string.Empty;

    [ObservableProperty]
    private string _missing = string.Empty;

    public void Show(IReadOnlyList<LoanLine> loans)
    {
        ArgumentNullException.ThrowIfNull(loans);
        _debts = [.. loans.Select(l => l.AsDebt).OfType<Debt>()];
        var without = loans.Where(l => l.AsDebt is null).Select(l => l.Name).ToList();
        Missing = without.Count == 0 ? string.Empty
            : $"Без лихва или вноска, затова не са включени: {string.Join(", ", without)}. Лихвата се въвежда в редакцията на сметката-кредит.";
        OnPropertyChanged(nameof(IsVisible));
        Recalculate();
    }

    partial void OnExtraPerMonthChanged(string value) => Recalculate();

    private void Recalculate()
    {
        Plans.Clear();
        Order = string.Empty;
        if (_debts.Count == 0)
        {
            return;
        }

        var extra = decimal.TryParse(ExtraPerMonth.Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var e) && e > 0m ? e : 0m;
        var scheduled = DebtPayoff.Simulate(_debts, 0m, PayoffOrder.AsScheduled);
        var avalanche = DebtPayoff.Simulate(_debts, extra, PayoffOrder.HighestRateFirst);
        var snowball = DebtPayoff.Simulate(_debts, extra, PayoffOrder.SmallestFirst);
        Plans.Add(new PayoffRow("По графика на банката", scheduled, null));
        Plans.Add(new PayoffRow("Първо най-високата лихва", avalanche, scheduled));
        Plans.Add(new PayoffRow("Първо най-малкият кредит", snowball, scheduled));
        var same = avalanche.PaidOff.Select(p => p.Name).SequenceEqual(snowball.PaidOff.Select(p => p.Name));
        Order = (same ? "Тук двата начина дават един и същ ред: " : "Ред при най-високата лихва: ")
            + string.Join(" → ", avalanche.PaidOff.Select(p => $"{p.Name} ({p.Month} мес.)"));
    }
}

public sealed class PayoffRow(string label, PayoffPlan plan, PayoffPlan? against)
{
    public string Label { get; } = label;

    public string Months { get; } = plan.Months is { } m
        ? $"{m} мес. — до {DateOnly.FromDateTime(DateTime.Today).AddMonths(m).ToString("MM.yyyy", Formats.Bulgarian)}"
        : $"над {DebtPayoff.HorizonMonths / 12} години";

    public string Interest { get; } = "лихви " + Formats.Money(plan.TotalInterest);

    public string Saved { get; } = against is { } baseline && baseline.TotalInterest > plan.TotalInterest
        ? "спестени " + Formats.Money(baseline.TotalInterest - plan.TotalInterest)
        : string.Empty;
}

public sealed class HealthPartRow(HealthPart part)
{
    public string Name { get; } = part.Name;

    public string Points { get; } = part.Points is { } p ? $"{p.ToString("0.#", Formats.Bulgarian)} / {FinancialHealth.PartPoints}" : "няма данни";

    public double Percent { get; } = part.Points is { } p ? (double)(p / FinancialHealth.PartPoints * 100m) : 0d;

    public bool IsWeak { get; } = part.Points is { } p && p < FinancialHealth.PartPoints / 2m;

    public string Finding { get; } = part.Finding;

    public string Advice { get; } = part.Advice;
}
