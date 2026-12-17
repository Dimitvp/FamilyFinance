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

        AppendRest(text, result.Waiting.Count);

        text.AppendLine().Append(CultureInfo.InvariantCulture, $"Записи, които липсваха тук без следа: {(result.Restored.Count == 0 ? "няма" : $"{result.Restored.Count}. Връщат се сега")}.");
        foreach (var restored in result.Restored.Take(Listed))
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"• {restored.Table}: {restored.Row}.");
        }

        AppendRest(text, result.Restored.Count);

        text.AppendLine().Append(CultureInfo.InvariantCulture, $"Записи, които липсват тук и не могат да се върнат: {Count(result.KeptAway.Count)}.");
        foreach (var kept in result.KeptAway.Take(Listed))
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"• {kept.Table}: {kept.Row}. {kept.Reason}.");
        }

        AppendRest(text, result.KeptAway.Count);

        text.AppendLine().Append(CultureInfo.InvariantCulture, $"Изтрити на това устройство за последните {SyncCheckupResult.DeletedLookBack.Days} дни: {(result.DeletedHere.Count == 0 ? "няма" : result.DeletedHere.Count.ToString(CultureInfo.InvariantCulture))}.");
        foreach (var deleted in result.DeletedHere.Take(Listed))
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"• {deleted.DeletedAt.ToLocalTime():dd.MM HH:mm} {deleted.Table}: {deleted.Row}.");
        }

        AppendRest(text, result.DeletedHere.Count);

        text.AppendLine().Append(CultureInfo.InvariantCulture, $"Плащания, изтрити на други устройства за последните {SyncCheckupResult.DeletedLookBack.Days} дни: {Count(result.PaymentsDeletedElsewhere.Count)}.");
        foreach (var deleted in result.PaymentsDeletedElsewhere.Take(Listed))
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"• {deleted.DeletedAt.ToLocalTime():dd.MM HH:mm} {deleted.Row}.");
        }

        AppendRest(text, result.PaymentsDeletedElsewhere.Count);
        return text.ToString();
    }

    private static string Count(int count) => count == 0 ? "няма" : count.ToString(CultureInfo.InvariantCulture);

    private static void AppendRest(StringBuilder text, int count)
    {
        if (count > Listed)
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"…и още {count - Listed}.");
        }
    }
}
