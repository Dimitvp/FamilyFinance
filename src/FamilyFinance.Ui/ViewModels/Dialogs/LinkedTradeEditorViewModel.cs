using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Application.Investments;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// The optional „Купи дялове“ part of a transfer into an investment account (or „Продай дялове“ out of one): instrument,
/// units and price, so one entry moves the money and the units. The price follows the amount until it is typed.
/// </summary>
public sealed partial class LinkedTradeEditorViewModel : ViewModelBase
{
    private IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> _investmentAccounts = new Dictionary<Guid, IReadOnlyList<Guid>>();
    private bool _priceTyped;
    private bool _settingPrice;
    private decimal _amount;
    private string _currency = Formats.BaseCurrency;

    /// <summary>The account that holds the position, when the transfer goes into (or out of) one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered))]
    private Guid? _accountId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(Summary))]
    private bool _isSale;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private bool _isEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private InstrumentChoice? _instrument;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string _quantity = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string _price = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string _fees = string.Empty;

    public ObservableCollection<InstrumentChoice> Instruments { get; } = [];

    /// <summary>The broker's fee for the trade; empty or not a number counts as none.</summary>
    private decimal FeesValue => Numbers.TryParse(Fees, out var fees) && fees > 0m ? fees : 0m;

    public bool IsOffered => AccountId is not null;

    public string Heading => IsSale ? "Продай дялове за тези пари" : "Купи дялове с тези пари";

    /// <summary>„0,2039 бр. × 735,50 = 149,97 € · 0,03 € остават в сметката“, or what is still missing.</summary>
    public string Summary
    {
        get
        {
            if (!Numbers.TryParse(Quantity, out var units) || units <= 0m || !Numbers.TryParse(Price, out var price) || price <= 0m)
            {
                return "Въведи броя дялове; цената се смята от сумата, или я напиши от потвърждението на брокера.";
            }

            var fees = FeesValue;
            var value = decimal.Round(units * price, 2);
            var total = IsSale ? value - fees : value + fees;
            var left = decimal.Round(_amount - total, 2);
            var line = $"{units.ToString("0.####", CultureInfo.CurrentCulture)} бр. × {price.ToString("0.00##", CultureInfo.CurrentCulture)} = {Formats.Money(value, _currency)}";
            return left == 0m ? line
                : IsSale ? $"{line} · разлика {Formats.Money(-left, _currency)} спрямо превода"
                : left > 0m ? $"{line} · {Formats.Money(left, _currency)} остават в сметката" : $"{line} · с {Formats.Money(-left, _currency)} повече от превода";
        }
    }

    public void Load(IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> investmentAccounts, IReadOnlyList<InstrumentOption> instruments)
    {
        _investmentAccounts = investmentAccounts;
        Instruments.Clear();
        foreach (var i in instruments)
        {
            Instruments.Add(new InstrumentChoice(i.Id, $"{i.Symbol} · {i.Name}", i.Currency, i.Symbol));
        }
    }

    /// <summary>Follows the transfer: into an investment account it offers a purchase, out of one a sale.</summary>
    public void Follow(bool isTransfer, Guid? from, Guid? to, string? toName, string? fromName)
    {
        var buyInto = isTransfer && to is { } t && _investmentAccounts.ContainsKey(t) ? to : null;
        var sellFrom = isTransfer && buyInto is null && from is { } f && _investmentAccounts.ContainsKey(f) ? from : null;
        var account = buyInto ?? sellFrom;
        if (account == AccountId)
        {
            return;
        }

        (AccountId, IsSale) = (account, sellFrom is not null);
        if (account is { } id)
        {
            Instrument = DefaultInstrument(id, buyInto is not null ? toName : fromName);
        }
    }

    /// <summary>The amount the trade is paid with (in the investment account's currency); moves the price unless it was typed.</summary>
    public void FollowAmount(decimal amount, string currency)
    {
        (_amount, _currency) = (amount, currency);
        SuggestPrice();
        OnPropertyChanged(nameof(Summary));
    }

    public void Show(LinkedTrade trade)
    {
        (AccountId, IsSale, IsEnabled) = (trade.AccountId, trade.IsSale, true);
        Instrument = Instruments.FirstOrDefault(i => i.Id == trade.InstrumentId);
        Quantity = trade.Quantity.ToString("0.########", CultureInfo.InvariantCulture);
        SetPrice(trade.PricePerUnit);
        _priceTyped = true; // a saved price stays as it was
        Fees = trade.Fees == 0m ? string.Empty : trade.Fees.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>What to save with the transfer: null when no trade goes with it; an error when the part is incomplete.</summary>
    public (LinkedTradeInput? Trade, string? Error) ToInput(DateTimeOffset tradedAt)
    {
        if (!IsOffered || !IsEnabled)
        {
            return (null, null);
        }

        if (Instrument?.Id is not { } instrumentId)
        {
            return (null, "Избери инструмента, който купуваш или продаваш.");
        }

        if (!Numbers.TryParse(Quantity, out var units) || units <= 0m)
        {
            return (null, "Въведи броя дялове (може дробно, напр. 0,2039).");
        }

        if (!Numbers.TryParse(Price, out var price) || price <= 0m)
        {
            return (null, "Въведи цена за дял по-голяма от нула.");
        }

        return (new LinkedTradeInput(AccountId!.Value, instrumentId, IsSale, tradedAt, units, price, FeesValue), null);
    }

    partial void OnQuantityChanged(string value) => SuggestPrice();

    partial void OnFeesChanged(string value) => SuggestPrice();

    partial void OnPriceChanged(string value)
    {
        if (!_settingPrice)
        {
            _priceTyped = value.Length > 0;
        }
    }

    /// <summary>Price = (amount ∓ fees) ÷ units, until the user types the broker's exact price.</summary>
    private void SuggestPrice()
    {
        if (_priceTyped || !Numbers.TryParse(Quantity, out var units) || units <= 0m || _amount <= 0m)
        {
            return;
        }

        var paid = IsSale ? _amount + FeesValue : _amount - FeesValue;
        if (paid > 0m)
        {
            SetPrice(decimal.Round(paid / units, 6));
        }
    }

    private void SetPrice(decimal price)
    {
        _settingPrice = true;
        Price = price.ToString("0.######", CultureInfo.InvariantCulture);
        _settingPrice = false;
    }

    /// <summary>What the account already holds (latest first), else the instrument named like it (SXR8 → SXR8.DE).</summary>
    private InstrumentChoice? DefaultInstrument(Guid accountId, string? accountName)
    {
        foreach (var held in _investmentAccounts[accountId])
        {
            if (Instruments.FirstOrDefault(i => i.Id == held) is { } choice)
            {
                return choice;
            }
        }

        // "SXR8" or "SXR8 <someone>" (account names are one list for the family) → SXR8.DE
        var name = accountName?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrEmpty(name) ? null
            : Instruments.FirstOrDefault(i => i.Symbol is { } s && (string.Equals(s, name, StringComparison.OrdinalIgnoreCase) || s.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)));
    }
}
