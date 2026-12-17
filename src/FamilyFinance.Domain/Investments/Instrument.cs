using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Investments;

/// <summary>Where the live price comes from (the providers of the PriceTicker widget).</summary>
public enum PriceSource
{
    /// <summary>Yahoo Finance chart endpoint: European ETFs by symbol with exchange suffix (SXR8.DE, SMH.MI).</summary>
    Yahoo,

    /// <summary>Twelve Data: crypto such as BTC/EUR (needs a free API key).</summary>
    TwelveData,

    /// <summary>No live price; valued at the last trade price.</summary>
    None,

    /// <summary>
    /// A bar or coin valued at what a dealer would pay for it today: the best buyback on its <see cref="Instrument.PricePages"/>.
    /// </summary>
    BullionBuyback,
}

public enum InstrumentType
{
    Etf,
    Stock,
    Bond,
    PhysicalGold,
    Crypto,
    PhysicalSilver,
}

/// <summary>A dealer's buyback price seen on a day (the last one read that day).</summary>
public sealed record DailyPrice(DateOnly Day, decimal Price);

/// <summary>
/// A tradable instrument identified by ISIN and listed on a specific exchange.
/// The same ISIN on two exchanges (SXR8 on Xetra vs. CSPX on LSE) are two instruments,
/// because price and currency differ.
/// </summary>
public sealed class Instrument : Entity
{
    private static readonly Dictionary<string, string> ExchangeBySuffix = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DE"] = "XETRA",
        ["F"] = "FRANKFURT",
        ["MI"] = "BORSA ITALIANA",
        ["PA"] = "EURONEXT PARIS",
        ["AS"] = "EURONEXT AMSTERDAM",
        ["L"] = "LSE",
        ["SW"] = "SIX",
    };

    /// <summary>
    /// Yahoo suffixes of regulated markets in the EU and EEA (Xetra, Frankfurt, Milan, Paris, Amsterdam, Brussels,
    /// Lisbon, Madrid, Vienna, Dublin, Helsinki, Stockholm, Copenhagen, Oslo, Warsaw). London (since Brexit),
    /// Switzerland and the US are not among them.
    /// </summary>
    private static readonly HashSet<string> EuRegulatedSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "DE", "F", "MI", "PA", "AS", "BR", "LS", "MC", "VI", "IR", "HE", "ST", "CO", "OL", "WA",
    };

    /// <param name="quoteSymbol">Symbol at the price source, e.g. SXR8.DE (Yahoo) or BTC/EUR (Twelve Data).</param>
    public Instrument(Guid id, string quoteSymbol, string name, Currency currency, InstrumentType type, string? isin = null, PriceSource source = PriceSource.Yahoo)
        : base(id)
    {
        QuoteSymbol = Guard.NotBlank(quoteSymbol, nameof(quoteSymbol)).ToUpperInvariant();
        var dot = QuoteSymbol.LastIndexOf('.');
        Ticker = dot > 0 ? QuoteSymbol[..dot] : QuoteSymbol;
        Exchange = dot > 0 ? ExchangeBySuffix.GetValueOrDefault(QuoteSymbol[(dot + 1)..], QuoteSymbol[(dot + 1)..]) : string.Empty;
        Isin = string.IsNullOrWhiteSpace(isin) ? null : ValidateIsin(isin);
        Currency = currency;
        Name = Guard.NotBlank(name, nameof(name));
        Type = type;
        Source = source;
    }

    private List<string> _pricePages = [];
    private List<DailyPrice> _dailyPrices = [];

    private Instrument()
    {
        QuoteSymbol = string.Empty;
        Ticker = string.Empty;
        Exchange = string.Empty;
        Name = string.Empty;
    }

    /// <summary>Symbol at the price source (SXR8.DE).</summary>
    public string QuoteSymbol { get; private set; }

    public PriceSource Source { get; private set; }

    public string Ticker { get; private set; }

    public string? Isin { get; private set; }

    /// <summary>Exchange read from the symbol suffix (.DE → XETRA); empty when the symbol has none.</summary>
    public string Exchange { get; private set; }

    public Currency Currency { get; private set; }

    public string Name { get; private set; }

    public InstrumentType Type { get; private set; }

    /// <summary>For <see cref="PriceSource.BullionBuyback"/>: the product's pages at the dealers (igold, Tavex).</summary>
    public IReadOnlyList<string> PricePages => _pricePages;

    /// <summary>
    /// Connects the instrument to another price source, e.g. one first entered without a live price that turns out to
    /// be quoted on Yahoo. The trades stay as they are; only where today's price and its history come from changes.
    /// </summary>
    public void ChangePriceSource(PriceSource source, string quoteSymbol, IReadOnlyList<string> pricePages)
    {
        ArgumentNullException.ThrowIfNull(pricePages);
        var symbol = Guard.NotBlank(quoteSymbol, nameof(quoteSymbol)).Trim().ToUpperInvariant();
        var dot = symbol.LastIndexOf('.');
        QuoteSymbol = symbol;
        Ticker = dot > 0 ? symbol[..dot] : symbol;
        Exchange = dot > 0 ? ExchangeBySuffix.GetValueOrDefault(symbol[(dot + 1)..], symbol[(dot + 1)..]) : string.Empty;
        if (Source != source)
        {
            Source = source;
            LastPrice = null;
            LastPriceAt = null;
        }

        _pricePages = [];
        UsePricePages(pricePages);
        if (source != PriceSource.BullionBuyback)
        {
            _dailyPrices = [];
        }
    }

    /// <summary>Where a bullion instrument's buyback is read; only bullion instruments have pages.</summary>
    public void UsePricePages(IReadOnlyList<string> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        if (Source != PriceSource.BullionBuyback)
        {
            if (pages.Count > 0)
            {
                throw new DomainException("Страници на търговци има само за злато и сребро с цена от изкупуване.");
            }

            return;
        }

        if (pages.Count == 0)
        {
            throw new DomainException("Добави страницата на продукта при търговеца (igold, Tavex), за да се чете цената му.");
        }

        _pricePages = [.. pages];
    }

    /// <summary>
    /// For bullion, which has no price history anywhere: the buyback read each day, so the value can be charted.
    /// Exchange-traded instruments get their history from the price source instead.
    /// </summary>
    public IReadOnlyList<DailyPrice> DailyPrices => _dailyPrices;

    public bool IsBullion => Source == PriceSource.BullionBuyback;

    /// <summary>Keeps the day's buyback (the latest one read that day wins); other instruments keep nothing.</summary>
    public void RecordDailyPrice(DateOnly day, decimal price)
    {
        if (!IsBullion || price <= 0m)
        {
            return;
        }

        _dailyPrices.RemoveAll(p => p.Day == day);
        _dailyPrices.Add(new DailyPrice(day, price));
        _dailyPrices.Sort((a, b) => a.Day.CompareTo(b.Day));
    }

    /// <summary>Last live price seen, kept so balances and net worth can be shown without going online.</summary>
    /// <summary>
    /// The price symbol is of an EU or EEA regulated market. This is where the app reads the price, not necessarily
    /// where a trade was executed - that is on the broker's confirmation.
    /// </summary>
    public bool IsOnEuRegulatedMarket =>
        QuoteSymbol.LastIndexOf('.') is var dot and > 0 && EuRegulatedSuffixes.Contains(QuoteSymbol[(dot + 1)..]);

    /// <summary>The cake layer the user put it in; null leaves it to <see cref="CakeLayerOrDefault"/>.</summary>
    public CakeLayer? CakeLayer { get; private set; }

    /// <summary>
    /// Where it sits in the cake: the user's choice, else gold and silver as gold, single shares and crypto as
    /// cherries and the rest (ETFs, bonds) as the broad-index base - a thematic ETF has to be moved to the glaze by hand.
    /// </summary>
    public CakeLayer CakeLayerOrDefault => CakeLayer ?? Type switch
    {
        InstrumentType.PhysicalGold or InstrumentType.PhysicalSilver => Investments.CakeLayer.Gold,
        InstrumentType.Stock or InstrumentType.Crypto => Investments.CakeLayer.Cherry,
        _ => Investments.CakeLayer.BroadIndex,
    };

    public void PlaceInCake(CakeLayer? layer) => CakeLayer = layer;

    public decimal? LastPrice { get; private set; }

    public DateTimeOffset? LastPriceAt { get; private set; }

    /// <summary>Remembers a live price; an older quote never replaces a newer one.</summary>
    public void RecordPrice(decimal price, DateTimeOffset asOf)
    {
        if (price <= 0m)
        {
            throw new DomainException("A price must be greater than zero.");
        }

        if (LastPriceAt is { } known && asOf < known)
        {
            return;
        }

        LastPrice = price;
        LastPriceAt = asOf;
    }

    /// <summary>
    /// Yahoo reads a plain ticker with no exchange suffix (AAPL, ADS) as a US listing in dollars. A position in another
    /// currency with such a symbol never gets a live price, so the exchange has to be named (ADS.DE for Xetra).
    /// Symbols with any other mark (BTC-EUR, GC=F, ^GDAXI) are left alone.
    /// </summary>
    public static void EnsureYahooSymbolFits(string quoteSymbol, Currency currency)
    {
        var symbol = Guard.NotBlank(quoteSymbol, nameof(quoteSymbol)).Trim().ToUpperInvariant();
        var isPlainTicker = symbol.All(char.IsAsciiLetterOrDigit);
        if (isPlainTicker && currency != Currency.Usd)
        {
            throw new DomainException(
                $"В Yahoo символ без борса ({symbol}) е американска акция в долари, а позицията е в {currency.Code}. " +
                $"Добави борсата след точка, напр. {symbol}.DE за Xetra, {symbol}.MI за Милано, {symbol}.PA за Париж.");
        }
    }

    /// <summary>ISIN: 2 letters, 9 alphanumerics, 1 check digit (Luhn over the letter-expanded string).</summary>
    public static string ValidateIsin(string isin)
    {
        var value = Guard.NotBlank(isin, nameof(isin)).ToUpperInvariant();
        if (value.Length != 12 || !char.IsAsciiLetter(value[0]) || !char.IsAsciiLetter(value[1]) || !value.All(char.IsAsciiLetterOrDigit) || !char.IsAsciiDigit(value[11]))
        {
            throw new DomainException($"'{isin}' is not a valid ISIN format.");
        }

        var digits = string.Concat(value[..11].Select(c => char.IsAsciiDigit(c) ? c.ToString() : (c - 'A' + 10).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var sum = 0;
        var doubleIt = true;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var d = digits[i] - '0';
            if (doubleIt)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
            doubleIt = !doubleIt;
        }

        var check = (10 - (sum % 10)) % 10;
        if (check != value[11] - '0')
        {
            throw new DomainException($"'{isin}' has an invalid ISIN check digit.");
        }

        return value;
    }
}
