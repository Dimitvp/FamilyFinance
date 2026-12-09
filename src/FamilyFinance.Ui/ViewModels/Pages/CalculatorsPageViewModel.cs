using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Domain.Calculators;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// One calculator card: typed inputs and the answer, recalculated whenever an input changes. A wrong or missing number
/// shows <see cref="Error"/> instead of the answer.
/// </summary>
public abstract partial class CalculatorCard : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private string? _error;

    public bool HasResult => Error is null;

    /// <summary>The names of the input properties; a change to any of them recalculates.</summary>
    protected abstract IReadOnlySet<string> Inputs { get; }

    /// <summary>Fills the answer from the inputs, throwing a <see cref="DomainException"/> for impossible values.</summary>
    protected abstract void Calculate();

    protected void Recalculate()
    {
        try
        {
            Calculate();
            Error = null;
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
        }
        catch (FormatException ex)
        {
            Error = ex.Message;
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && Inputs.Contains(name))
        {
            Recalculate();
        }
    }

    protected static decimal Number(string? text, string what) =>
        Numbers.Parse(text) ?? throw new FormatException($"Въведи число за „{what}“.");

    protected static int WholeNumber(string? text, string what) =>
        int.TryParse(text?.Trim(), out var value) ? value : throw new FormatException($"Въведи цяло число за „{what}“.");

    protected static string Percent(decimal value) => value.ToString("0.00", Formats.Bulgarian) + " %";
}

/// <summary>How a sum grows with a monthly contribution — „сложна лихва“.</summary>
public sealed partial class CompoundGrowthCard : CalculatorCard
{
    private static readonly HashSet<string> InputNames = [nameof(Start), nameof(Monthly), nameof(Rate), nameof(Years)];

    [ObservableProperty]
    private string _start = "1000";

    [ObservableProperty]
    private string _monthly = "200";

    [ObservableProperty]
    private string _rate = "7";

    [ObservableProperty]
    private string _years = "20";

    [ObservableProperty]
    private string _finalValue = string.Empty;

    [ObservableProperty]
    private string _contributed = string.Empty;

    [ObservableProperty]
    private string _growth = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<GrowthRow> _milestones = [];

    public CompoundGrowthCard() => Recalculate();

    protected override IReadOnlySet<string> Inputs => InputNames;

    protected override void Calculate()
    {
        var projection = CompoundGrowth.Project(
            Number(Start, "Начална сума"), Number(Monthly, "Всеки месец"), Number(Rate, "Доходност"), WholeNumber(Years, "Години"));
        var final = projection.Final;
        FinalValue = Formats.Money(final.Value);
        Contributed = Formats.Money(final.Contributed);
        Growth = Formats.Money(final.Growth);
        Milestones = projection.Years
            .Where(y => y.Year % 5 == 0 || y == final)
            .Select(y => new GrowthRow($"{y.Year} г.", Formats.Money(y.Contributed), Formats.Money(y.Value)))
            .ToList();
    }
}

public sealed record GrowthRow(string Year, string Contributed, string Value);

/// <summary>Monthly payment and total interest of a loan with equal payments.</summary>
public sealed partial class LoanCard : CalculatorCard
{
    private static readonly HashSet<string> InputNames = [nameof(Principal), nameof(Rate), nameof(Years)];

    [ObservableProperty]
    private string _principal = "100000";

    [ObservableProperty]
    private string _rate = "3";

    [ObservableProperty]
    private string _years = "30";

    [ObservableProperty]
    private string _payment = string.Empty;

    [ObservableProperty]
    private string _interest = string.Empty;

    [ObservableProperty]
    private string _totalPaid = string.Empty;

    public LoanCard() => Recalculate();

    protected override IReadOnlySet<string> Inputs => InputNames;

    protected override void Calculate()
    {
        var loan = LoanPlan.Annuity(Number(Principal, "Сума"), Number(Rate, "Лихва"), WholeNumber(Years, "Години") * 12);
        Payment = Formats.Money(loan.MonthlyPayment);
        Interest = Formats.Money(loan.TotalInterest);
        TotalPaid = Formats.Money(loan.TotalPaid);
    }
}

/// <summary>Whether a flat to let pays: net yield and payback period, judged by the book's rule of thumb.</summary>
public sealed partial class RentalCard : CalculatorCard
{
    private static readonly HashSet<string> InputNames = [nameof(Price), nameof(Rent), nameof(Costs)];

    [ObservableProperty]
    private string _price = "60000";

    [ObservableProperty]
    private string _rent = "360";

    [ObservableProperty]
    private string _costs = "770";

    [ObservableProperty]
    private string _grossYield = string.Empty;

    [ObservableProperty]
    private string _netYield = string.Empty;

    [ObservableProperty]
    private string _payback = string.Empty;

    [ObservableProperty]
    private bool _isGood;

    [ObservableProperty]
    private string _verdict = string.Empty;

    public RentalCard() => Recalculate();

    protected override IReadOnlySet<string> Inputs => InputNames;

    protected override void Calculate()
    {
        var yield = RentalYield.Of(Number(Price, "Цена"), Number(Rent, "Наем на месец"), Number(Costs, "Разходи за година"));
        GrossYield = Percent(yield.GrossYieldPercent);
        NetYield = Percent(yield.NetYieldPercent);
        Payback = yield.PaybackYears is { } years ? years.ToString("0.0", Formats.Bulgarian) + " г." : "никога";
        IsGood = yield.IsGood;
        Verdict = yield.IsGood
            ? $"Над {RentalYield.GoodNetYieldPercent:0} % нетна доходност — по „Умни пари“ това е добре."
            : $"Под {RentalYield.GoodNetYieldPercent:0} % нетна доходност — по „Умни пари“ имотът се изплаща бавно (добре е до {RentalYield.GoodPaybackYears:0} г.).";
    }
}

/// <summary>A profit over some days as a yearly percentage, to compare with a deposit or an index.</summary>
public sealed partial class AnnualReturnCard : CalculatorCard
{
    private static readonly HashSet<string> InputNames = [nameof(Invested), nameof(Profit), nameof(Days)];

    [ObservableProperty]
    private string _invested = "1000";

    [ObservableProperty]
    private string _profit = "50";

    [ObservableProperty]
    private string _days = "120";

    [ObservableProperty]
    private string _yearly = string.Empty;

    public AnnualReturnCard() => Recalculate();

    protected override IReadOnlySet<string> Inputs => InputNames;

    protected override void Calculate() =>
        Yearly = Percent(AnnualizedReturn.Percent(Number(Invested, "Вложени"), Number(Profit, "Печалба"), WholeNumber(Days, "Дни")));
}

/// <summary>Living off investments: the capital for a wanted income and the income from a capital.</summary>
public sealed partial class WithdrawalCard : CalculatorCard
{
    private static readonly HashSet<string> InputNames = [nameof(WantedIncome), nameof(Capital), nameof(Rate)];

    [ObservableProperty]
    private string _wantedIncome = "1000";

    [ObservableProperty]
    private string _capital = "100000";

    [ObservableProperty]
    private string _rate = WithdrawalRate.RuleOfThumbPercent.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [ObservableProperty]
    private string _capitalNeeded = string.Empty;

    [ObservableProperty]
    private string _incomeFromCapital = string.Empty;

    public WithdrawalCard() => Recalculate();

    protected override IReadOnlySet<string> Inputs => InputNames;

    protected override void Calculate()
    {
        var rate = Number(Rate, "Процент на теглене");
        CapitalNeeded = Formats.Money(WithdrawalRate.CapitalFor(Number(WantedIncome, "Желан доход на месец"), rate));
        IncomeFromCapital = Formats.Money(WithdrawalRate.MonthlyIncomeFrom(Number(Capital, "Капитал"), rate));
    }
}

/// <summary>The calculators from „Умни пари“; they work on typed numbers only, so the month and person do not matter.</summary>
public sealed class CalculatorsPageViewModel(AppState state) : PageViewModel(state)
{
    public override string Title => "Калкулатори";

    public CompoundGrowthCard Growth { get; } = new();

    public LoanCard Loan { get; } = new();

    public RentalCard Rental { get; } = new();

    public AnnualReturnCard AnnualReturn { get; } = new();

    public WithdrawalCard Withdrawal { get; } = new();

    public override Task LoadAsync() => Task.CompletedTask;
}
