using FamilyFinance.Application.Brochures;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The brochure card in „Пазаруване“ on its own, with invented offers.</summary>
public sealed class BrochureOffersViewModelTests
{
    private static readonly Brochure Weekly = new(
        BrochureChain.Fantastico, "1", "Фантастико брошура", BrochureKind.Weekly, new DateOnly(2026, 12, 17), new DateOnly(2027, 1, 6),
        new Uri("https://pdf.test/1"), new Uri("https://view.test/1"));

    private readonly FakeBrochures _service = new();
    private readonly BrochureOffersViewModel _card;

    public BrochureOffersViewModelTests() => _card = new BrochureOffersViewModel(new InlineScoped<IBrochureService>(_service));

    [Fact]
    public async Task Load_ShowsTheFirst40Offers_AndTheRestOnRequest()
    {
        _service.Readings = [new BrochureReading(Weekly, Enumerable.Range(1, 45).Select(i => new BrochureOffer(6, $"Продукт {i}", i, null, null)).ToList(), DateTimeOffset.UnixEpoch)];

        await _card.LoadAsync();

        Assert.Equal(BrochureOffersViewModel.PageSize, _card.Offers.Count);
        Assert.True(_card.HasMore);
        _card.ShowMoreCommand.Execute(null);
        Assert.Equal(45, _card.Offers.Count);
        Assert.False(_card.HasMore);
        Assert.Equal("Fantastico 45 оферти", _card.Status);
    }

    [Fact]
    public async Task Search_KeepsOnlyMatchingNames_AndRowsShowWhereThePriceIs()
    {
        _service.Readings = [new BrochureReading(Weekly, [new BrochureOffer(6, "Печено пиле", 5.49m, 7.15m, 23), new BrochureOffer(7, "Кафе", 4.99m, null, null), new BrochureOffer(7, null, 1.00m, null, 10)], DateTimeOffset.UnixEpoch)];
        await _card.LoadAsync();

        _card.Search = "пиле";

        var row = Assert.Single(_card.Offers);
        Assert.Equal("Печено пиле", row.Name);
        Assert.Equal("5,49 €", row.Price);
        Assert.Equal("преди 7,15, -23%", row.Before);
        Assert.Equal("Fantastico, брошура 17.12-06.01, стр. 10-11", row.Where);
        _card.Search = string.Empty;
        Assert.Equal("(без име)", _card.Offers[2].Name);
        Assert.Equal("-10%", _card.Offers[2].Before);
    }

    [Fact]
    public async Task Refresh_ShowsTheChainsThatCouldNotBeReached()
    {
        _service.Problems = ["Fantastico: 521"];

        await _card.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Няма прочетени брошури. Не стигнах до: Fantastico: 521", _card.Status);
        Assert.False(_card.IsBusy);
    }

    private sealed class FakeBrochures : IBrochureService
    {
        public IReadOnlyList<BrochureReading> Readings { get; set; } = [];

        public IReadOnlyList<string> Problems { get; set; } = [];

        public Task<IReadOnlyList<BrochureReading>> CurrentAsync(CancellationToken cancellationToken) => Task.FromResult(Readings);

        public Task<BrochureRefresh> RefreshAsync(CancellationToken cancellationToken) => Task.FromResult(new BrochureRefresh(Readings, Problems));
    }
}
