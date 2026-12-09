using System.Globalization;
using System.Text;
using FamilyFinance.Domain.Reviews;

namespace FamilyFinance.Application.Reviews;

/// <summary>
/// The month's review as plain text to paste into an AI chat of one's choice (ROADMAP 7.13): numbers and notes only,
/// with category names but no accounts, shops or single payments; the app sends nothing anywhere.
/// </summary>
public static class ReviewText
{
    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");

    public static string For(MonthlyReviewView review, string currencySymbol)
    {
        ArgumentNullException.ThrowIfNull(review);
        var f = review.Facts;
        string Money(decimal amount) => amount.ToString("#,##0", Bulgarian) + " " + currencySymbol;
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Месечен преглед на семейния бюджет — {f.Month.ToString("MMMM yyyy", Bulgarian)}").AppendLine().AppendLine();
        text.Append(CultureInfo.InvariantCulture, $"Приходи: {Money(f.IncomeEur)}").AppendLine();
        text.Append(CultureInfo.InvariantCulture, $"Разходи: {Money(f.SpendingEur)}").AppendLine();
        if (f.LoanPaymentsEur != 0m)
        {
            text.Append(CultureInfo.InvariantCulture, $"Вноски по кредити: {Money(f.LoanPaymentsEur)}").AppendLine();
        }

        text.Append(CultureInfo.InvariantCulture, $"Остават: {Money(f.LeftOverEur)}");
        if (f.SavingsRatePercent is { } rate)
        {
            text.Append(CultureInfo.InvariantCulture, $" ({rate.ToString("0", Bulgarian)} % от дохода)");
        }

        text.AppendLine();
        if (f.PreviousSpendingEur is { } previous)
        {
            text.Append(CultureInfo.InvariantCulture, $"Разходи миналия месец: {Money(previous)}").AppendLine();
        }

        if (f.UsualSpendingEur is { } usual)
        {
            text.Append(CultureInfo.InvariantCulture, $"Обичайни разходи (средно за до {MonthFactsBuilder.UsualMonths} месеца): {Money(usual)}").AppendLine();
        }

        Changes(text, "Похарчено повече от миналия месец", f.SpentMore, Money);
        Changes(text, "Похарчено по-малко от миналия месец", f.SpentLess, Money);
        Note(text, "Какво се получи", review.WentWell);
        Note(text, "Какво да променя", review.ToChange);
        if (review.Principles.Count > 0)
        {
            text.AppendLine().AppendLine("Лични принципи:");
            foreach (var p in review.Principles)
            {
                var outcome = p.Outcome switch
                {
                    PrincipleOutcome.Kept => "спазен",
                    PrincipleOutcome.Broken => "нарушен",
                    _ => "не е отбелязан",
                };
                text.Append(CultureInfo.InvariantCulture, $"- {p.Text}: {outcome}").AppendLine();
            }
        }

        text.AppendLine().Append("Какво би ми препоръчал за следващия месец, по принципите от „Умни пари“ на Стойне Василев?");
        return text.ToString();
    }

    private static void Changes(StringBuilder text, string title, IReadOnlyList<CategoryChange> changes, Func<decimal, string> money)
    {
        if (changes.Count == 0)
        {
            return;
        }

        text.AppendLine().Append(title).AppendLine(":");
        foreach (var c in changes)
        {
            text.Append(CultureInfo.InvariantCulture, $"- {c.Category}: {money(c.ThisMonthEur)} (миналия месец {money(c.PreviousMonthEur)})").AppendLine();
        }
    }

    private static void Note(StringBuilder text, string title, string note)
    {
        if (note.Length > 0)
        {
            text.AppendLine().Append(title).AppendLine(":").AppendLine(note);
        }
    }
}
