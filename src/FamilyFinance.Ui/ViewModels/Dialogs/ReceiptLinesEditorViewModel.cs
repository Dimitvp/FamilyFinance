using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// The products of a receipt and its printed total: lines are added, removed and replaced (after reading a photo), and
/// the sum of the lines is checked against the total typed from the receipt.
/// </summary>
public sealed partial class ReceiptLinesEditorViewModel : ObservableObject
{
    private IReadOnlyList<string> _products = [];
    private GroupHints _groupHints = GroupHints.Empty;

    /// <summary>The total printed on the receipt; empty when it is the sum of the lines.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHint))]
    private string _total = string.Empty;

    /// <summary>The currency printed on the receipt; every amount in the form is in it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsForeign))]
    private string _currency = Formats.BaseCurrency;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _totalDiffers;

    public ObservableCollection<ReceiptLineEditRow> Rows { get; } = [];

    /// <summary>The currencies to choose from.</summary>
    public ObservableCollection<string> Currencies { get; } = [Formats.BaseCurrency];

    /// <summary>True for a receipt from abroad, whose prices are not compared with the ones at home.</summary>
    public bool IsForeign => Currency != Formats.BaseCurrency;

    /// <summary>The sum of the lines, shown in "Обща сума" until a different printed total is typed.</summary>
    public string TotalHint => Numbers.Text(LinesTotal);

    /// <summary>What the lines add up to.</summary>
    public decimal LinesTotal => Rows.Sum(l => l.TotalValue ?? 0m);

    /// <summary>The products known from earlier receipts (for the drop-down) and their groups.</summary>
    public void Use(IReadOnlyList<string> products, GroupHints groupHints)
    {
        ArgumentNullException.ThrowIfNull(products);
        ArgumentNullException.ThrowIfNull(groupHints);
        _products = products;
        _groupHints = groupHints;
    }

    /// <summary>Offers these currencies too, after the ones already offered.</summary>
    public void Offer(IEnumerable<string> currencies)
    {
        ArgumentNullException.ThrowIfNull(currencies);
        foreach (var code in currencies.Where(c => !Currencies.Contains(c)))
        {
            Currencies.Add(code);
        }
    }

    /// <summary>Chooses the receipt's currency, offering it when it is not among the usual ones.</summary>
    public void Choose(string currency)
    {
        Offer([currency]);
        Currency = currency;
    }

    [RelayCommand]
    public void Add() => AddRow(new ReceiptLineEditRow(_products, Remove));

    /// <summary>Puts these lines in place of all the lines there are.</summary>
    public void Replace(IEnumerable<ReceiptLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var row in Rows.ToList())
        {
            Remove(row);
        }

        foreach (var line in lines)
        {
            AddRow(ReceiptLineEditRow.From(line, _products, Remove));
        }
    }

    /// <summary>The lines that are filled in, and the printed total when one is typed; or what is wrong with them.</summary>
    public bool TryBuild(out IReadOnlyList<ReceiptLineInput> lines, out decimal? total, out string problem)
    {
        lines = [];
        total = null;
        var built = new List<ReceiptLineInput>();
        foreach (var row in Rows.Where(l => !l.IsBlank))
        {
            if (!row.TryBuild(out var line, out problem))
            {
                return false;
            }

            built.Add(line);
        }

        if (!string.IsNullOrWhiteSpace(Total))
        {
            if (Numbers.Parse(Total) is not { } typed)
            {
                problem = "Общата сума не е число.";
                return false;
            }

            total = typed;
        }

        lines = built;
        problem = string.Empty;
        return true;
    }

    partial void OnTotalChanged(string value) => Recalculate();

    partial void OnCurrencyChanged(string value) => Recalculate();

    private void AddRow(ReceiptLineEditRow row)
    {
        row.UseHints(_groupHints);
        row.PropertyChanged += OnLineChanged;
        Rows.Add(row);
        Recalculate();
    }

    private void Remove(ReceiptLineEditRow row)
    {
        row.PropertyChanged -= OnLineChanged;
        Rows.Remove(row);
        Recalculate();
    }

    private void OnLineChanged(object? sender, PropertyChangedEventArgs e) => Recalculate();

    private void Recalculate()
    {
        var filled = Rows.Count(l => !l.IsBlank);
        Summary = filled == 0 ? "Още няма продукти." : $"{filled} продукта · сбор {Formats.Money(LinesTotal, Currency)}";
        TotalDiffers = Numbers.Parse(Total) is { } printed && filled > 0 && printed != LinesTotal;
        OnPropertyChanged(nameof(TotalHint));
    }
}
