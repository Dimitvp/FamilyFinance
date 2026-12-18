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
            $"Плащане от {p.PaidAt.ToString("dd.MM.yyyy HH:mm", Formats.Bulgarian)}, а бележката е от {p.IssuedAt.ToString("dd.MM.yyyy HH:mm", Formats.Bulgarian)}",
        PaymentAtAnotherTime p =>
            $"Плащане в {p.PaidAt.ToString("HH:mm", Formats.Bulgarian)}, а бележката е от {p.IssuedAt.ToString("HH:mm", Formats.Bulgarian)}",
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Unknown receipt link problem."),
    };
}
