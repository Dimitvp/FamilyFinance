using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// The other-currency part of a transaction: for an account in another currency, what it was worth in the base
/// currency; for a base-currency card used abroad, what the shop charged in its own currency. It follows the
/// account and amount of the form it belongs to.
/// </summary>
public sealed partial class ForeignCurrencyViewModel : ObservableObject
{
    private CurrencyRates _rates = CurrencyRates.None(new Currency(Formats.BaseCurrency));
    private string? _accountCurrency;
    private string _amount = string.Empty;
    private bool _isTransfer;

    /// <summary>For an account in another currency: the euros it was worth; empty = by the rate in the settings.</summary>
    [ObservableProperty]
    private string _amountInBase = string.Empty;

    /// <summary>A euro card used abroad: what the shop charged in its own currency.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaidNote))]
    private bool _paidAbroad;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaidNote))]
    private string _paidAmount = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaidNote))]
    private string? _paidCurrency;

    /// <summary>
    /// Paid abroad with no amount typed yet: the amount the rate gives, for the form to start from; the user then types
    /// what the bank really took.
    /// </summary>
    public event EventHandler<string>? AmountSuggested;

    /// <summary>Currencies with a rate in the settings.</summary>
    public ObservableCollection<string> PaidCurrencies { get; } = [];

    public bool IsForeignAccount => _accountCurrency is { } code && code != _rates.Base.Code;

    public bool CanPayAbroad => _accountCurrency is { } code && code == _rates.Base.Code && !_isTransfer;

    /// <summary>"Сума в €" — the base currency's label for the field beside a foreign-currency amount.</summary>
    public string BaseAmountLabel => $"В {Formats.Symbol(_rates.Base.Code)} — колкото е струвало (при карта: колкото е взела банката)";

    /// <summary>What the settings' rate gives, shown until the user types the real amount.</summary>
    public string EuroEstimate => IsForeignAccount && TryParse(_amount, out var amount) && amount > 0
        ? _rates.ToBase(new Money(amount, new Currency(_accountCurrency!))) is { } eur
            ? $"по курса ≈ {Formats.Money(eur.Amount, eur.Currency.Code)} (остави празно, за да се ползва той)"
            : $"няма курс за {_accountCurrency} — въведи сумата в {_rates.Base} или добави курс в Настройки → Валути"
        : $"сумата в {_rates.Base}";

    public string PaidNote => PaidCurrency is { } code && _rates.For(new Currency(code)) is { } rate
        ? TryParse(PaidAmount, out var paid) && paid > 0
            ? $"По курса 1 {_rates.Base} = {rate.UnitsPerBase.ToString("0.####", Formats.Bulgarian)} {code} това е ≈ {Formats.Money(rate.ToBase(new Money(paid, rate.Currency), _rates.Base).Amount, _rates.Base.Code)}. В „Сума“ остави колко реално е взела банката."
            : $"1 {_rates.Base} = {rate.UnitsPerBase.ToString("0.####", Formats.Bulgarian)} {code}"
        : "Добави валутата и курса в Настройки → Валути.";

    /// <summary>The base-currency amount typed for a foreign account; null when it goes by the rate.</summary>
    public decimal? AmountInBaseValue => IsForeignAccount && TryParse(AmountInBase, out var value) && value > 0 ? value : null;

    /// <summary>What the shop charged abroad; null when not paid abroad.</summary>
    public decimal? PaidAmountValue => CanPayAbroad && PaidAbroad && TryParse(PaidAmount, out var paid) && paid > 0 ? paid : null;

    /// <summary>The currency the shop charged in; null when not paid abroad.</summary>
    public string? PaidCurrencyValue => CanPayAbroad && PaidAbroad ? PaidCurrency : null;

    /// <summary>The rates in the settings; the first currency is offered for paying abroad.</summary>
    public void Load(CurrencyRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        _rates = rates;
        PaidCurrencies.Clear();
        foreach (var rate in rates.All.OrderBy(r => r.Currency.Code, StringComparer.Ordinal))
        {
            PaidCurrencies.Add(rate.Currency.Code);
        }

        PaidCurrency = PaidCurrencies.FirstOrDefault();
        OnPropertyChanged(nameof(BaseAmountLabel));
        Refresh();
    }

    /// <summary>What a saved transaction had; a currency no longer in the settings is still offered.</summary>
    public void Show(decimal? amountInBase, decimal? paidAmount, string? paidCurrency)
    {
        AmountInBase = amountInBase?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        PaidAbroad = paidAmount is not null;
        PaidAmount = paidAmount?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty;
        if (paidCurrency is not null && !PaidCurrencies.Contains(paidCurrency))
        {
            PaidCurrencies.Add(paidCurrency);
        }

        PaidCurrency = paidCurrency ?? PaidCurrency;
    }

    /// <summary>Keeps in step with the form: the account's currency, the amount typed and whether it is a transfer.</summary>
    public void Follow(string? accountCurrency, string amount, bool isTransfer)
    {
        _accountCurrency = accountCurrency;
        _amount = amount;
        _isTransfer = isTransfer;
        Refresh();
    }

    partial void OnPaidAmountChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(_amount) && TryParse(value, out var paid) && paid > 0
            && PaidCurrency is { } code && _rates.For(new Currency(code)) is { } rate)
        {
            AmountSuggested?.Invoke(this, rate.ToBase(new Money(paid, rate.Currency), _rates.Base).Amount.ToString("0.00", CultureInfo.InvariantCulture));
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsForeignAccount));
        OnPropertyChanged(nameof(CanPayAbroad));
        OnPropertyChanged(nameof(EuroEstimate));
    }

    private static bool TryParse(string? text, out decimal value) => Numbers.TryParse(text, out value);
}
