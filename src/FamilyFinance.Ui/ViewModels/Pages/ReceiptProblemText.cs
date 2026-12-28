using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>Says in plain words why a receipt's payments look like they belong to another receipt.</summary>
public static class ReceiptProblemText
{
    public static string Describe(IEnumerable<ReceiptLinkProblem> problems) => string.Join(". ", problems.Select(Describe));

    public static string Describe(ReceiptLinkProblem problem) => problem switch
    {
        PaymentsDoNotAddUp p when p.Payments == 1 =>
            $"Плащането е {Formats.Money(p.Paid, p.Currency)}, а бележката е {Formats.Money(p.Total, p.Currency)}",
        PaymentsDoNotAddUp p =>
            $"{p.Payments} плащания за общо {Formats.Money(p.Paid, p.Currency)}, а бележката е {Formats.Money(p.Total, p.Currency)}",
        PaymentOnAnotherDay p =>
            $"Плащане от {p.PaidAt.ToString("dd.MM.yyyy", Formats.Bulgarian)}, а бележката е от {p.IssuedAt.ToString("dd.MM.yyyy", Formats.Bulgarian)}",
        BetterPaymentExists p =>
            $"Вероятно закачена за грешно плащане: {Payment(p.Linked)}. Без бележка е {Payment(p.Better)}",
        PaymentsSwapped p =>
            $"Вероятно разменена с бележка „{p.Theirs.ReceiptStore}“ от {p.Theirs.ReceiptIssuedAt.ToString("dd.MM", Formats.Bulgarian)}: "
            + $"тази е на {Payment(p.Mine)}, онази на {Payment(p.Theirs.Payment)}",
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Unknown receipt link problem."),
    };

    /// <summary>"01.08 Revolut 3,30 € „бира“": enough to find the payment among the transactions.</summary>
    public static string Payment(LinkedPayment p) =>
        $"{p.PaidAt.ToString("dd.MM", Formats.Bulgarian)} {p.Account} {Formats.Money(p.Amount ?? 0m)}"
        + (string.IsNullOrWhiteSpace(p.Note) ? string.Empty : $" „{p.Note}“");
}
