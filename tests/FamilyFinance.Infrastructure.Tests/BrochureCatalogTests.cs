using System.Net;
using System.Text;
using FamilyFinance.Application.Brochures;
using FamilyFinance.Infrastructure.Brochures;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>The chains' pages and the leaflet service answered from invented copies shaped like the real ones (21.12.2026).</summary>
public sealed class BrochureCatalogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "brochure-tests-" + Guid.NewGuid().ToString("N"));

    public BrochureCatalogTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Flyer(string title, string start, string end, string pdf, string link, string firstPage) => $$$"""
        {"success":true,"flyer":{"title":"{{{title}}}","startDate":"2026-12-17","endDate":"{{{end}}}","offerStartDate":"{{{start}}}","offerEndDate":"{{{end}}}",
         "pdfUrl":"{{{pdf}}}","flyerUrlAbsolute":"{{{link}}}","pages":[{"number":1,"altText":"{{{firstPage}}}","keyWords":"Портокали"}]}}
        """;

    [Fact]
    public async Task Lidl_ListsEachLinkedBrochureOnce_WithItsKindAndOfferDays()
    {
        var http = new FakeWeb()
            .Page(LidlCatalog.ListPage, """<a href="/l/bg/broshura/21-12-27-12/ar/0">1</a><a href="https://www.lidl.bg/l/bg/broshura/21-12-27-12/view/flyer/page/1">2</a><a href="/l/bg/broshura/max-mila-world/ar/0">3</a>""")
            .Page("flyer_identifier=21-12-27-12", Flyer("Седмични предложения", "2026-12-21", "2026-12-27", "https://pdf.test/lidl.pdf", "https://www.lidl.bg/l/bg/broshura/21-12-27-12/ar/0", "Страница 1"))
            .Page("flyer_identifier=max-mila-world", Flyer("Всичко за кучета и котки", "2026-11-23", "2027-12-31", "https://pdf.test/pets.pdf", "https://www.lidl.bg/x", "Страница 1"));
        var catalog = new LidlCatalog(http.Client, new SchwarzLeaflets(http.Client));

        var brochures = await catalog.ListAsync(default);

        Assert.Equal(2, brochures.Count);
        var weekly = brochures[0];
        Assert.Equal(("21-12-27-12", BrochureKind.Weekly, new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 27)), (weekly.Id, weekly.Kind, weekly.ValidFrom, weekly.ValidTo));
        Assert.Equal(new Uri("https://pdf.test/lidl.pdf"), weekly.Document);
        Assert.Null(brochures[1].Kind);
        Assert.DoesNotContain(http.Requested, r => r.Contains("region", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Kaufland_AsksForTheWholeCountry_AndTellsTheCareBasketByItsFirstPage()
    {
        var http = new FakeWeb()
            .Page(KauflandCatalog.ListPage, """<a href="https://leaflets.kaufland.com/bg-BG/BG_bg_KDZ_1000_BG52-LFT/ar/1000">a</a><a href="https://leaflets.kaufland.com/bg-BG/BG_bg_Magazine3_1000_BG52-OC3/ar/1000">b</a>""")
            .Page("flyer_identifier=BG_bg_KDZ_1000_BG52-LFT", Flyer("21.12.2026 - 27.12.2026", "2026-12-21", "2026-12-27", "https://pdf.test/k.pdf", "https://leaflets.kaufland.com/k", "Празнични намаления"))
            .Page("flyer_identifier=BG_bg_Magazine3_1000_BG52-OC3", Flyer("21.12.2026 - 27.12.2026", "2026-12-21", "2026-12-27", "https://pdf.test/c.pdf", "https://leaflets.kaufland.com/c", "Част от съвместната инициатива с правителството"));
        var catalog = new KauflandCatalog(http.Client, new SchwarzLeaflets(http.Client));

        var brochures = await catalog.ListAsync(default);

        Assert.Equal([BrochureKind.Weekly, BrochureKind.CareBasket], brochures.Select(b => b.Kind));
        Assert.All(http.Requested.Where(r => r.Contains("flyer_identifier", StringComparison.Ordinal)), r => Assert.Contains("region_id=1000&region_code=1000", r, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Leaflet_ThatCannotBeRead_IsReportedAsUnreadableData()
    {
        var http = new FakeWeb().Page("flyer_identifier=x", """{"success":false}""");

        await Assert.ThrowsAsync<InvalidDataException>(() => new SchwarzLeaflets(http.Client).GetAsync("x", null, default));
    }

    /// <summary>Shaped like fantastico.bg/special-offers on 21.12.2026: the viewer first, the title and days in inner blocks.</summary>
    private const string FantasticoPage = """
        <div class="brochure-switch hold-options active" data-url="https://online.flippingbook.com/view/678397984/" data-href="/special-offers/fantastiko-broshura17.12.2026 ?id=678397984">
          <div class="brochure-switch-inner"><img src="x.gif" /><div class="brochure-switch-inner-text">
          <p class="brochure-title">Фантастико брошура</p><p class="brochure-date"></p><div class="brochure-description">17.12.2026 - 06.01.2027 г.</div></div></div></div>
        <div class="brochure-switch hold-options " data-url="https://online.flippingbook.com/view/192753336/" data-href="/special-offers/koleden-katalog03.12.2026 ?id=192753336">
          <div class="brochure-switch-inner-text"><p class="brochure-title">Коледен &amp; празничен каталог</p><div class="brochure-description">03.12.2026 - 01.01.2027 г.</div></div></div>
        <div class="brochure-switch hold-options " data-url="https://online.flippingbook.com/view/891961478/" data-href="/special-offers/fantastiko-broshura10.03.2027?id=891961478">
          <div class="brochure-switch-inner-text"><p class="brochure-title">Инициатива "Кошница с грижа"</p><div class="brochure-description">Срок на инициативата: до 22.00 ч. на 10.03.2027 г.</div></div></div>
        <div class="brochure-switch hold-options " data-url="https://online.flippingbook.com/view/902299630/" data-href="/special-offers/legenda-tseni?id=902299630">
          <div class="brochure-switch-inner-text"><p class="brochure-title">Легенда цени</p><div class="brochure-description"></div></div></div>
        """;

    private const string FantasticoViewer = """
        var initialPolicies = [{"KeyId":"K1","PathPrefix":"://cdn.test/FB/00727320/","Policy":"public","Signature":"s1"},
          {"KeyId":"K2","PathPrefix":"://cdn.test/FB/00727320-private/","Policy":"private","Signature":"s2"}];
        var options = { PrivateContentRoot: 'https://cdn.test/FB/00727320-private/', Other: 1 };
        """;

    [Fact]
    public void Fantastico_ListsTheBrochuresWithTitleAndDays()
    {
        var brochures = FantasticoCatalog.Parse(FantasticoPage);

        Assert.Equal(3, brochures.Count); // „Легенда цени“ has no days
        Assert.Equal(("678397984", BrochureKind.Weekly, new DateOnly(2026, 12, 17), new DateOnly(2027, 1, 6)), (brochures[0].Id, brochures[0].Kind, brochures[0].ValidFrom, brochures[0].ValidTo));
        Assert.Equal("Коледен & празничен каталог", brochures[1].Title);
        Assert.Null(brochures[1].Kind);
        Assert.Equal((BrochureKind.CareBasket, (DateOnly?)null, new DateOnly(2027, 3, 10)), (brochures[2].Kind, brochures[2].ValidFrom, brochures[2].ValidTo));
    }

    [Fact]
    public async Task Fantastico_DownloadsThePdfWithTheSignatureOfThePrivateFiles()
    {
        var http = new FakeWeb()
            .Page("view/678397984", FantasticoViewer)
            .Page("publication.pdf", "%PDF-1.5");
        var catalog = new FantasticoCatalog(http.Client);
        var file = Path.Combine(_folder, "f.pdf");

        await catalog.DownloadAsync(FantasticoCatalog.Parse(FantasticoPage)[0], file, default);

        Assert.Equal("%PDF-1.5", await File.ReadAllTextAsync(file));
        Assert.Contains("https://cdn.test/FB/00727320-private/common/downloads/publication.pdf?Policy=private&Signature=s2&Key-Pair-Id=K2", http.Requested);
    }

    [Fact]
    public async Task RefusedRequest_SaysWhichSiteRefusedIt()
    {
        var http = new FakeWeb();

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => new FantasticoCatalog(http.Client).ListAsync(default));

        Assert.Equal("www.fantastico.bg отговори 404 (Not Found)", error.Message);
    }

    [Fact]
    public void Client_NamesTheProgram()
    {
        using var http = HttpFiles.NewClient();

        Assert.Contains("SemeyniFinansi", http.DefaultRequestHeaders.UserAgent.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Fantastico_ViewerWithoutSignatures_IsReportedAsUnreadableData() =>
        Assert.Throws<InvalidDataException>(() => FantasticoCatalog.SignedPdf("<html></html>"));

    [Fact]
    public async Task Readings_AreKeptBetweenStarts_AndEndedOnesForgotten()
    {
        var options = new BrochureOptions(Path.Combine(_folder, "cache"));
        var week = Brochure("now", 21, 27);
        using (var store = new JsonBrochureReadings(options))
        {
            await store.SaveAsync(new BrochureReading(Brochure("old", 14, 20), [], DateTimeOffset.UnixEpoch), default);
            await store.SaveAsync(new BrochureReading(week, [new BrochureOffer(6, "Хляб", 1.10m, 1.29m, 15)], DateTimeOffset.UnixEpoch), default);
            await store.RemoveEndedBeforeAsync(new DateOnly(2026, 12, 21), default);
        }

        using var again = new JsonBrochureReadings(options);
        var reading = Assert.Single(await again.ListAsync(default));
        Assert.Equal(week, reading.Brochure);
        Assert.Equal(new BrochureOffer(6, "Хляб", 1.10m, 1.29m, 15), Assert.Single(reading.Offers));
    }

    [Fact]
    public async Task Readings_DamagedFile_MeansNothingReadYet()
    {
        var options = new BrochureOptions(_folder);
        await File.WriteAllTextAsync(Path.Combine(_folder, "readings.v2.json"), "{not json");

        using var store = new JsonBrochureReadings(options);

        Assert.Empty(await store.ListAsync(default));
    }

    [Fact]
    public void PdfReader_GivesEachTextWithItsPlaceAndSize()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        page.AddText("Fresh bread", 10, new PdfPoint(50, 700), font);
        page.AddText("1.49", 40, new PdfPoint(50, 640), font);
        var file = Path.Combine(_folder, "page.pdf");
        File.WriteAllBytes(file, builder.Build());

        var read = Assert.Single(new PdfPigPageReader().Read(file));

        Assert.Equal(["Fresh bread", "1.49"], read.Lines.Select(l => l.Text));
        var (name, price) = (read.Lines[0], read.Lines[1]);
        Assert.True(price.Box.Top > name.Box.Bottom, "the price is printed under the name");
        Assert.True(price.Size > name.Size * 3);
        Assert.Equal(new BrochureOffer(1, "Fresh bread", 1.49m, null, null), Assert.Single(OfferLayout.Read(read)));
    }

    [Fact]
    public void PdfReader_FileThatIsNoPdf_IsReportedAsUnreadableData()
    {
        var file = Path.Combine(_folder, "broken.pdf");
        File.WriteAllText(file, "<html>Service unavailable</html>");

        Assert.Throws<InvalidDataException>(() => new PdfPigPageReader().Read(file));
    }

    private static Brochure Brochure(string id, int from, int to) =>
        new(BrochureChain.Lidl, id, "Седмични предложения", BrochureKind.Weekly, new DateOnly(2026, 12, from), new DateOnly(2026, 12, to), new Uri("https://pdf.test/" + id), new Uri("https://lidl.test/" + id));

    /// <summary>Answers each address that contains a given part with its text; anything else is not found.</summary>
    private sealed class FakeWeb : HttpMessageHandler
    {
        private readonly List<(string Part, string Body)> _pages = [];

        public FakeWeb() => Client = new HttpClient(this);

        public HttpClient Client { get; }

        public List<string> Requested { get; } = [];

        public FakeWeb Page(string part, string body)
        {
            _pages.Add((part, body));
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var address = request.RequestUri!.ToString();
            Requested.Add(address);
            var page = _pages.FirstOrDefault(p => address.Contains(p.Part, StringComparison.Ordinal));
            return Task.FromResult(page.Body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(page.Body, Encoding.UTF8) });
        }
    }
}
