using System.Globalization;
using System.Text;
using FamilyFinance.Application.Sync;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>The result of a sync check in words, short enough for a screenshot from the phone.</summary>
public static class SyncCheckupText
{
    /// <summary>Waiting records listed one by one; the rest only counted.</summary>
    public const int Listed = 10;

    public static string Format(SyncCheckupResult result, DateTime checkedAt)
    {
        ArgumentNullException.ThrowIfNull(result);
        var text = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Проверено в {checkedAt:HH:mm}.")
            .AppendLine(CultureInfo.InvariantCulture, $"Записи с неизпратени промени: {result.Unsent}.")
            .AppendLine(result.Resent == 0
                ? "Записи, които никога не са пращани: няма."
                : $"Записи, които никога не са пращани: {result.Resent}. Пращат се сега.")
            .Append(CultureInfo.InvariantCulture, $"Получени записи, които чакат: {(result.Waiting.Count == 0 ? "няма" : result.Waiting.Count.ToString(CultureInfo.InvariantCulture))}.");
        foreach (var waiting in result.Waiting.Take(Listed))
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"• {waiting.Table}: {waiting.Row}. {waiting.Reason}.");
        }

        if (result.Waiting.Count > Listed)
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"…и още {result.Waiting.Count - Listed}.");
        }

        return text.ToString();
    }
}
