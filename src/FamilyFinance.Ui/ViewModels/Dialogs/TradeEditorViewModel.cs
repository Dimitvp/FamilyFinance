using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>A purchase or sale of an ETF, stock or crypto; a new symbol creates the instrument.</summary>
public sealed partial class TradeEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private static readonly InstrumentChoice NewChoice = new(null, "+ нов инструмент…");

    [ObservableProperty]
    private AccountChoice? _account;

    [ObservableProperty]
    private InstrumentChoice? _instrument;

    [ObservableProperty]
    private bool _isSale;

    [ObservableProperty]
    private DateTimeOffset _date = DateTimeOffset.Now;

    [ObservableProperty]
    private string _quantity = string.Empty;

    [ObservableProperty]
    private string _price = string.Empty;

    [ObservableProperty]
    private string _fees = "0";

    [ObservableProperty]
    private string _symbol = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _isin = string.Empty;

    [ObservableProperty]
    private string _currency = Formats.BaseCurrency;

    [ObservableProperty]
    private TypeChoice? _type;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBullion))]
    private SourceChoice? _source;

    /// <summary>For bullion: the product's pages at the dealers, one per line.</summary>
    [ObservableProperty]
    private string _pricePages = string.Empty;

    public bool IsBullion => Source?.Value == PriceSource.BullionBuyback;

    /// <summary>Set when an existing trade is corrected: (position, n-th trade).</summary>
    private (Guid HoldingId, int LotIndex)? _editing;

    public override string Title => IsEditing ? "Промяна на сделка" : "Покупка или продажба";

    public bool IsEditing => _editing is not null;

    public bool CanChooseInstrument => !IsEditing;

    public bool IsBuy
    {
        get => !IsSale;
        set => IsSale = !value;
    }

    public bool IsNewInstrument => Instrument?.Id is null;

    public ObservableCollection<AccountChoice> Accounts { get; } = [];

    private IReadOnlyList<AccountOption> _allAccounts = [];

    private static readonly AccountChoice NoTransfer = new(Guid.Empty, "— парите вече са в сметката");

    /// <summary>
    /// For a new trade: the account the money comes from (a sale: goes to). A transfer for the trade's total is entered
    /// with it and linked, so „Транзакции“ and „Сметки“ show it too. In the trade account's currency only.
    /// </summary>
    public ObservableCollection<AccountChoice> MoneyAccounts { get; } = [];

    [ObservableProperty]
    private AccountChoice? _moneyAccount;

    public bool CanLinkTransfer => !IsEditing;

    public string MoneyLabel => IsSale ? "Парите отиват в (по желание)" : "Пари от сметка (по желание)";

    public ObservableCollection<InstrumentChoice> Instruments { get; } = [];

    public IReadOnlyList<TypeChoice> Types { get; } =
    [
        new(InstrumentType.Etf, "ETF"),
        new(InstrumentType.Stock, "Акция"),
        new(InstrumentType.Bond, "Облигация"),
        new(InstrumentType.Crypto, "Крипто"),
        new(InstrumentType.PhysicalGold, "Злато"),
        new(InstrumentType.PhysicalSilver, "Сребро"),
    ];

    public static IReadOnlyList<SourceChoice> Sources => SourceChoices;

    /// <summary>Where an instrument's price can come from; shared with the "Цена от" editor.</summary>
    public static IReadOnlyList<SourceChoice> SourceChoices { get; } =
    [
        new(PriceSource.Yahoo, "Yahoo (ETF и акции: SXR8.DE, SMH.MI)"),
        new(PriceSource.TwelveData, "Twelve Data (крипто: BTC/EUR)"),
        new(PriceSource.BullionBuyback, "Изкупуване от търговец (igold, Tavex) — кюлчета, монети, сребро"),
        new(PriceSource.None, "Без жива цена"),
    ];

    public string Total => Numbers.Parse(Quantity) is { } q && Numbers.Parse(Price) is { } p
        ? (IsSale ? "Получаваш " : "Плащаш ") + Formats.Money((q * p) + ((IsSale ? -1 : 1) * (Numbers.Parse(Fees) ?? 0m)), CurrentCurrency)
        : string.Empty;

    private string CurrentCurrency => Instrument?.Currency ?? (string.IsNullOrWhiteSpace(Currency) ? Formats.BaseCurrency : Currency.Trim().ToUpperInvariant());

    /// <summary>Accounts that can hold investments; brokerages first.</summary>
    public async Task InitializeAsync(Guid? accountId, string? symbol)
    {
        var (accounts, instruments, lastUsed) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<ILookupQueries>().AccountsAsync(CancellationToken.None),
            await sp.GetRequiredService<InvestmentService>().InstrumentsAsync(CancellationToken.None),
            await sp.GetRequiredService<InvestmentService>().LastUsedAccountAsync(CancellationToken.None)));

        Accounts.Clear();
        foreach (var a in accounts.Where(a => a.Type != "Loan").OrderBy(a => a.Type == "Brokerage" ? 0 : 1).ThenBy(a => a.Name, StringComparer.CurrentCulture))
        {
            Accounts.Add(new AccountChoice(a.Id, a.Name));
        }

        Instruments.Clear();
        Instruments.Add(NewChoice);
        foreach (var i in instruments)
        {
            Instruments.Add(new InstrumentChoice(i.Id, $"{i.Symbol} · {i.Name}", i.Currency, i.Symbol));
        }

        _allAccounts = accounts;
        Account = Accounts.FirstOrDefault(a => a.Id == (accountId ?? lastUsed)) ?? Accounts.FirstOrDefault();
        FillMoneyAccounts();
        Instrument = Instruments.FirstOrDefault(i => i.Symbol == symbol) ?? (instruments.Count > 0 ? Instruments[1] : NewChoice);
        Type = Types[0];
        Source = Sources[0];
    }

    /// <summary>Opens an existing trade for correction; its account and instrument stay as they are.</summary>
    public async Task InitializeForEditAsync(Guid accountId, string symbol, Guid holdingId, TradeView trade)
    {
        ArgumentNullException.ThrowIfNull(trade);
        await InitializeAsync(accountId, symbol);
        _editing = (holdingId, trade.Index);
        IsSale = trade.IsSale;
        Date = trade.TradedAt;
        Quantity = trade.Quantity.ToString("0.########", Formats.Bulgarian);
        Price = trade.PricePerUnit.ToString("0.########", Formats.Bulgarian);
        Fees = trade.Fees.ToString("0.##", Formats.Bulgarian);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(CanChooseInstrument));
    }

    partial void OnInstrumentChanged(InstrumentChoice? value)
    {
        // Money Manager keeps one account per ETF (named like its ticker); trades of that ETF go there.
        var ticker = value?.Symbol?.Split('.')[0];
        if (ticker is not null && Accounts.FirstOrDefault(a => string.Equals(a.Name.Trim(), ticker, StringComparison.OrdinalIgnoreCase)) is { } own)
        {
            Account = own;
        }

        OnPropertyChanged(nameof(IsNewInstrument));
        OnPropertyChanged(nameof(Total));
    }

    partial void OnSymbolChanged(string value)
    {
        var ticker = value.Split('.')[0].Trim();
        if (IsNewInstrument && ticker.Length > 0 && Accounts.FirstOrDefault(a => string.Equals(a.Name.Trim(), ticker, StringComparison.OrdinalIgnoreCase)) is { } own)
        {
            Account = own;
        }
    }

    partial void OnAccountChanged(AccountChoice? value) => FillMoneyAccounts();

    /// <summary>Every other account in the trade account's currency; the choice stays when it still fits.</summary>
    private void FillMoneyAccounts()
    {
        var keep = MoneyAccount?.Id;
        var currency = _allAccounts.FirstOrDefault(a => a.Id == Account?.Id)?.Currency;
        MoneyAccounts.Clear();
        MoneyAccounts.Add(NoTransfer);
        foreach (var a in _allAccounts.Where(a => a.Id != Account?.Id && a.Type != "Loan" && a.Currency == currency).OrderBy(a => a.Name, StringComparer.CurrentCulture))
        {
            MoneyAccounts.Add(new AccountChoice(a.Id, a.Name));
        }

        MoneyAccount = MoneyAccounts.FirstOrDefault(a => a.Id == keep) ?? NoTransfer;
    }

    partial void OnIsSaleChanged(bool value)
    {
        OnPropertyChanged(nameof(MoneyLabel));
        OnPropertyChanged(nameof(IsBuy));
        OnPropertyChanged(nameof(Total));
    }

    partial void OnQuantityChanged(string value) => OnPropertyChanged(nameof(Total));

    partial void OnPriceChanged(string value) => OnPropertyChanged(nameof(Total));

    partial void OnFeesChanged(string value) => OnPropertyChanged(nameof(Total));

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (Account is null || Numbers.Parse(Quantity) is not { } quantity || Numbers.Parse(Price) is not { } price)
        {
            Error = "Попълни сметка, брой и цена.";
            return;
        }

        if (_editing is { } editing)
        {
            await SaveChangeAsync(editing, quantity, price);
            return;
        }

        var input = new TradeInput(
            Account.Id,
            Instrument?.Id,
            IsNewInstrument ? new NewInstrument(Symbol, string.IsNullOrWhiteSpace(Name) ? Symbol : Name, Currency.Trim(), Type?.Value ?? InstrumentType.Etf, Isin, Source?.Value ?? PriceSource.Yahoo, PricePages) : null,
            IsSale,
            Date,
            quantity,
            price,
            Numbers.Parse(Fees) ?? 0m);
        var payer = MoneyAccount is { } chosen && chosen.Id != Guid.Empty ? _allAccounts.FirstOrDefault(a => a.Id == chosen.Id) : null;
        Guid? transfer = null;
        try
        {
            await scopes.RunAsync(async sp =>
            {
                if (payer is not null)
                {
                    transfer = await TransferForTradeAsync(sp, payer, input);
                }

                return await sp.GetRequiredService<InvestmentService>().RecordTradeAsync(input with { TransactionId = transfer }, CancellationToken.None);
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException or ArgumentException)
        {
            if (transfer is { } orphan)
            {
                // A refused trade (e.g. selling more than is held) leaves no transfer behind; in a scope of its own,
                // so nothing half-done of the trade is saved with it.
                await scopes.RunAsync(async sp =>
                {
                    await sp.GetRequiredService<Application.Transactions.TransactionService>().DeleteAsync(orphan, CancellationToken.None);
                    return true;
                });
            }

            Error = ex.Message;
        }
    }
}

public sealed partial class TradeEditorViewModel
{
    /// <summary>
    /// The trade's money as a transfer: for a purchase the total with fees into the trade account, for a sale the
    /// proceeds without them out of it — so the trade account's cash does not move.
    /// </summary>
    private async Task<Guid> TransferForTradeAsync(IServiceProvider sp, AccountOption other, TradeInput trade)
    {
        var value = trade.Quantity * trade.PricePerUnit;
        var amount = decimal.Round(trade.IsSale ? value - trade.Fees : value + trade.Fees, 2);
        if (amount <= 0m)
        {
            throw new DomainException("Сумата на сделката трябва да е по-голяма от нула.");
        }

        var what = Instrument?.Symbol ?? Symbol.Trim().ToUpperInvariant();
        var transfer = new Application.Transactions.TransactionInput(
            Domain.Transactions.TransactionKind.Transfer, trade.TradedAt, amount,
            trade.IsSale ? trade.AccountId : other.Id, trade.IsSale ? other.Id : trade.AccountId, null,
            null, other.OwnerMemberId, trade.IsSale ? $"Продажба {what}" : $"Покупка {what}", null, null, null, null, null);
        return await sp.GetRequiredService<Application.Transactions.TransactionService>().CreateAsync(transfer, CancellationToken.None);
    }

    private async Task SaveChangeAsync((Guid HoldingId, int LotIndex) editing, decimal quantity, decimal price)
    {
        try
        {
            var change = new TradeChange(Date, quantity, price, Numbers.Parse(Fees) ?? 0m, IsSale);
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<InvestmentService>().UpdateTradeAsync(editing.HoldingId, editing.LotIndex, change, CancellationToken.None);
                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException or ArgumentException)
        {
            Error = ex.Message;
        }
    }
}

public sealed record AccountChoice(Guid Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record InstrumentChoice(Guid? Id, string Label, string? Currency = null, string? Symbol = null)
{
    public override string ToString() => Label;
}

public sealed record TypeChoice(InstrumentType Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record SourceChoice(PriceSource Value, string Label)
{
    public override string ToString() => Label;
}
