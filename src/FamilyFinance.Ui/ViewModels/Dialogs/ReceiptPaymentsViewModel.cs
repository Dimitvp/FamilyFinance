using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Application.Receipts;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// The expenses around a receipt's date, to tick the one (or the ones) that paid it. What is ticked stays ticked when
/// the date moves and other expenses are shown.
/// </summary>
public sealed class ReceiptPaymentsViewModel : ObservableObject
{
    /// <summary>How far from the receipt's date a payment may be and still be offered.</summary>
    public const int WindowDays = 3;

    private readonly HashSet<Guid> _chosen = [];
    private string _note = string.Empty;

    public ObservableCollection<ReceiptPaymentRow> Rows { get; } = [];

    public bool HasRows => Rows.Count > 0;

    public string Note
    {
        get => _note;
        private set => SetProperty(ref _note, value);
    }

    /// <summary>The payments ticked now.</summary>
    public IReadOnlyList<Guid> ChosenIds => [.. Rows.Where(p => p.IsChosen).Select(p => p.Id)];

    /// <summary>The payments a saved receipt was paid with, ticked when they are shown.</summary>
    public void Remember(IEnumerable<Guid> ids)
    {
        _chosen.Clear();
        _chosen.UnionWith(ids);
    }

    /// <summary>Shows these expenses, the linked and ticked ones first; what was ticked before stays ticked.</summary>
    public void Show(IReadOnlyList<ReceiptPaymentChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        foreach (var p in Rows)
        {
            if (p.IsChosen)
            {
                _chosen.Add(p.Id);
            }
            else
            {
                _chosen.Remove(p.Id);
            }
        }

        Rows.Clear();
        foreach (var c in choices.Where(IsChosen).Concat(choices.Where(c => !IsChosen(c))))
        {
            Rows.Add(new ReceiptPaymentRow(c, IsChosen(c)));
        }

        Note = Rows.Count == 0
            ? $"Няма разходи в ±{WindowDays} дни около датата. Бележката ще се запише без плащане."
            : "Отбележи плащането (или плащанията, ако е платено от няколко сметки). Бележката ще е на неговия собственик.";
        OnPropertyChanged(nameof(HasRows));
    }

    /// <summary>
    /// Ticks the payment when nothing is ticked and exactly one free expense that day has the receipt's total in its currency. One that
    /// pays another receipt is never taken from it without the user ticking it.
    /// </summary>
    public void ChooseTheOnlyPaymentOf(decimal total, string currency, DateOnly? day)
    {
        if (Rows.Any(p => p.IsChosen) || day is null)
        {
            return;
        }

        var matches = Rows.Where(p => p.Day == day && p.Value == total && p.Currency == currency && !p.PaysAnother).ToList();
        if (matches.Count == 1)
        {
            matches[0].IsChosen = true;
        }
    }

    private bool IsChosen(ReceiptPaymentChoice choice) => choice.IsLinked || _chosen.Contains(choice.Id);
}
