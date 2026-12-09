using System.Globalization;
using System.Text.RegularExpressions;

namespace FamilyFinance.Application.Import;

/// <summary>
/// Reads the received amount of a currency exchange from the user's note, e.g. "При курс 5.178 =518".
/// An explicit "=amount" wins; otherwise "курс rate" is multiplied by the amount given.
/// </summary>
public static partial class ExchangeNoteParser
{
    public static bool TryParseReceivedAmount(string? note, decimal amountGiven, out decimal received)
    {
        received = 0m;
        if (string.IsNullOrWhiteSpace(note))
        {
            return false;
        }

        var explicitAmount = ExplicitAmount().Match(note);
        if (explicitAmount.Success && TryNumber(explicitAmount.Groups["value"].Value, out received))
        {
            return received > 0m;
        }

        var rate = Rate().Match(note);
        if (rate.Success && TryNumber(rate.Groups["value"].Value, out var parsedRate) && parsedRate > 0m)
        {
            received = decimal.Round(amountGiven * parsedRate, 2);
            return true;
        }

        return false;
    }

    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    [GeneratedRegex(@"=\s*(?<value>\d+(?:[.,]\d+)?)")]
    private static partial Regex ExplicitAmount();

    [GeneratedRegex(@"курс\s*(?<value>\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex Rate();
}
