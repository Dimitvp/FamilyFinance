using System.Globalization;
using System.Text;

namespace FamilyFinance.Application.Investments;

/// <summary>
/// Reads the CSV version of an IBKR Activity Statement (Performance &amp; Reports → Statements → Activity → CSV).
/// Every line starts with its section name and "Header" or "Data"; columns are found by their header names,
/// so the parser survives IBKR adding or reordering columns.
/// </summary>
public static class IbkrStatementParser
{
    /// <summary>IBKR writes trade times in the account's time zone, US/Eastern unless changed.</summary>
    public static BrokerStatement Parse(TextReader reader, TimeZoneInfo statementTimeZone)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(statementTimeZone);
        var headers = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        var trades = new List<BrokerTrade>();
        var instruments = new Dictionary<string, BrokerInstrument>(StringComparer.OrdinalIgnoreCase);
        var positions = new Dictionary<string, BrokerPosition>(StringComparer.OrdinalIgnoreCase);
        var dividends = new Dictionary<(string Symbol, string Currency, DateOnly Date), (string? Isin, decimal Gross, decimal Withheld)>();
        string? period = null;

        while (reader.ReadLine() is { } line)
        {
            var fields = CsvLine.Split(line);
            if (fields.Count < 3)
            {
                continue;
            }

            var (section, kind) = (fields[0], fields[1]);
            if (kind == "Header")
            {
                headers[section] = fields.Select((name, index) => (name, index)).GroupBy(f => f.name).ToDictionary(g => g.Key, g => g.First().index);
                continue;
            }

            if (kind != "Data" || !headers.TryGetValue(section, out var columns))
            {
                continue;
            }

            string? Field(string name) => columns.TryGetValue(name, out var i) && i < fields.Count && fields[i].Length > 0 ? fields[i] : null;

            if (section == "Trades" && (Field("DataDiscriminator") is null or "Order" or "Trade") && Field("Asset Category") == "Stocks")
            {
                trades.Add(new BrokerTrade(
                    Required(Field("Symbol"), "Symbol"),
                    Required(Field("Currency"), "Currency"),
                    ParseTime(Required(Field("Date/Time"), "Date/Time"), statementTimeZone),
                    Number(Field("Quantity")),
                    Number(Field("T. Price")),
                    Math.Abs(Number(Field("Comm/Fee") ?? Field("Comm/Fee in EUR")))));
            }
            else if (section == "Open Positions" && Field("DataDiscriminator") == "Summary" && Field("Asset Category") == "Stocks" && Field("Symbol") is { } held)
            {
                positions[held] = new BrokerPosition(held, Number(Field("Quantity")), Number(Field("Cost Basis")));
            }
            else if (section is "Dividends" or "Withholding Tax"
                && Field("Currency") is { } currency && !currency.StartsWith("Total", StringComparison.Ordinal)
                && Field("Date") is { } date && Field("Description") is { } description
                && DividendSymbol(description) is { } payer)
            {
                var key = (payer.Symbol, currency, DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture));
                var (isin, gross, withheld) = dividends.GetValueOrDefault(key);
                var amount = Number(Field("Amount"));
                dividends[key] = section == "Dividends"
                    ? (isin ?? payer.Isin, gross + amount, withheld)
                    : (isin ?? payer.Isin, gross, withheld - amount); // withholding is negative; a refund is positive
            }
            else if (section == "Statement" && Field("Field Name") == "Period")
            {
                period = Field("Field Value");
            }
            else if (section == "Financial Instrument Information" && (Field("Asset Category") is null or "Stocks") && Field("Symbol") is { } symbol)
            {
                instruments[symbol] = new BrokerInstrument(symbol, Field("Description"), Field("Security ID"), Field("Listing Exch"));
            }
        }

        var paid = dividends
            .Where(d => d.Value.Gross > 0m)
            .Select(d => new BrokerDividend(d.Key.Symbol, d.Value.Isin, d.Key.Currency, d.Key.Date, d.Value.Gross, Math.Clamp(d.Value.Withheld, 0m, d.Value.Gross)))
            .OrderBy(d => d.PaidOn)
            .ThenBy(d => d.Symbol, StringComparer.Ordinal)
            .ToList();
        if (!headers.ContainsKey("Trades") && paid.Count > 0)
        {
            return new BrokerStatement(BrokerStatement.Ibkr, [], instruments, positions, period, paid);
        }

        if (!headers.ContainsKey("Trades"))
        {
            throw new FormatException(period is not null && headers.ContainsKey("Open Positions")
                ? $"Извлечението е за {period} и в него няма сделки. Свали го отново за период от първата покупка досега (Year to Date или Custom)."
                : "Във файла няма раздел „Trades“. Свали Activity Statement от IBKR във формат CSV.");
        }

        return new BrokerStatement(BrokerStatement.Ibkr, trades, instruments, positions, period, paid);
    }

    /// <summary>"VWRL(IE00B3RBWM25) Cash Dividend USD 0.6 per Share (Ordinary Dividend)" → VWRL and its ISIN.</summary>
    private static (string Symbol, string? Isin)? DividendSymbol(string description)
    {
        var open = description.IndexOf('(', StringComparison.Ordinal);
        var close = open < 0 ? -1 : description.IndexOf(')', open);
        if (open <= 0 || close < 0)
        {
            return null;
        }

        var symbol = description[..open].Trim();
        var isin = description[(open + 1)..close].Trim();
        return symbol.Length == 0 ? null : (symbol, isin.Length == 12 ? isin : null);
    }

    /// <summary>Yahoo symbol for an IBKR listing exchange (IBIS → .DE …); null when unknown.</summary>
    public static string? YahooSuffix(string? listingExchange) => listingExchange?.ToUpperInvariant() switch
    {
        null => null,
        var x when x.StartsWith("IBIS", StringComparison.Ordinal) || x.StartsWith("FWB", StringComparison.Ordinal) || x == "GETTEX" => ".DE",
        var x when x.StartsWith("BVME", StringComparison.Ordinal) => ".MI",
        var x when x.StartsWith("SBF", StringComparison.Ordinal) => ".PA",
        var x when x.StartsWith("AEB", StringComparison.Ordinal) => ".AS",
        var x when x.StartsWith("LSE", StringComparison.Ordinal) => ".L",
        var x when x.StartsWith("EBS", StringComparison.Ordinal) => ".SW",
        "NASDAQ" or "NYSE" or "ARCA" or "AMEX" or "BATS" => string.Empty,
        _ => null,
    };

    private static string Required(string? value, string column) =>
        value ?? throw new FormatException($"Липсва колона или стойност „{column}“ в „Trades“.");

    private static decimal Number(string? text) =>
        text is null ? 0m : decimal.Parse(text.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture);

    /// <summary>"2026-05-14, 04:42:36" in the statement's time zone.</summary>
    private static DateTimeOffset ParseTime(string text, TimeZoneInfo zone)
    {
        var local = DateTime.ParseExact(text.Replace(",", string.Empty, StringComparison.Ordinal), ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }
}
