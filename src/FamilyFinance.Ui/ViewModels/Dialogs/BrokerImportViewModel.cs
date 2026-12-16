using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>Trades from an IBKR Activity Statement (CSV), one row per symbol: where they go and how to price them.</summary>
public sealed partial class BrokerImportViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private BrokerStatement? _statement;

    /// <summary>Where a dividend of a symbol with no row goes: the broker's account.</summary>
    private Guid? _brokerage;

    [ObservableProperty]
    private string _summary = string.Empty;

    public override string Title => $"Внос от {_statement?.Broker ?? "брокер"}";

    public override double Width => 1000;

    public ObservableCollection<BrokerRow> Rows { get; } = [];

    /// <summary>Told what was imported, after the dialog closes.</summary>
    public Action<string>? Imported { get; set; }

    /// <summary>Shows what the statement would bring in, one row per symbol.</summary>
    public async Task InitializeAsync(BrokerStatement statement)
    {
        _statement = statement ?? throw new ArgumentNullException(nameof(statement));
        OnPropertyChanged(nameof(Title));
        var (rows, accounts, brokerage) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<BrokerImportService>().PreviewAsync(statement, CancellationToken.None),
            await sp.GetRequiredService<ILookupQueries>().AccountsAsync(CancellationToken.None),
            await sp.GetRequiredService<BrokerImportService>().BrokerageIdAsync(statement.Broker, CancellationToken.None)));
        var choices = accounts.Where(a => a.Type != "Loan").Select(a => new AccountChoice(a.Id, a.Name)).ToList();
        _brokerage = brokerage;
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(new BrokerRow(row, choices));
        }

        var newTrades = rows.Sum(r => r.NewTrades);
        var dividends = statement.Dividends?.Count ?? 0;
        Summary = $"{rows.Sum(r => r.Trades)} сделки за {rows.Count} инструмента · нови: {newTrades}" + (newTrades == 0 ? " — всичко вече е внесено." : ".")
            + (dividends > 0 ? $" Дивиденти: {dividends} (вече внесените се пропускат)." : string.Empty);
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        Error = null;
        if (_statement is null)
        {
            return;
        }

        var chosen = Rows.Where(r => r.Include).ToList();
        if (chosen.Any(r => r.Account is null))
        {
            Error = "Избери сметка за всеки внасян ред.";
            return;
        }

        try
        {
            var statement = _statement;
            var accountOf = Rows.Where(r => r.Account is not null).ToDictionary(r => r.Symbol, r => r.Account!.Id, StringComparer.OrdinalIgnoreCase);
            var brokerage = _brokerage;
            var (result, dividends) = await scopes.RunAsync(async sp => (
                await sp.GetRequiredService<BrokerImportService>().ImportAsync(
                    statement,
                    chosen.Select(r => new BrokerImportChoice(r.Symbol, r.QuoteSymbol, r.Account!.Id)).ToList(),
                    CancellationToken.None),
                await sp.GetRequiredService<IDividendService>().ImportAsync(
                    statement.Dividends ?? [],
                    symbol => accountOf.TryGetValue(symbol, out var id) ? id : brokerage,
                    CancellationToken.None)));
            Host?.Close();
            state.NotifyDataChanged();
            Imported?.Invoke($"{statement.Broker}: внесени {result.Added} сделки" + (result.AlreadyThere > 0 ? $" ({result.AlreadyThere} вече бяха вътре)" : string.Empty)
                + (dividends.Added + dividends.AlreadyThere > 0 ? $", {dividends.Added} дивидента" : string.Empty) + ".");
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }
}

public sealed partial class BrokerRow : ObservableObject
{
    [ObservableProperty]
    private string _quoteSymbol;

    [ObservableProperty]
    private AccountChoice? _account;

    [ObservableProperty]
    private bool _include;

    public BrokerRow(BrokerImportRow row, IReadOnlyList<AccountChoice> accounts)
    {
        Symbol = row.Symbol;
        Name = row.Name == row.Symbol ? string.Empty : " · " + row.Name;
        Details = $"{row.Trades} {(row.Trades == 1 ? "сделка" : "сделки")} · {row.Quantity.ToString("0.####", Formats.Bulgarian)} бр. · {row.Currency}"
            + (row.NewTrades < row.Trades ? $" · вече внесени {row.Trades - row.NewTrades}" : string.Empty)
            + (row.DisagreesWithBroker ? $" · в IBKR са {row.BrokerQuantity!.Value.ToString("0.####", Formats.Bulgarian)} бр. — липсват по-стари сделки?" : string.Empty);
        Accounts = accounts;
        _quoteSymbol = row.QuoteSymbol;
        _account = accounts.FirstOrDefault(a => a.Id == row.AccountId);
        _include = row.NewTrades > 0;
        NeedsSymbol = row.QuoteSymbol.Length == 0;
    }

    public string Symbol { get; }

    public string Name { get; }

    public string Details { get; }

    /// <summary>The exchange was not recognised; the user types the Yahoo symbol (e.g. ABC.DE).</summary>
    public bool NeedsSymbol { get; }

    public IReadOnlyList<AccountChoice> Accounts { get; }
}

/// <summary>Draws attention to the symbol box when the exchange was not recognised.</summary>
public static class IbkrRowConverters
{
    public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Thickness> Highlight =
        new(needs => needs ? new Avalonia.Thickness(2) : new Avalonia.Thickness(1));
}
