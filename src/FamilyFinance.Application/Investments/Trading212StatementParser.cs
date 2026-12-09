using System.Globalization;

namespace FamilyFinance.Application.Investments;

/// <summary>
/// Reads Trading 212's history export (History → Export CSV). One row per event; the columns are found by their
/// header names, so older and newer exports (which add or rename a few columns) both work:
/// <list type="bullet">
/// <item>buys and sells ("Market buy", "Limit sell"…): shares, price per share and its currency;</item>
/// <item>dividends ("Dividend (Ordinary)"…): "Price / share" is what was paid per share after the tax kept at source,
/// and "Withholding tax" is that tax, so the gross is the two together.</item>
/// </list>
/// Deposits, withdrawals, interest and currency conversions are not positions and are left out.
/// </summary>
public static class Trading212StatementParser
{
    public static BrokerStatement Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var header = reader.ReadLine() ?? throw new FormatException("Файлът е празен.");
        var columns = CsvLine.Split(header).Select((name, index) => (name, index)).GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First().index, StringComparer.OrdinalIgnoreCase);
        if (!columns.ContainsKey("Action") || !columns.ContainsKey("No. of shares"))
        {
            throw new FormatException("Това не е история от Trading 212 (липсват колони „Action“ и „No. of shares“).");
        }

        var trades = new List<BrokerTrade>();
        var instruments = new Dictionary<string, BrokerInstrument>(StringComparer.OrdinalIgnoreCase);
        var dividends = new List<BrokerDividend>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            var fields = CsvLine.Split(line);
            string? Field(string name) => columns.TryGetValue(name, out var i) && i < fields.Count && fields[i].Length > 0 ? fields[i] : null;

            var action = Field("Action") ?? string.Empty;
            if (Field("Ticker") is not { } ticker)
            {
                continue; // deposits, interest, conversions
            }

            var isin = Field("ISIN");
            instruments.TryAdd(ticker, new BrokerInstrument(ticker, Field("Name"), isin, null));
            var shares = Number(Field("No. of shares"));
            var price = Number(Field("Price / share"));
            var currency = Field("Currency (Price / share)") ?? Field("Currency") ?? throw new FormatException($"Липсва валута за {ticker}.");
            var time = ParseTime(Field("Time") ?? throw new FormatException($"Липсва час за {ticker}."));

            if (action.EndsWith(" buy", StringComparison.OrdinalIgnoreCase) || action.EndsWith(" sell", StringComparison.OrdinalIgnoreCase))
            {
                var sign = action.EndsWith(" sell", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;
                trades.Add(new BrokerTrade(ticker, currency, time, sign * shares, price, 0m));
            }
            else if (action.StartsWith("Dividend", StringComparison.OrdinalIgnoreCase))
            {
                var net = decimal.Round(shares * price, 2, MidpointRounding.AwayFromZero);
                var withheld = Field("Currency (Withholding tax)") is { } taxCurrency && !string.Equals(taxCurrency, currency, StringComparison.OrdinalIgnoreCase)
                    ? throw new FormatException($"Дивидентът на {ticker} е в {currency}, а удържаният данък — в {taxCurrency}; въведи го ръчно.")
                    : Math.Abs(Number(Field("Withholding tax")));
                dividends.Add(new BrokerDividend(ticker, isin, currency, DateOnly.FromDateTime(time.UtcDateTime), net + withheld, withheld));
            }
        }

        if (trades.Count == 0 && dividends.Count == 0)
        {
            throw new FormatException("В историята от Trading 212 няма покупки, продажби или дивиденти.");
        }

        return new BrokerStatement(BrokerStatement.Trading212, trades, instruments, null, null, dividends);
    }

    private static decimal Number(string? text) =>
        text is null ? 0m : decimal.Parse(text, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture);

    /// <summary>"2026-03-02 14:31:07" (newer exports, also with milliseconds) or "02/03/2026 14:31" (older); taken as UTC.</summary>
    private static DateTimeOffset ParseTime(string text)
    {
        string[] formats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss.ff", "yyyy-MM-dd HH:mm:ss.f", "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss"];
        return DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc)
            ? new DateTimeOffset(utc, TimeSpan.Zero)
            : throw new FormatException($"Непознат формат на час: {text}.");
    }
}

/// <summary>Reads a broker's CSV export, whichever broker it is from (recognised by its first line).</summary>
public static class BrokerStatements
{
    /// <summary>IBKR writes trade times in US/Eastern unless the account's time zone was changed.</summary>
    private static readonly TimeZoneInfo IbkrTimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    public static bool IsIbkr(string firstLine) => firstLine.StartsWith("Statement,Header", StringComparison.Ordinal);

    public static bool IsTrading212(string firstLine) =>
        firstLine.StartsWith("Action,Time", StringComparison.Ordinal) && firstLine.Contains("No. of shares", StringComparison.Ordinal);

    /// <exception cref="FormatException">The file is not a statement the app can read.</exception>
    public static BrokerStatement Read(Stream csv)
    {
        using var reader = new StreamReader(csv);
        var text = reader.ReadToEnd();
        var firstLine = text.TrimStart('﻿').Split('\n', 2)[0].TrimEnd('\r');
        using var lines = new StringReader(text.TrimStart('﻿'));
        return IsIbkr(firstLine) ? IbkrStatementParser.Parse(lines, IbkrTimeZone)
            : IsTrading212(firstLine) ? Trading212StatementParser.Parse(lines)
            : throw new FormatException("Не разпознавам файла. Нужен е Activity Statement (CSV) от IBKR или история (CSV) от Trading 212.");
    }
}
