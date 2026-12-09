using System.IO.Compression;
using System.Text;
using FamilyFinance.Application.ShopPrices;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Tests;

public sealed class ShopPricesTests
{
    // Layout of the KZP open data CSVs; stores and prices are made up.
    internal const string Lidl = """
        "Населено място","Търговски обект","Наименование на продукта","Код на продукта","Категория","Цена на дребно","Цена в промоция"
        "68134","106 - София/ул. Хан Кубрат 67","Минерална вода Devin 1,5 л","0001","1","0.65",""
        "68134","107 - София/бул. България 1","Минерална вода Devin 1,5 л","0001","1","0.65","0.55"
        "68134","106 - София/ул. Хан Кубрат 67","Краставици на кг","0002","2","1.75",""
        "10447","120 - В.Търново/ул. Нар.будители25","Минерална вода Devin 1,5 л","0001","1","0.49",""
        "68134","106 - София/ул. Хан Кубрат 67","Подаръчна торбичка","0003","9","0",""
        """;

    internal const string Kaufland = """
        "Населено място","Търговски обект","Наименование на продукта","Код на продукта","Категория","Цена на дребно","Цена в промоция"
        "68134","Кауфланд София-Младост - ул. Филип Аврамов 3","Девин минерална вода 1,5л","00011","1","0.59","0"
        "68134","Кауфланд София-Младост - ул. Филип Аврамов 3","Девин минерална вода 0,5л","00012","1","0.39","0"
        "68134","Кауфланд София-Младост - ул. Филип Аврамов 3","Шампоан с авокадо 280 мл","00013","80","3.99","0"
        """;

    public static MemoryStream Archive(params (string File, string Csv)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (file, csv) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(file).Open(), new UTF8Encoding(true));
                writer.Write(csv);
            }
        }

        stream.Position = 0;
        return stream;
    }

    public static ShopPriceSnapshot Snapshot()
    {
        using var zip = Archive(("Лидл България_131071587.csv", Lidl), ("Кауфланд България_131129282.csv", Kaufland));
        return new ShopPriceSnapshot(new DateOnly(2026, 11, 26), KzpOpenData.Sofia, KzpOpenData.ReadArchive(zip, KzpOpenData.Sofia));
    }

    [Theory]
    [InlineData("Лидл България_131071587.csv", "Лидл")]
    [InlineData("ФАНТАСТИКО (ФАНТАСТИКО ГРУП ООД)_206255903.csv", "Фантастико")]
    [InlineData("Билла (Билла България ЕООД)_130007884.csv", "Билла")]
    [InlineData("T Market (Максима България ЕООД)_131324923.csv", "T Market")]
    [InlineData("ДМ България (ДМ България ЕООД)_200150888.csv", "ДМ")]
    public void ChainName_DropsCompanyAndEik(string file, string chain) => Assert.Equal(chain, KzpOpenData.ChainName(file));

    [Fact]
    public void ReadArchive_KeepsOnlyTheSettlement_SkipsZeroPrices_AndReadsPromotions()
    {
        var snapshot = Snapshot();

        Assert.Equal(6, snapshot.Offers.Count);
        Assert.DoesNotContain(snapshot.Offers, o => o.Store.Contains("Търново", StringComparison.Ordinal) || o.Name.Contains("торбичка", StringComparison.Ordinal));
        var promo = Assert.Single(snapshot.Offers, o => o.IsPromo);
        Assert.Equal(0.55m, promo.Price);
        Assert.Equal(0.65m, promo.RetailPrice);
        Assert.All(snapshot.Offers.Where(o => o.Chain == "Кауфланд"), o => Assert.False(o.IsPromo)); // "0" means no promotion
        Assert.Equal(["Кауфланд", "Лидл"], snapshot.Chains);
        Assert.Equal(3, snapshot.StoreCount);
    }

    [Fact]
    public void Offer_PricesPerComparableUnit()
    {
        var snapshot = Snapshot();

        var water = snapshot.Offers.First(o => o.Name == "Девин минерална вода 0,5л");
        Assert.Equal(new ProductSize(QuantityUnit.Litre, 0.5m), water.Size);
        Assert.Equal(0.78m, water.PricePerUnit);
        var cucumbers = snapshot.Offers.Single(o => o.Name == "Краставици на кг");
        Assert.Equal(new ProductSize(QuantityUnit.Kilogram, 1m), cucumbers.Size);
        Assert.Equal(1.75m, cucumbers.PricePerUnit);
    }

    [Fact]
    public void Suggest_FindsTheSameProductAcrossAlphabets_AndPrefersTheSameSize()
    {
        var product = Product.ForLine(Guid.NewGuid(), "Минерална вода Девин 1.5 л", "напитки", QuantityUnit.Piece);

        var candidates = ShopOfferMatcher.Suggest(product, Snapshot());

        // Equal matches: the one cheaper today (Lidl's promotion) first; the 0.5 l bottle scores lower.
        Assert.Equal(["Минерална вода Devin 1,5 л", "Девин минерална вода 1,5л", "Девин минерална вода 0,5л"], candidates.Select(c => c.Item.Name));
        var lidl = candidates[0];
        Assert.Equal(0.55m, lidl.CheapestPrice);
        Assert.Equal(2, lidl.Stores);
        Assert.DoesNotContain(candidates, c => c.Item.Name.Contains("Шампоан", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Бира Schöfferhofer кен", "Бира Шьофенхофер грейпфрут кен 0,5 л")]
    [InlineData("Пуешки кренвирши", "КРЕНВИРШИ ПУЕШКИ ВИТРИНА")]
    [InlineData("Хляб Добруджа нарязан 830 г", "СИМ 830ГР ХЛЯБ ДОБРУДЖА НАРЯЗАН")]
    public void Score_MatchesDifferentSpellings(string ours, string theirs)
    {
        var product = Product.ForLine(Guid.NewGuid(), ours, "храна", QuantityUnit.Piece);
        var offer = new ShopOffer("Верига", "Обект", theirs, 1, 1m, null);

        var score = ShopOfferMatcher.Score(ShopOfferMatcher.Words(product.Name), new ProductSize(product.ComparableUnit, product.UnitsPerPackage), offer);

        Assert.True(score >= ShopOfferMatcher.MinimumScore, $"score {score}");
    }

    [Fact]
    public void Filter_LeavesOutChains_AndKeepsOnlyStoresWithTheWords()
    {
        var snapshot = Snapshot();

        Assert.True(ShopFilter.Default.Allows(snapshot.Offers[0]));
        Assert.DoesNotContain("Лидл", snapshot.Where(new ShopFilter(["лидл"], [])).Chains);
        var nearby = snapshot.Where(new ShopFilter([], ShopFilter.ParseWords(" Младост ; хан кубрат,")));
        Assert.Equal(["Кауфланд", "Лидл"], nearby.Chains);
        Assert.Equal(2, nearby.StoreCount); // Kaufland Младост and Lidl Хан Кубрат; Lidl бул. България is out
        Assert.Equal(nearby.Date, snapshot.Date);
    }
}

public sealed class SettlementSearchTests
{
    private const string Shops = """
        "Населено място","Търговски обект","Наименование на продукта","Код на продукта","Категория","Цена на дребно","Цена в промоция"
        "56784","гр. Пловдив, бул. Васил Априлов 102","Хляб","1","1","1.20","0"
        "56784","ПЛОВДИВ УЛ. ГЕРЛОВО 1","Хляб","1","1","1.20","0"
        "56784","гр.Пловдив, ул. Йордан Гавазов 23","Мляко","2","1","1.90","0"
        "00702","гр. Асеновград, ул. Пловдивска 5","Хляб","1","1","1.10","0"
        "68134","гр. София, ул. Пловдив 3","Хляб","1","1","1.30","0"
        """;

    // A chain that quotes its header names: it used to be skipped entirely.
    private const string QuotedHeader = "Населено място,\"\"\"Търговски обект\"\"\",\"\"\"Наименование на продукта\"\"\",\"\"\"Код на продукта\"\"\",\"\"\"Категория\"\"\",\"\"\"Цена на дребно\"\"\",\"\"\"Цена в промоция\"\"\"\n"
        + "56784,\"гр. Пловдив, ул. Х 1\",\"Ябълки\",3,1,2.50,0\n";

    [Fact]
    public void FindSettlements_RanksTheCodeWhoseShopsNameThePlace_AsAWord()
    {
        using var zip = ShopPricesTests.Archive(("Верига_1.csv", Shops));

        var found = KzpOpenData.FindSettlements(zip, "пловдив");

        Assert.Equal(("56784", 3), (found[0].Code, found[0].Stores));
        Assert.DoesNotContain(found, f => f.Code == "00702"); // "Пловдивска" is a street, not the town
        Assert.Equal(1, found.Single(f => f.Code == "68134").Stores);
    }

    [Fact]
    public void ReadArchive_ReadsChainsThatQuoteTheirHeader()
    {
        using var zip = ShopPricesTests.Archive(("Друга_2.csv", QuotedHeader));

        var offer = Assert.Single(KzpOpenData.ReadArchive(zip, "56784"));

        Assert.Equal(("Ябълки", 2.50m), (offer.Name, offer.Price));
    }
}

public sealed class SettlementCodeTests
{
    [Theory]
    [InlineData("2676", "02676")]
    [InlineData("02676", "02676")]
    [InlineData(" 68134 ", "68134")]
    public void Code_RestoresTheLeadingZero(string text, string code) => Assert.Equal(code, KzpOpenData.Code(text));
}
