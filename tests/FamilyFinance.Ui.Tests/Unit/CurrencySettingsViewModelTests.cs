using FamilyFinance.Application.Currencies;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>Settings → Валути on its own: rates and the base currency come from fakes.</summary>
public sealed class CurrencySettingsViewModelTests
{
    private readonly FakeCurrencies _currencies = new();
    private readonly CurrencySettingsViewModel _settings;

    public CurrencySettingsViewModelTests()
    {
        _settings = new CurrencySettingsViewModel(
            new InlineScoped<ICurrencyService>(_currencies), new InlineScoped<IBaseCurrencyService>(_currencies), new AppState());
    }

    [Fact]
    public async Task Load_ShowsTheRates_AndWhetherTheBaseCanStillChange()
    {
        _currencies.Rates.Add(new CurrencyRateView("RON", 5.09m, new DateOnly(2026, 12, 1), 2));
        _currencies.BaseIsLocked = true;

        await _settings.LoadAsync();

        Assert.Equal(["RON"], _settings.Rates.Select(r => r.Code));
        Assert.False(_settings.CanChangeBase);
    }

    [Fact]
    public async Task Add_WithAWrongRate_ExplainsTheRate_AndSavesNothing()
    {
        _settings.NewCode = "USD";
        _settings.NewRate = "много";

        await _settings.AddCommand.ExecuteAsync(null);

        Assert.Empty(_currencies.Rates);
        Assert.Contains("Курсът", _settings.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_SavesTheRate_ClearsTheInput_AndReloads()
    {
        _settings.NewCode = "USD";
        _settings.NewRate = "1,08";

        await _settings.AddCommand.ExecuteAsync(null);

        Assert.Equal(1.08m, Assert.Single(_currencies.Rates).UnitsPerBase);
        Assert.Equal(["USD"], _settings.Rates.Select(r => r.Code));
        Assert.Empty(_settings.NewCode);
    }

    [Fact]
    public async Task ChangeBase_WhenThereAreTransactions_ShowsWhy()
    {
        _currencies.BaseIsLocked = true;

        await _settings.ChangeBaseCommand.ExecuteAsync(null);

        Assert.Equal("Вече има транзакции.", _settings.Status);
        Assert.Empty(_currencies.BaseChanges);
    }
}
