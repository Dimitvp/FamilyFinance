using FamilyFinance.Application.Brochures;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The brochure card in „Пазаруване“ on its own, with invented offers.</summary>
public sealed class BrochureOffersViewModelTests
{
    private static readonly Brochure Weekly = new(
        BrochureChain.Fantastico, "1", "Фантастико брошура", BrochureKind.Weekly, new DateOnly(2026, 12, 17), new DateOnly(2027, 1, 6),
        new Uri("https://pdf.test/1"), new Uri("https://view.test/1"));

    private static readonly Brochure Basket = Weekly with { Id = "2", Kind = BrochureKind.CareBasket, ValidFrom = null, ValidTo = new DateOnly(2027, 3, 10) };

    private readonly FakeBrochures _service = new();
    private readonly FakeChainsStore _store = new();
    private readonly FakeReceiptQueries _receipts = new();

    private BrochureOffersViewModel Card() => new(new InlineScoped<IBrochureService>(_service), new InlineScoped<IReceiptQueries>(_receipts), _store);

    private static BrochureChainGroup Fantastico(BrochureOffersViewModel card) => card.Chains.Single(c => c.Chain == BrochureChain.Fantastico);

    [Fact]
    public async Task Load_PutsEachChainsOffersInItsOwnList_40AtATime()
    {
        _service.Readings = [new BrochureReading(Weekly, Enumerable.Range(1, 45).Select(i => new BrochureOffer(6, $"Продукт {i}", i, null, null)).ToList(), DateTimeOffset.UnixEpoch)];
        var card = Card();

        await card.LoadAsync();

        var fantastico = Fantastico(card);
        Assert.Equal(BrochureChainGroup.PageSize, fantastico.Offers.Count);
        Assert.Equal("45 оферти", fantastico.Count);
        Assert.Empty(card.Chains.Single(c => c.Chain == BrochureChain.Lidl).Offers);
        fantastico.ShowMoreCommand.Execute(null);
        Assert.Equal(45, fantastico.Offers.Count);
        Assert.False(fantastico.HasMore);
    }

    [Fact]
    public async Task Search_KeepsOnlyMatchingNames_AndRowsShowWhereThePriceIs()
    {
        _service.Readings =
        [
            new BrochureReading(Weekly, [new BrochureOffer(6, "Печено пиле", 5.49m, 7.15m, 23), new BrochureOffer(7, "Кафе", 4.99m, null, null), new BrochureOffer(7, null, 1.00m, null, 10)], DateTimeOffset.UnixEpoch),
            new BrochureReading(Basket, [new BrochureOffer(2, "Олио", 2.19m, null, null)], DateTimeOffset.UnixEpoch),
        ];
        var card = Card();
        await card.LoadAsync();
        var fantastico = Fantastico(card);

        card.Search = "пиле";

        var row = Assert.Single(fantastico.Offers);
        Assert.Equal("1 от 4 оферти", fantastico.Count);
        Assert.Equal(("Печено пиле", "5,49 €", "преди 7,15, -23%"), (row.Name, row.Price, row.Before));
        Assert.Equal("Брошура 17.12-06.01, стр. 10-11", row.Where);
        card.Search = string.Empty;
        Assert.Equal(("(без име)", "-10%"), (fantastico.Offers[2].Name, fantastico.Offers[2].Before));
        Assert.Equal("Кошница с грижа до 10.03, стр. 2-3", fantastico.Offers[3].Where);
    }

    [Fact]
    public async Task Refresh_ReadsOnlyTheTickedChains_AndRemembersTheTicks()
    {
        _store.Excluded.Add(BrochureChain.Lidl);
        var card = Card();
        Assert.False(card.Chains.Single(c => c.Chain == BrochureChain.Lidl).IsIncluded);

        Fantastico(card).IsIncluded = false;
        await card.RefreshCommand.ExecuteAsync(null);

        Assert.Equal([BrochureChain.Kaufland], _service.Asked);
        Assert.Equal([BrochureChain.Lidl, BrochureChain.Fantastico], _store.Excluded.Order());
    }

    [Fact]
    public async Task Refresh_WithNoChainTicked_ReadsNothing()
    {
        var card = Card();
        foreach (var chain in card.Chains)
        {
            chain.IsIncluded = false;
        }

        await card.RefreshCommand.ExecuteAsync(null);

        Assert.Null(_service.Asked);
        Assert.Equal("Не е избран нито един магазин.", card.Status);
    }

    [Fact]
    public async Task Refresh_ShowsTheChainsThatCouldNotBeReached()
    {
        _service.Problems = ["Fantastico: www.fantastico.bg отговори 403 (Forbidden)"];
        var card = Card();

        await card.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Не стигнах до: Fantastico: www.fantastico.bg отговори 403 (Forbidden)", card.Status);
        Assert.False(card.IsBusy);
    }

    [Fact]
    public async Task ReadLink_ShowsTheBrochure_AndClearsTheLink()
    {
        _service.Readings = [new BrochureReading(Weekly, [new BrochureOffer(6, "Печено пиле", 5.49m, null, null)], DateTimeOffset.UnixEpoch)];
        var card = Card();
        card.Link = "https://online.flippingbook.com/view/1/";

        await card.ReadLinkCommand.ExecuteAsync(null);

        Assert.Equal("https://online.flippingbook.com/view/1/", _service.LinkRead);
        Assert.Single(Fantastico(card).Offers);
        Assert.Equal(string.Empty, card.Link);
    }

    [Fact]
    public async Task ReadLink_ThatIsNoBrochure_SaysWhy_AndKeepsTheLink()
    {
        var card = Card();
        card.Link = "https://example.test";

        await card.ReadLinkCommand.ExecuteAsync(null);

        Assert.Equal("Не можах да прочета брошурата: Линкът не е към брошура на Фантастико.", card.Status);
        Assert.Equal("https://example.test", card.Link);
        Assert.False(card.IsBusy);
    }

    [Fact]
    public async Task OffersForOurProducts_AreMarked_AndComeFirst()
    {
        _service.Readings = [new BrochureReading(Weekly, [new BrochureOffer(6, "Кафе", 4.99m, null, null), new BrochureOffer(7, "Печено пиле", 5.49m, null, null)], DateTimeOffset.UnixEpoch)];
        var card = Card();
        await card.LoadAsync();

        card.UseProducts([new BoughtProduct(Guid.NewGuid(), "Пиле печено", 5), new BoughtProduct(Guid.NewGuid(), "Кафе", 1)], OwnerFilter.Everyone);

        var fantastico = Fantastico(card);
        Assert.Equal(["Печено пиле", "Кафе"], fantastico.Offers.Select(o => o.Name));
        Assert.True(fantastico.Offers[0].IsMine);
        Assert.Equal("Купуваш: Пиле печено (5 пъти)", fantastico.Offers[0].Mine);
        Assert.False(fantastico.Offers[1].IsMine);
        Assert.Equal("2 оферти, 1 за твои продукти", fantastico.Count);
    }

    [Fact]
    public async Task OfferForOurProduct_OpensToShowWhereAndForHowMuchWeBoughtIt()
    {
        var chicken = Guid.NewGuid();
        _receipts.Histories[chicken] = new ProductHistory(chicken, "Пиле печено", QuantityUnit.Piece,
            [
                new PricePoint(new DateOnly(2026, 11, 2), "Фантастико", 5.99m, QuantityUnit.Piece, 1m, 5.99m, Guid.NewGuid(), Guid.NewGuid(), "ПИЛЕ ПЕЧЕНО"),
                new PricePoint(new DateOnly(2026, 12, 5), "Lidl", 6.49m, QuantityUnit.Piece, 2m, 12.98m, Guid.NewGuid(), Guid.NewGuid(), "Пиле печено"),
            ],
            [
                new MerchantPrice("Фантастико", 1, 5.99m, 5.99m, 5.99m, new DateOnly(2026, 11, 2)),
                new MerchantPrice("Lidl", 1, 6.49m, 6.49m, 6.49m, new DateOnly(2026, 12, 5)),
            ]);
        _service.Readings = [new BrochureReading(Weekly, [new BrochureOffer(6, "Печено пиле", 5.49m, null, null)], DateTimeOffset.UnixEpoch)];
        var card = Card();
        await card.LoadAsync();
        card.UseProducts([new BoughtProduct(chicken, "Пиле печено", 2)], OwnerFilter.Everyone);
        var row = Fantastico(card).Offers[0];

        await row.ToggleOpenCommand.ExecuteAsync(null);

        Assert.True(row.IsOpen);
        Assert.Equal(2, row.Stores.Count);
        Assert.Equal(["05.12.2026  Lidl  12,98 € за 2 бр", "02.11.2026  Фантастико  5,99 € за 1 бр"], row.Purchases);
        Assert.Equal("Брошурата: 5,49 €. Цените по-горе са за 1 бр.", row.PurchasesNote);
        await row.ToggleOpenCommand.ExecuteAsync(null);
        Assert.False(row.IsOpen);
    }

    [Fact]
    public void ClosedLists_StayClosed()
    {
        _store.Closed.Add(BrochureChain.Kaufland);
        var card = Card();

        var kaufland = card.Chains.Single(c => c.Chain == BrochureChain.Kaufland);
        Assert.False(kaufland.IsOpen);
        kaufland.ToggleOpenCommand.Execute(null);
        Assert.Empty(_store.Closed);
    }

    private sealed class FakeBrochures : IBrochureService
    {
        public IReadOnlyList<BrochureReading> Readings { get; set; } = [];

        public IReadOnlyList<string> Problems { get; set; } = [];

        public IReadOnlySet<BrochureChain>? Asked { get; private set; }

        public string? LinkRead { get; private set; }

        public Task<BrochureRefresh> ReadLinkAsync(string link, CancellationToken cancellationToken)
        {
            LinkRead = link;
            return link.Contains("flippingbook", StringComparison.Ordinal)
                ? Task.FromResult(new BrochureRefresh(Readings, []))
                : Task.FromException<BrochureRefresh>(new InvalidDataException("Линкът не е към брошура на Фантастико."));
        }

        public Task<IReadOnlyList<BrochureReading>> CurrentAsync(CancellationToken cancellationToken) => Task.FromResult(Readings);

        public Task<BrochureRefresh> RefreshAsync(IReadOnlySet<BrochureChain> chains, CancellationToken cancellationToken)
        {
            Asked = chains;
            return Task.FromResult(new BrochureRefresh(Readings, Problems));
        }
    }

    private sealed class FakeChainsStore : IBrochureChainsStore
    {
        public HashSet<BrochureChain> Excluded { get; } = [];

        public HashSet<BrochureChain> Closed { get; } = [];

        public IReadOnlySet<BrochureChain> ExcludedBrochureChains => Excluded;

        public IReadOnlySet<BrochureChain> ClosedBrochureChains => Closed;

        public void SaveBrochureChainIncluded(BrochureChain chain, bool included) => _ = included ? Excluded.Remove(chain) : Excluded.Add(chain);

        public void SaveBrochureChainClosed(BrochureChain chain, bool closed) => _ = closed ? Closed.Add(chain) : Closed.Remove(chain);
    }
}
