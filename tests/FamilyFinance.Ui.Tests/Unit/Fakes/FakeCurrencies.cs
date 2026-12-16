using FamilyFinance.Application.Currencies;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Currency rates and the base currency kept in memory; the base can be locked as when there are transactions.</summary>
internal sealed class FakeCurrencies : ICurrencyService, IBaseCurrencyService
{
    public List<CurrencyRateView> Rates { get; } = [];

    public bool BaseIsLocked { get; set; }

    public List<string> BaseChanges { get; } = [];

    public Task<CurrencyRates> RatesAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("The settings do not convert amounts.");

    public Task<IReadOnlyList<CurrencyRateView>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CurrencyRateView>>([.. Rates]);

    public Task SaveAsync(string code, decimal unitsPerBase, CancellationToken cancellationToken)
    {
        Rates.RemoveAll(r => r.Code == code);
        Rates.Add(new CurrencyRateView(code, unitsPerBase, new DateOnly(2026, 12, 16), 0));
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string code, CancellationToken cancellationToken)
    {
        Rates.RemoveAll(r => r.Code == code);
        return Task.CompletedTask;
    }

    public Task<int> FillMissingBaseAsync(string code, CancellationToken cancellationToken) => Task.FromResult(0);

    public Task<Currency> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Currency.Eur);

    public Task<bool> CanChangeAsync(CancellationToken cancellationToken) => Task.FromResult(!BaseIsLocked);

    public Task ChangeAsync(string code, CancellationToken cancellationToken)
    {
        if (BaseIsLocked)
        {
            throw new DomainException("Вече има транзакции.");
        }

        BaseChanges.Add(code);
        return Task.CompletedTask;
    }
}
