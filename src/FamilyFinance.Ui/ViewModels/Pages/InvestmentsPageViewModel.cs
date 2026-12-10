using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Investments;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>"Инвестиции": positions by account at live prices, with what was paid and the gain.</summary>
public sealed partial class InvestmentsPageViewModel(
    AppState state,
    IScopeRunner scopes,
    IDialogHost dialogs,
    Func<TradeEditorViewModel> newEditor,
    Func<BrokerImportViewModel> newImport,
    Func<PriceSourceEditorViewModel> newPriceSource,
    IFilePicker filePicker)
    : PageViewModel(state)
{
    [ObservableProperty]
    private string _importNote = string.Empty;

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private string? _error;

    public override string Title => "Инвестиции";

    public ObservableCollection<TotalsCard> Totals { get; } = [];

    public ObservableCollection<PortfolioAccount> Accounts { get; } = [];

    /// <summary>Daily value against money put in, for the chosen range.</summary>
    public ObservableCollection<ChartPoint> History { get; } = [];

    [ObservableProperty]
    private HistoryRange _range = HistoryRange.SixMonths;

    [ObservableProperty]
    private string _historyNote = string.Empty;

    [ObservableProperty]
    private bool _hasHistory;

    /// <summary>How much the positions gained over the chosen range, purchases left out ("+12,40 € (+0,2 %) за деня").</summary>
    [ObservableProperty]
    private string _historyChange = string.Empty;

    [ObservableProperty]
    private bool _isHistoryLoss;

    /// <summary>Where the prices come from and how fresh they are.</summary>
    public string PricesNote { get; } =
        "Цените са от Yahoo Finance, със закъснение около 15 мин спрямо борсата (Милано — до 20). Обновяват се при отваряне на "
        + "страницата, ако са на повече от 10 мин, и веднага с бутона „Цени“. Златото и среброто — изкупната цена на търговеца при "
        + "същото обновяване. Графиката за деня е през 5 мин, за седмицата — през 30 мин.";

    public bool IsDay
    {
        get => Range == HistoryRange.Day;
        set => SetRange(value, HistoryRange.Day);
    }

    public bool IsWeek
    {
        get => Range == HistoryRange.Week;
        set => SetRange(value, HistoryRange.Week);
    }

    public bool IsThreeMonths
    {
        get => Range == HistoryRange.ThreeMonths;
        set => SetRange(value, HistoryRange.ThreeMonths);
    }

    public bool IsSixMonths
    {
        get => Range == HistoryRange.SixMonths;
        set => SetRange(value, HistoryRange.SixMonths);
    }

    public bool IsYear
    {
        get => Range == HistoryRange.Year;
        set => SetRange(value, HistoryRange.Year);
    }

    /// <summary>Live prices are fetched at most this often on their own; the refresh button fetches at any time.</summary>
    private static readonly TimeSpan LivePricesEvery = TimeSpan.FromMinutes(10);
    private DateTimeOffset? _livePricesAt;

    /// <summary>
    /// Shows the positions at once (the last known prices), then fills in live prices when they are older than
    /// <see cref="LivePricesEvery"/>. Not every time: the page reloads whenever data changes (also from sync), and each
    /// live fetch records prices, which is itself a change to sync.
    /// </summary>
    public override async Task LoadAsync()
    {
        Show(await scopes.RunAsync(sp => sp.GetRequiredService<PortfolioService>().GetAsync(withLivePrices: false, CancellationToken.None, State.Filter)));
        if (!HasData)
        {
            return;
        }

        if (_livePricesAt is not { } at || DateTimeOffset.UtcNow - at > LivePricesEvery)
        {
            await RefreshAsync();
        }

        await LoadHistoryAsync(); // always: the page reloads when the member changes, and the chart must follow it
    }

    partial void OnRangeChanged(HistoryRange value)
    {
        OnPropertyChanged(nameof(IsDay));
        OnPropertyChanged(nameof(IsWeek));
        OnPropertyChanged(nameof(IsThreeMonths));
        OnPropertyChanged(nameof(IsSixMonths));
        OnPropertyChanged(nameof(IsYear));
        _ = LoadHistoryAsync();
    }

    private void SetRange(bool selected, HistoryRange range)
    {
        if (selected)
        {
            Range = range;
        }
    }

    /// <summary>Counts history requests: switching member or range quickly must not let an older, slower one win.</summary>
    private int _historyRequest;

    private async Task LoadHistoryAsync()
    {
        HistoryNote = "Зареждам историята на цените…";
        var request = ++_historyRequest;
        var filter = State.Filter;
        var history = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<PortfolioHistoryService>().GetAsync(Range, CancellationToken.None, filter)); // off the screen's thread
        if (request != _historyRequest)
        {
            return;
        }

        History.Clear();
        foreach (var day in history.Days)
        {
            History.Add(new ChartPoint(day.Day, (double)day.Value, (double)day.Invested, day.At));
        }

        HasHistory = History.Count > 1;
        IsHistoryLoss = history.Change < 0m;
        HistoryChange = HasHistory && history.Change is { } change
            ? Gains.Text(change, history.ChangePercent, history.Currency) + " " + PeriodName(Range)
            : string.Empty;
        HistoryNote = (HasHistory ? "Плътната линия е стойността, пунктирът — вложеното." : "Няма история на цените (нужен е интернет).")
            + (history.Missing.Count > 0 ? $" Без история (няма връзка с източника): {string.Join(", ", history.Missing)}." : string.Empty)
            + (history.AtTradePrice is { Count: > 0 } flat
                ? Range is HistoryRange.Day or HistoryRange.Week
                    ? $" По последната известна цена (няма цена през деня): {string.Join(", ", flat)}."
                    : $" По цената на сделките (няма откъде да се чете цена — „Цена от“ в позицията): {string.Join(", ", flat)}."
                : string.Empty)
            + (Range == HistoryRange.Day && history.Before is not null ? " Промяната е спрямо затварянето на предишния ден; покупките не се броят за печалба." : string.Empty)
            + (history.OtherCurrency is { Count: > 0 } other ? $" Не са в графиката (друга валута): {string.Join(", ", other)}." : string.Empty)
            + (history.EstimatedBefore is { } since && HasHistory && history.Days[0].Day < since
                ? $" Златото и среброто до {since.ToString("dd.MM.yyyy", Formats.Bulgarian)} са оценка: борсовата цена на метала в евро, мащабирана към изкупуването в първия ден, за който приложението има цена от търговеца. От тогава нататък — реалното изкупуване."
                : string.Empty);
    }

    private static string PeriodName(HistoryRange range) => range switch
    {
        HistoryRange.Day => "за деня",
        HistoryRange.Week => "за седмицата",
        HistoryRange.ThreeMonths => "за 3 мес.",
        HistoryRange.SixMonths => "за 6 мес.",
        _ => "за година",
    };

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        Status = "Проверявам цените…";
        try
        {
            var filter = State.Filter;
            Show(await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<PortfolioService>().GetAsync(withLivePrices: true, CancellationToken.None, filter))); // off the screen's thread
            _livePricesAt = DateTimeOffset.UtcNow;
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private async Task AddTradeAsync()
    {
        var editor = newEditor();
        await editor.InitializeAsync(accountId: null, symbol: null);
        dialogs.Show(editor);
    }

    /// <summary>
    /// A broker's CSV: IBKR's Activity Statement (Performance &amp; Reports → Statements → Activity → Download CSV) or
    /// Trading 212's history (History → Export CSV).
    /// </summary>
    [RelayCommand]
    private async Task ImportBrokerAsync()
    {
        BrokerStatement statement;
        await using (var csv = await filePicker.OpenAsync("Извлечение от брокер (CSV)", "csv"))
        {
            if (csv is null)
            {
                return;
            }

            try
            {
                statement = BrokerStatements.Read(csv);
            }
            catch (FormatException ex)
            {
                ImportNote = ex.Message;
                return;
            }
        }

        var import = newImport();
        import.Imported = note => ImportNote = note;
        await import.InitializeAsync(statement);
        dialogs.Show(import);
    }

    private async void ChangePriceSource(PositionView position)
    {
        var editor = newPriceSource();
        await editor.InitializeAsync(position.Symbol, position.Name);
        dialogs.Show(editor);
    }

    private async void AddTradeFor(PositionView position)
    {
        var editor = newEditor();
        await editor.InitializeAsync(position.AccountId, position.Symbol);
        dialogs.Show(editor);
    }

    private async void EditTrade(PositionView position, TradeView trade)
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(position.AccountId, position.Symbol, position.HoldingId, trade);
        dialogs.Show(editor);
    }

    private async void DeleteTrade(Guid holdingId, int index)
    {
        Error = null;
        try
        {
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<InvestmentService>().DeleteTradeAsync(holdingId, index, CancellationToken.None);
                return true;
            });
            State.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    private void Show(Portfolio portfolio)
    {
        Totals.Clear();
        foreach (var t in portfolio.Totals)
        {
            Totals.Add(new TotalsCard(t));
        }

        Accounts.Clear();
        foreach (var group in portfolio.Positions.GroupBy(p => p.AccountName))
        {
            Accounts.Add(new PortfolioAccount(group.Key, group.Select(p => new PositionRow(p, AddTradeFor, EditTrade, DeleteTrade, ChangePriceSource)).ToList()));
        }

        HasData = Accounts.Count > 0;
        var problems = portfolio.Positions.Count(p => p.PriceProblem is not null);
        Status = portfolio.CheckedAt is not { } at ? string.Empty
            : $"Цени към {at.ToLocalTime():HH:mm}" + (problems > 0 ? $" · без цена: {problems} (показана е последната известна цена)" : string.Empty);
    }
}

public sealed record ChartPoint(DateOnly Day, double Value, double Invested, DateTimeOffset? At = null) : Controls.IValuePoint;

public sealed class TotalsCard(PortfolioTotals t)
{
    public string Currency { get; } = t.Currency;

    public string Value { get; } = Formats.Money(t.Value, t.Currency);

    public string Cost { get; } = "вложено " + Formats.Money(t.Cost, t.Currency);

    public string Gain { get; } = Gains.Text(t.Gain, t.GainPercent, t.Currency);

    public bool IsLoss { get; } = t.Gain < 0m;

    public string Realized { get; } = t.Realized == 0m ? string.Empty : "реализирано " + Formats.Money(t.Realized, t.Currency);

    public string Fees { get; } = t.Fees == 0m ? string.Empty : "такси общо " + Formats.Money(t.Fees, t.Currency);
}

public sealed class PortfolioAccount(string name, IReadOnlyList<PositionRow> positions)
{
    public string Name { get; } = name;

    public IReadOnlyList<PositionRow> Positions { get; } = positions;
}

public sealed partial class PositionRow : ObservableObject
{
    [ObservableProperty]
    private bool _isExpanded;

    public PositionRow(PositionView p, Action<PositionView> addTrade, Action<PositionView, TradeView> editTrade, Action<Guid, int> deleteTrade, Action<PositionView> changePriceSource)
    {
        Symbol = p.Symbol;
        Name = p.Name;
        Quantity = p.Quantity.ToString("0.########", Formats.Bulgarian);
        AveragePrice = p.AveragePrice is { } avg ? "ср. " + Formats.Money(avg, p.Currency) : string.Empty;
        Price = Formats.Money(p.Price, p.Currency);
        PriceTip = p.IsLivePrice
            ? $"Цена към {p.PriceAsOf?.ToLocalTime():dd.MM HH:mm}"
            : $"Последна известна цена{(p.PriceAsOf is { } d ? $" ({d.ToLocalTime():dd.MM.yyyy HH:mm})" : string.Empty)}" + (p.PriceProblem is { } why ? $" — {why}" : string.Empty);
        IsStalePrice = !p.IsLivePrice;
        DayChange = p.DayChangePercent is { } day ? day.ToString("+0.00;−0.00;0.00", Formats.Bulgarian) + " % днес" : string.Empty;
        IsDayDown = p.DayChangePercent < 0m;
        Value = Formats.Money(p.Value, p.Currency);
        Cost = "вложено " + Formats.Money(p.Cost, p.Currency);
        Gain = Gains.Text(p.Gain, p.GainPercent, p.Currency);
        IsLoss = p.Gain < 0m;
        IsClosed = p.Quantity == 0m;
        Trades = p.Trades.Select(t => new TradeRow(t, p.Currency, () => editTrade(p, t), () => deleteTrade(p.HoldingId, t.Index))).ToList();
        AddTradeCommand = new RelayCommand(() => addTrade(p));
        PriceSourceCommand = new RelayCommand(() => changePriceSource(p));
    }

    /// <summary>Opens "Цена от": where this instrument's price and its history come from.</summary>
    public IRelayCommand PriceSourceCommand { get; }

    public string Symbol { get; }

    public string Name { get; }

    public string Quantity { get; }

    public string AveragePrice { get; }

    public string Price { get; }

    public string PriceTip { get; }

    public bool IsStalePrice { get; }

    public string DayChange { get; }

    public bool IsDayDown { get; }

    public string Value { get; }

    public string Cost { get; }

    public string Gain { get; }

    public bool IsLoss { get; }

    public bool IsClosed { get; }

    public IReadOnlyList<TradeRow> Trades { get; }

    public IRelayCommand AddTradeCommand { get; }

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;
}

public sealed class TradeRow(TradeView t, string currency, Action edit, Action delete)
{
    public string Date { get; } = t.TradedAt.ToLocalTime().ToString("dd.MM.yyyy", Formats.Bulgarian);

    public string Kind { get; } = t.IsSale ? "Продажба" : "Покупка";

    public bool IsSale { get; } = t.IsSale;

    public string Details { get; } =
        $"{t.Quantity.ToString("0.########", Formats.Bulgarian)} × {t.PricePerUnit.ToString("#,0.00####", Formats.Bulgarian)} {currency}"
        + (t.Fees > 0m ? $" + такса {Formats.Money(t.Fees, currency)}" : string.Empty);

    public IRelayCommand EditCommand { get; } = new RelayCommand(edit);

    public IRelayCommand DeleteCommand { get; } = new RelayCommand(delete);
}

internal static class Gains
{
    public static string Text(decimal gain, decimal? percent, string currency) =>
        (gain >= 0m ? "+" : "−") + Formats.Money(Math.Abs(gain), currency)
        + (percent is { } p ? $" ({p.ToString("+0.0;−0.0;0.0", CultureInfo.GetCultureInfo("bg-BG"))} %)" : string.Empty);
}
