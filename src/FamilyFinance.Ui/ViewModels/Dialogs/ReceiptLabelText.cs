using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>How a receipt is named next to an expense: „Store“ от 19.11, 11:32, 21,35 €.</summary>
public static class ReceiptLabelText
{
    public static string Of(ReceiptLabel receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return $"„{receipt.Store}“ от {receipt.IssuedAt.ToString("dd.MM.yyyy, HH:mm", Formats.Bulgarian)}, {Formats.Money(receipt.Total, receipt.Currency)}";
    }
}
