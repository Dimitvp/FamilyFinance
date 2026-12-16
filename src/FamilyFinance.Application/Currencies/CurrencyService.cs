using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Currencies;

namespace FamilyFinance.Application.Currencies;

/// <summary>A currency in the settings: its rate and how many transactions in it still have no base-currency amount.</summary>
public sealed record CurrencyRateView(string Code, decimal UnitsPerBase, DateOnly UpdatedOn, int WithoutBaseAmount);

/// <summary>All rates by currency, to convert an amount to the base currency; the base itself converts 1:1.</summary>
public sealed class CurrencyRates(Currency baseCurrency, IReadOnlyList<CurrencyRate> rates)
{
    private readonly Dictionary<Currency, CurrencyRate> _byCurrency = rates.GroupBy(r => r.Currency).ToDictionary(g => g.Key, g => g.MinBy(r => r.Id)!); // twins from two devices last only until merged

    public static CurrencyRates None(Currency baseCurrency) => new(baseCurrency, []);

    public Currency Base { get; } = baseCurrency;

    public IReadOnlyCollection<CurrencyRate> All => _byCurrency.Values;

    public CurrencyRate? For(Currency currency) => _byCurrency.GetValueOrDefault(currency);

    /// <summary>The base-currency value of the amount, or null when there's no rate for its currency.</summary>
    public Money? ToBase(Money amount) =>
        amount.Currency == Base ? amount : For(amount.Currency)?.ToBase(amount, Base);
}

/// <summary>The rates of the other currencies to the base one, kept by hand (Settings → Валути).</summary>
public interface ICurrencyService
{
    Task<CurrencyRates> RatesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<CurrencyRateView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Adds the currency or changes its rate.</summary>
    Task SaveAsync(string code, decimal unitsPerBase, CancellationToken cancellationToken);

    Task DeleteAsync(string code, CancellationToken cancellationToken);

    /// <summary>Gives every transaction in the currency that has no base amount one by the current rate. Returns how many.</summary>
    Task<int> FillMissingBaseAsync(string code, CancellationToken cancellationToken);
}

/// <summary>
/// The currencies besides the base one and their rates (Settings → Валути). Changing a rate doesn't touch amounts
/// already converted — those are what was actually paid; it only fills in transactions that have no base amount yet.
/// </summary>
public sealed class CurrencyService(ICurrencyRateRepository rates, ITransactionRepository transactions, IUnitOfWork unitOfWork, TimeProvider time, BaseCurrency baseCurrency)
    : ICurrencyService
{
    public async Task<CurrencyRates> RatesAsync(CancellationToken cancellationToken) =>
        new(baseCurrency.Value, await rates.ListAsync(cancellationToken).ConfigureAwait(false));

    public async Task<IReadOnlyList<CurrencyRateView>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await rates.ListAsync(cancellationToken).ConfigureAwait(false);
        var views = new List<CurrencyRateView>();
        foreach (var rate in all.OrderBy(r => r.Currency.Code, StringComparer.Ordinal))
        {
            var missing = await transactions.WithoutBaseAmountAsync(rate.Currency, cancellationToken).ConfigureAwait(false);
            views.Add(new CurrencyRateView(rate.Currency.Code, rate.UnitsPerBase, rate.UpdatedOn, missing.Count));
        }

        return views;
    }

    /// <summary>Adds the currency or changes its rate.</summary>
    public async Task SaveAsync(string code, decimal unitsPerBase, CancellationToken cancellationToken)
    {
        var currency = new Currency(code);
        if (baseCurrency.Is(currency))
        {
            throw new DomainException($"{currency} е основната валута — за нея няма курс.");
        }

        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var existing = (await rates.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.Currency == currency);
        if (existing is null)
        {
            rates.Add(new CurrencyRate(Guid.NewGuid(), currency, unitsPerBase, today));
        }
        else
        {
            existing.Change(unitsPerBase, today);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string code, CancellationToken cancellationToken)
    {
        var currency = new Currency(code);
        if ((await rates.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.Currency == currency) is { } rate)
        {
            rates.Remove(rate);
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Gives every transaction in the currency that has no base amount one by the current rate. Returns how many.</summary>
    public async Task<int> FillMissingBaseAsync(string code, CancellationToken cancellationToken)
    {
        var currency = new Currency(code);
        var rate = (await rates.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.Currency == currency)
            ?? throw new DomainException($"Няма курс за {currency}.");
        var missing = await transactions.WithoutBaseAmountAsync(currency, cancellationToken).ConfigureAwait(false);
        foreach (var t in missing)
        {
            t.RecordBaseAmount(rate.ToBase(new Money(Math.Abs(t.Amount.Amount), t.Amount.Currency), baseCurrency.Value));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return missing.Count;
    }
}
