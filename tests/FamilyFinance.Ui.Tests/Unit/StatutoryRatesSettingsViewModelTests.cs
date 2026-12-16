using FamilyFinance.Application.Law;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>Settings → Законови стойности on its own: rows from a fake, saved and deleted through it.</summary>
public sealed class StatutoryRatesSettingsViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeStatutoryRatesService _rates = new();
    private readonly StatutoryRatesSettingsViewModel _settings;

    public StatutoryRatesSettingsViewModelTests()
    {
        _settings = new StatutoryRatesSettingsViewModel(new InlineScoped<IStatutoryRatesService>(_rates), _state);
    }

    [Fact]
    public async Task Add_PutsTheDraftOnTop_UnsavedUntilSaved()
    {
        await _settings.AddCommand.ExecuteAsync(null);

        var row = Assert.Single(_settings.Rows);
        Assert.Null(row.Id);
        Assert.Equal("01.01.2027", row.ValidFrom);
        Assert.Empty(_rates.Views);
    }

    [Fact]
    public async Task SaveARow_StoresIt_ReloadsTheRows_AndTheDataChanges()
    {
        await _settings.AddCommand.ExecuteAsync(null);
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        await _settings.Rows[0].SaveCommand.ExecuteAsync(null);

        var saved = Assert.Single(_rates.Views);
        Assert.Equal(_rates.Draft, saved.Values);
        Assert.Equal(saved.Id, Assert.Single(_settings.Rows).Id);
        Assert.StartsWith("Запазено", _settings.Status, StringComparison.Ordinal);
        Assert.True(dataChanged);
    }

    [Fact]
    public async Task SaveARow_WithAWrongNumber_SaysWhatToFill_AndStoresNothing()
    {
        await _settings.AddCommand.ExecuteAsync(null);
        _settings.Rows[0].TaxPercent = "десет";

        await _settings.Rows[0].SaveCommand.ExecuteAsync(null);

        Assert.Empty(_rates.Views);
        Assert.StartsWith("Попълни", _settings.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveARow_RejectedByTheDomain_ShowsTheReason()
    {
        await _settings.AddCommand.ExecuteAsync(null);
        _rates.RejectSave = new DomainException("Вече има стойности от тази дата.");

        await _settings.Rows[0].SaveCommand.ExecuteAsync(null);

        Assert.Equal("Вече има стойности от тази дата.", _settings.Status);
    }

    [Fact]
    public async Task DeleteAnUnsavedRow_OnlyRemovesItFromTheList()
    {
        await _settings.AddCommand.ExecuteAsync(null);

        await _settings.Rows[0].DeleteCommand.ExecuteAsync(null);

        Assert.Empty(_settings.Rows);
        Assert.Empty(_rates.Deleted);
    }
}
