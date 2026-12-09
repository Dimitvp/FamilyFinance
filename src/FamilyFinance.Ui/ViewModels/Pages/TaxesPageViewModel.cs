using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Application.Investments;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>„Данъци“: a year's sales, foreign dividends and rent for the annual return — an estimate, not advice.</summary>
public sealed partial class TaxesPageViewModel(AppState state, IScopeRunner scopes) : PageViewModel(state)
{
    private bool _loading;

    [ObservableProperty]
    private int? _year;

    [ObservableProperty]
    private string _deadline = string.Empty;

    [ObservableProperty]
    private string _totalTax = string.Empty;

    [ObservableProperty]
    private bool _hasSales;

    [ObservableProperty]
    private string _exempt = string.Empty;

    [ObservableProperty]
    private string _taxableSummary = string.Empty;

    [ObservableProperty]
    private string _salesTax = string.Empty;

    [ObservableProperty]
    private string _dividendSummary = string.Empty;

    [ObservableProperty]
    private string _dividendDue = string.Empty;

    [ObservableProperty]
    private bool _hasRents;

    [ObservableProperty]
    private string _rentTax = string.Empty;

    [ObservableProperty]
    private string? _warning;

    [ObservableProperty]
    private bool _hasInterest;

    [ObservableProperty]
    private string _interestTotal = string.Empty;

    public override string Title => "Данъци";

    public ObservableCollection<int> Years { get; } = [];

    public ObservableCollection<SaleLine> Sales { get; } = [];

    public ObservableCollection<RentLine> Rents { get; } = [];

    public ObservableCollection<RentLine> Interest { get; } = [];

    public override async Task LoadAsync()
    {
        var year = Year ?? DateTime.Today.Year;
        var filter = State.Filter;
        var view = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<TaxYearService>().GetAsync(year, filter, CancellationToken.None));

        _loading = true;
        Years.Clear();
        foreach (var y in view.Years)
        {
            Years.Add(y);
        }

        Year = view.Year;
        _loading = false;

        Deadline = $"Годишна декларация и плащане до {view.Deadline.ToString("dd.MM.yyyy", Formats.Bulgarian)} (чл. 53 ЗДДФЛ).";
        TotalTax = Formats.Money(view.TotalTax);

        Sales.Clear();
        foreach (var sale in view.Sales)
        {
            Sales.Add(new SaleLine(sale));
        }

        HasSales = view.Sales.Count > 0;
        Exempt = Formats.Money(view.ExemptResult);
        var t = view.Taxable;
        TaxableSummary = $"печалби {Formats.Money(t.Profits)} − загуби {Formats.Money(t.Losses)} − 10 % разходи = облагаем доход {Formats.Money(t.TaxableIncome)}";
        SalesTax = Formats.Money(t.Tax);

        var d = view.Dividends;
        DividendSummary = $"бруто {Formats.Money(d.GrossInBase)} · удържан в чужбина {Formats.Money(d.WithheldInBase)} · {d.Rows.Count} плащания";
        DividendDue = Formats.Money(d.DueInBase);

        Rents.Clear();
        foreach (var rent in view.Rents)
        {
            Rents.Add(new RentLine(rent));
        }

        HasRents = view.Rents.Count > 0;

        Interest.Clear();
        foreach (var row in view.Interest ?? [])
        {
            Interest.Add(new RentLine(new RentRow(row.Category, row.Amount, 0m)));
        }

        HasInterest = Interest.Count > 0;
        InterestTotal = Formats.Money(view.InterestTotal);
        RentTax = Formats.Money(view.RentTax);

        var missing = view.WithoutRate.Concat(d.WithoutRate).Distinct().ToList();
        Warning = missing.Count > 0
            ? $"Няма курс за {string.Join(", ", missing)} — тези суми не са в сметката. Добави курса в Настройки → Валути."
            : view.Sales.Any(s => s.Currency != Formats.BaseCurrency) || d.ConvertedAtTodaysRate
                ? "Има суми в друга валута, превалутирани по курса в приложението. За декларацията се ползва курсът към датата на всяка сделка."
                : null;
    }

    partial void OnYearChanged(int? value)
    {
        if (!_loading && value is not null)
        {
            _ = LoadAsync();
        }
    }
}

public sealed class SaleLine(SaleRow sale)
{
    public string Date { get; } = sale.SoldOn.ToString("dd.MM.yyyy", Formats.Bulgarian);

    public string Symbol { get; } = sale.Symbol;

    public string Details { get; } = $"{sale.Quantity.ToString("0.####", Formats.Bulgarian)} бр. · {sale.Account}";

    public string Prices { get; } = $"{Formats.Money(sale.SalePrice, sale.Currency)} − {Formats.Money(sale.AcquisitionPrice, sale.Currency)}";

    public string Result { get; } = Formats.Money(sale.Result, sale.Currency);

    public bool IsProfit { get; } = sale.Result >= 0m;

    public string Market { get; } = sale.IsExempt ? "ЕС — необлагаема" : "облагаема";

    public bool IsExempt { get; } = sale.IsExempt;
}

public sealed class RentLine(RentRow rent)
{
    public string Property { get; } = rent.Property;

    public string Rent { get; } = Formats.Money(rent.Rent);

    public string Tax { get; } = Formats.Money(rent.Tax);
}
