using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>An expense near the receipt's date, ticked when it paid this receipt. One that pays another receipt says which.</summary>
public sealed partial class ReceiptPaymentRow(ReceiptPaymentChoice choice, bool isChosen) : ObservableObject
{
    [ObservableProperty]
    private bool _isChosen = isChosen;

    public Guid Id { get; } = choice.Id;

    public DateOnly Day { get; } = DateOnly.FromDateTime(choice.OccurredAt.DateTime);

    public decimal Value { get; } = choice.Amount;

    public string Currency { get; } = choice.Currency;

    public string When { get; } = choice.OccurredAt.ToString("ddd dd.MM, HH:mm", Formats.Bulgarian);

    public string Amount { get; } = Formats.Money(choice.Amount, choice.Currency);

    public string Detail { get; } = string.Join(" · ", new[] { choice.Account, choice.Category, choice.Note }.Where(x => !string.IsNullOrWhiteSpace(x)));

    /// <summary>True when ticking it takes it away from another receipt.</summary>
    public bool PaysAnother { get; } = choice.PaysAnother is not null;

    public string PaysAnotherText { get; } = choice.PaysAnother is { } other
        ? $"Вече плаща бележка {ReceiptLabelText.Of(other)}. Ако го отбележиш, ще мине към тази."
        : string.Empty;
}
