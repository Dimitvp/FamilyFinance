using FamilyFinance.Application.Brochures;

namespace FamilyFinance.Application.Tests;

/// <summary>Invented brochure pages laid out like the chains print them: big price, small struck price, cut, name above.</summary>
public sealed class BrochureTests
{
    private static readonly HashSet<BrochureChain> All = [.. Enum.GetValues<BrochureChain>()];

    private static TextPiece Piece(string text, double left, double top, double size, double? width = null) =>
        new(text, new TextBox(left, top, left + (width ?? text.Length * size * 0.5), top + size), size);

    private static PageText Page(params TextPiece[] pieces) => new(1, pieces.Select(p => new TextLine([p])).ToList());

    [Fact]
    public void OfferLayout_TakesThePriceWithItsBeforePriceCutAndNearestName()
    {
        var page = Page(
            Piece("Празнични попадения", 10, 0, 40),
            Piece("Червени ябълки", 100, 100, 10),
            Piece("кг", 100, 112, 10),
            Piece("0", 100, 130, 40, 20),
            Piece(".79", 121, 128, 20, 30),
            Piece("1.29", 100, 172, 10, 20),
            Piece("-38%", 125, 172, 10, 20),
            Piece("Портокали", 400, 100, 10),
            Piece("1.95", 400, 130, 40, 80));

        var offers = OfferLayout.Read(page);

        Assert.Equal(2, offers.Count);
        Assert.Equal(new BrochureOffer(1, "Червени ябълки кг", 0.79m, 1.29m, 38), offers.Single(o => o.Price == 0.79m));
        Assert.Equal(new BrochureOffer(1, "Портокали", 1.95m, null, null), offers.Single(o => o.Price == 1.95m));
    }

    [Fact]
    public void OfferLayout_ReadsWidelySpacedDigitsAsOnePrice()
    {
        var page = Page(
            Piece("Панирани крилца", 100, 100, 10),
            Piece("1 1", 100, 120, 40, 30),
            Piece(".99", 131, 118, 20, 30),
            Piece("1 5.33", 100, 162, 10, 30));

        var offer = Assert.Single(OfferLayout.Read(page));

        Assert.Equal(11.99m, offer.Price);
        Assert.Equal(15.33m, offer.RegularPrice);
        Assert.Equal("Панирани крилца", offer.Name);
    }

    [Fact]
    public void OfferLayout_LeavesTheNameOutWhenNoProductTextIsNear()
    {
        var page = Page(Piece("ТОП", 100, 90, 10), Piece("ЦЕНА", 100, 102, 10), Piece("2.49", 100, 120, 40, 80), Piece("500 g/опаковка", 100, 162, 10));

        Assert.Null(Assert.Single(OfferLayout.Read(page)).Name);
    }

    [Fact]
    public void OfferLayout_SmallPriceWithItsOwnStruckPrice_IsAnOfferNotABeforePrice()
    {
        var page = Page(
            Piece("Ръчен хляб", 366, 440, 10),
            Piece("-50%", 367, 457, 8, 17),
            Piece("1.59 €", 388, 457, 8, 20),
            Piece("0.79€", 366, 463, 20, 36),
            Piece("Свински врат", 364, 560, 10),
            Piece("56%", 366, 493, 16, 28),
            Piece("0.69€", 364, 514, 40, 72));

        var offers = OfferLayout.Read(page);

        Assert.Equal(new BrochureOffer(1, "Ръчен хляб", 0.79m, 1.59m, 50), offers.Single(o => o.Price == 0.79m));
        Assert.Null(offers.Single(o => o.Price == 0.69m).RegularPrice);
    }

    [Fact]
    public void OfferLayout_LabelsHoldTheProductTextTogether_ButAreLeftOutOfIt()
    {
        var page = Page(
            Piece("BELBAKE", 20, 497, 10),
            Piece("Пшенично брашно", 20, 509, 10),
            Piece("Цена за kg", 20, 521, 8),
            Piece("Тип 650", 20, 531, 8),
            Piece("0.29€", 77, 514, 40, 73),
            Piece("В асортимента", 163, 524, 8));

        Assert.Equal("BELBAKE Пшенично брашно Тип 650", Assert.Single(OfferLayout.Read(page)).Name);
    }

    [Fact]
    public void OfferLayout_TwoPricesOfOneProduct_ShareItsName()
    {
        var page = Page(
            Piece("-50%", 367, 457, 8, 17),
            Piece("1.59 €", 388, 457, 8, 20),
            Piece("0.79€", 366, 463, 20, 36),
            Piece("С Lidl Plus", 366, 486, 6, 28),
            Piece("0.69€", 364, 514, 40, 72),
            Piece("Портокали", 300, 530, 10, 47));

        var offers = OfferLayout.Read(page);

        Assert.Equal(["Портокали", "Портокали"], offers.Select(o => o.Name));
    }

    [Fact]
    public void OfferLayout_LeavesOutLidlPointsPrices()
    {
        var page = Page(Piece("С Lidl точки", 100, 100, 13), Piece("0.01€", 100, 120, 20, 40));

        Assert.Empty(OfferLayout.Read(page));
    }

    [Fact]
    public void OfferLayout_LeavesOutFantasticoPointsTexts()
    {
        var page = Page(
            Piece("Бонбони RAFFAELLO", 100, 80, 10),
            Piece("или", 100, 112, 8),
            Piece("700 точк и", 100, 121, 8),
            Piece("4.34", 160, 100, 40, 80));

        Assert.Equal("Бонбони RAFFAELLO", Assert.Single(OfferLayout.Read(page)).Name);
    }

    [Fact]
    public void Matcher_FindsTheProductWeBuyOften_InAnyOfItsSpellings()
    {
        var matcher = new BrochureMatcher([new(Guid.NewGuid(), "Бира Schöfferhofer 0.5 л", 43), new(Guid.NewGuid(), "Портокали", 12), new(Guid.NewGuid(), "Шоколад Lindt", 1)]);

        Assert.Equal("Бира Schöfferhofer 0.5 л", matcher.Match("бира SCHOFFERHOFER Германия пшенична бутилка 500 мл")?.Name);
        Assert.Equal("Портокали", matcher.Match("Портокали кг")?.Name);
        Assert.Null(matcher.Match("PILSNER URQUELL Бира 5% алк. 6 х 0.5 l/опаковка"));
        Assert.Null(matcher.Match("Lindt Lindor Шоколадови бонбони")); // bought only once
        Assert.Null(matcher.Match(null));
    }

    [Theory]
    [InlineData("Тиквички", "Вита баница С тиква 460 g/бр.")]
    [InlineData("Краставици", "Кисели краставички 680 g/буркан")]
    public void Matcher_DoesNotTakeARelatedWord_ForTheProduct(string product, string offer)
    {
        var matcher = new BrochureMatcher([new(Guid.NewGuid(), product, 10)]);

        Assert.Null(matcher.Match(offer));
    }

    [Theory]
    [InlineData("Краставици", "Краставица кг")]
    [InlineData("Ябълки Златна", "Ябълка Златна делишес кг")]
    [InlineData("Сирене краве", "Краве сирене 400 g")]
    public void Matcher_StillFindsTheProduct_WithAnotherEnding(string product, string offer)
    {
        var matcher = new BrochureMatcher([new(Guid.NewGuid(), product, 10)]);

        Assert.Equal(product, matcher.Match(offer)?.Name);
    }

    [Fact]
    public void MixedScript_PutsBackCyrillicLettersOnlyInCyrillicWords()
    {
        Assert.Equal("500 g/опаковка DULANO", MixedScript.ToCyrillic("500 g/onakoвka DULANO"));
    }

    [Theory]
    [InlineData("Седмични предложения", BrochureKind.Weekly)]
    [InlineData("Кошница с грижа", BrochureKind.CareBasket)]
    [InlineData("Заслужава си", null)]
    public void Kinds_Lidl(string title, BrochureKind? kind) => Assert.Equal(kind, BrochureKinds.Lidl(title));

    [Theory]
    [InlineData("BG_bg_KDZ_1000_BG52-LFT", "Брошура с празнични намаления", BrochureKind.Weekly)]
    [InlineData("BG_bg_Magazine3_1000_BG52-OC3", "Част от съвместната инициатива с правителството", BrochureKind.CareBasket)]
    [InlineData("BG_bg_leaflet6_1000_BG52-OC2", "Играчки за всички", null)]
    public void Kinds_Kaufland(string id, string firstPage, BrochureKind? kind) => Assert.Equal(kind, BrochureKinds.Kaufland(id, firstPage));

    [Theory]
    [InlineData("Фантастико брошура", BrochureKind.Weekly)]
    [InlineData("Коледен каталог", null)]
    public void Kinds_Fantastico(string title, BrochureKind? kind) => Assert.Equal(kind, BrochureKinds.Fantastico(title));

    [Theory]
    [InlineData(BrochureChain.Lidl, 6, "6")]
    [InlineData(BrochureChain.Fantastico, 1, "1")]
    [InlineData(BrochureChain.Fantastico, 6, "10-11")]
    public void PageLabel_GivesThePrintedPages(BrochureChain chain, int sheet, string label) =>
        Assert.Equal(label, Brochure(chain, "x", BrochureKind.Weekly, 21, 27).PageLabel(sheet));

    [Fact]
    public async Task Refresh_ReadsEachNewGroceryBrochureOnce_AndSkipsThemedAndEndedOnes()
    {
        var lidl = new FakeCatalog(BrochureChain.Lidl,
            Brochure(BrochureChain.Lidl, "21-12-27-12", BrochureKind.Weekly, 21, 27),
            Brochure(BrochureChain.Lidl, "max-mila-world", null, 1, 31),
            Brochure(BrochureChain.Lidl, "14-12-20-12", BrochureKind.Weekly, 14, 20));
        var readings = new FakeReadings();
        var service = new BrochureService([lidl], new FakePages(), readings, new FixedTime(new DateTime(2026, 12, 21)));

        var first = await service.RefreshAsync(All, default);
        var second = await service.RefreshAsync(All, default);

        Assert.Equal(["21-12-27-12"], lidl.Downloaded);
        var reading = Assert.Single(second.Readings);
        Assert.Equal(new BrochureOffer(1, "Хляб", 1.10m, null, null), Assert.Single(reading.Offers));
        Assert.Empty(first.Problems);
        Assert.All(lidl.Files, f => Assert.False(File.Exists(f)));
    }

    [Fact]
    public async Task Refresh_GoesOnWithTheOtherChains_WhenOneIsDown()
    {
        var down = new FakeCatalog(BrochureChain.Fantastico) { Failure = new HttpRequestException("521") };
        var kaufland = new FakeCatalog(BrochureChain.Kaufland, Brochure(BrochureChain.Kaufland, "BG_bg_KDZ_1000_BG52-LFT", BrochureKind.Weekly, 21, 27));
        var service = new BrochureService([down, kaufland], new FakePages(), new FakeReadings(), new FixedTime(new DateTime(2026, 12, 21)));

        var refresh = await service.RefreshAsync(All, default);

        Assert.Single(refresh.Readings);
        Assert.Equal("Fantastico: 521", Assert.Single(refresh.Problems));
    }

    [Fact]
    public async Task Refresh_LeavesOutTheChainsNotTicked()
    {
        var lidl = new FakeCatalog(BrochureChain.Lidl, Brochure(BrochureChain.Lidl, "21-12-27-12", BrochureKind.Weekly, 21, 27));
        var kaufland = new FakeCatalog(BrochureChain.Kaufland, Brochure(BrochureChain.Kaufland, "BG_bg_KDZ_1000_BG52-LFT", BrochureKind.Weekly, 21, 27));
        var service = new BrochureService([lidl, kaufland], new FakePages(), new FakeReadings(), new FixedTime(new DateTime(2026, 12, 21)));

        await service.RefreshAsync(new HashSet<BrochureChain> { BrochureChain.Kaufland }, default);

        Assert.Empty(lidl.Downloaded);
        Assert.Single(kaufland.Downloaded);
    }

    [Fact]
    public async Task ReadLink_ReadsTheBrochureOfTheChainThatKnowsTheLink()
    {
        var lidl = new FakeCatalog(BrochureChain.Lidl);
        var fantastico = new FakeCatalog(BrochureChain.Fantastico) { Linked = Brochure(BrochureChain.Fantastico, "678397984", BrochureKind.Weekly, 17, 31) };
        var service = new BrochureService([lidl, fantastico], new FakePages(), new FakeReadings(), new FixedTime(new DateTime(2026, 12, 21)));

        var refresh = await service.ReadLinkAsync(" https://fantastico.test/view/678397984/ ", default);

        Assert.Equal(["678397984"], fantastico.Downloaded);
        Assert.Equal("678397984", Assert.Single(refresh.Readings).Brochure.Id);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadLinkAsync("https://other.test/x", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadLinkAsync("не е линк", default));
    }

    [Fact]
    public async Task Current_LeavesOutBrochuresThatEnded()
    {
        var readings = new FakeReadings();
        await readings.SaveAsync(new BrochureReading(Brochure(BrochureChain.Lidl, "old", BrochureKind.Weekly, 14, 20), [], DateTimeOffset.UnixEpoch), default);
        await readings.SaveAsync(new BrochureReading(Brochure(BrochureChain.Lidl, "now", BrochureKind.Weekly, 21, 27), [], DateTimeOffset.UnixEpoch), default);
        var service = new BrochureService([], new FakePages(), readings, new FixedTime(new DateTime(2026, 12, 21)));

        Assert.Equal("now", Assert.Single(await service.CurrentAsync(default)).Brochure.Id);
    }

    private static Brochure Brochure(BrochureChain chain, string id, BrochureKind? kind, int from, int to) =>
        new(chain, id, id, kind, new DateOnly(2026, 12, from), new DateOnly(2026, 12, to), new Uri("https://brochures.test/" + id + ".pdf"), new Uri("https://brochures.test/" + id));

    private sealed class FakeCatalog(BrochureChain chain, params Brochure[] brochures) : IBrochureCatalog
    {
        public Exception? Failure { get; init; }

        public List<string> Downloaded { get; } = [];

        public List<string> Files { get; } = [];

        public BrochureChain Chain => chain;

        public Brochure? Linked { get; init; }

        public Task<Brochure?> FromLinkAsync(Uri link, CancellationToken cancellationToken) =>
            Task.FromResult(link.Host == "fantastico.test" ? Linked : null);

        public Task<IReadOnlyList<Brochure>> ListAsync(CancellationToken cancellationToken) =>
            Failure is null ? Task.FromResult<IReadOnlyList<Brochure>>(brochures) : Task.FromException<IReadOnlyList<Brochure>>(Failure);

        public async Task DownloadAsync(Brochure brochure, string file, CancellationToken cancellationToken)
        {
            Downloaded.Add(brochure.Id);
            Files.Add(file);
            await File.WriteAllTextAsync(file, "%PDF", cancellationToken);
        }
    }

    /// <summary>Every brochure is one page with bread for 1.10.</summary>
    private sealed class FakePages : IPdfPageReader
    {
        public IReadOnlyList<PageText> Read(string file) =>
            [Page(Piece("Хляб", 100, 100, 10), Piece("1.10", 100, 120, 40, 80))];
    }

    private sealed class FakeReadings : IBrochureReadings
    {
        private readonly List<BrochureReading> _all = [];

        public Task<IReadOnlyList<BrochureReading>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrochureReading>>([.. _all]);

        public Task SaveAsync(BrochureReading reading, CancellationToken cancellationToken)
        {
            _all.Add(reading);
            return Task.CompletedTask;
        }

        public Task RemoveEndedBeforeAsync(DateOnly day, CancellationToken cancellationToken)
        {
            _all.RemoveAll(r => r.Brochure.ValidTo < day);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTime(DateTime local) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(local, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
