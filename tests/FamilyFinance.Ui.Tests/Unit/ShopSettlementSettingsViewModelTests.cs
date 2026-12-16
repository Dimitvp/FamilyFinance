using FamilyFinance.Application.ShopPrices;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>Settings → Цени в магазините on its own: the town is found and chosen through a fake.</summary>
public sealed class ShopSettlementSettingsViewModelTests
{
    private readonly FakeSettlements _settlements = new();
    private readonly ShopSettlementSettingsViewModel _settings;

    public ShopSettlementSettingsViewModelTests()
    {
        _settings = new ShopSettlementSettingsViewModel(new InlineScoped<IShopSettlementService>(_settlements), new AppState(), new ShopSettlement());
    }

    [Fact]
    public async Task Find_NoShopsInTheTown_SaysSo()
    {
        _settings.Search = "Никъде";

        await _settings.FindCommand.ExecuteAsync(null);

        Assert.Empty(_settings.Matches);
        Assert.Contains("Няма магазини", _settings.Status, StringComparison.Ordinal);
        Assert.False(_settings.IsSearching);
    }

    [Fact]
    public async Task Find_ThenChoose_StoresTheTown()
    {
        _settlements.Matches.Add(new SettlementMatch("56784", Stores: 120, ExampleStore: "Пример ООД"));
        _settings.Search = "пловдив";

        await _settings.FindCommand.ExecuteAsync(null);
        await _settings.Matches.Single().ChooseCommand.ExecuteAsync(null);

        Assert.Equal([("56784", "Пловдив")], _settlements.Chosen);
        Assert.Empty(_settings.Matches);
    }

    private sealed class FakeSettlements : IShopSettlementService
    {
        public List<SettlementMatch> Matches { get; } = [];

        public List<(string Code, string Name)> Chosen { get; } = [];

        public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<SettlementMatch>> FindAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SettlementMatch>>([.. Matches]);

        public Task ChooseAsync(string code, string name, CancellationToken cancellationToken)
        {
            Chosen.Add((code, name));
            return Task.CompletedTask;
        }
    }
}
