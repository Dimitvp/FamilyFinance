using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Application.Currencies;

/// <summary>
/// The household's base currency for the running app, read from <see cref="HouseholdSettings"/> at start and after a
/// change, so services and queries can convert without a database round-trip each time. Euro until loaded.
/// </summary>
public sealed class BaseCurrency
{
    public BaseCurrency(Currency? initial = null) => Value = initial ?? Currency.Eur;

    public Currency Value { get; private set; }

    public string Code => Value.Code;

    public bool Is(Currency currency) => currency == Value;

    public bool Is(string? code) => string.Equals(code, Value.Code, StringComparison.OrdinalIgnoreCase);

    public Money Of(decimal amount) => new(amount, Value);

    /// <summary>Raised after the base currency changed, so open screens can re-format their amounts.</summary>
    public event EventHandler? Changed;

    internal void Use(Currency currency)
    {
        if (currency == Value)
        {
            return;
        }

        Value = currency;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

public interface IHouseholdSettingsRepository
{
    Task<HouseholdSettings?> GetAsync(CancellationToken cancellationToken);

    void Add(HouseholdSettings settings);
}

/// <summary>Reads and changes the base currency. It can change only while there are no transactions yet.</summary>
public interface IBaseCurrencyService
{
    /// <summary>Loads the stored base currency into the running app.</summary>
    Task<Currency> LoadAsync(CancellationToken cancellationToken);

    Task<bool> CanChangeAsync(CancellationToken cancellationToken);

    Task ChangeAsync(string code, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IBaseCurrencyService"/>
public sealed class BaseCurrencyService(
    IHouseholdSettingsRepository settings,
    ITransactionRepository transactions,
    ICurrencyRateRepository rates,
    IUnitOfWork unitOfWork,
    BaseCurrency current) : IBaseCurrencyService
{
    /// <summary>Loads the stored base currency into the running app.</summary>
    public async Task<Currency> LoadAsync(CancellationToken cancellationToken)
    {
        var stored = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        current.Use(stored?.BaseCurrency ?? Currency.Eur);
        return current.Value;
    }

    public Task<bool> CanChangeAsync(CancellationToken cancellationToken) => transactions.NoneAsync(cancellationToken);

    /// <summary>
    /// Sets the base currency. The rates entered so far were against the old one, so they are removed; amounts already
    /// entered would no longer add up, so this is refused once there are transactions.
    /// </summary>
    public async Task ChangeAsync(string code, CancellationToken cancellationToken)
    {
        var currency = new Currency(code);
        if (currency == current.Value)
        {
            return;
        }

        if (!await CanChangeAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException($"Основната валута е {current.Code} и вече има въведени транзакции в нея — сменя се само преди първата транзакция.");
        }

        var stored = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            settings.Add(new HouseholdSettings(currency));
        }
        else
        {
            stored.ChangeBaseCurrency(currency);
        }

        foreach (var rate in await rates.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            rates.Remove(rate);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        current.Use(currency);
    }
}
