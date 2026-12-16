using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Text;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>One product on the receipt as typed. The sum is quantity × price unless typed (a discount).</summary>
public sealed partial class ReceiptLineEditRow : ObservableObject
{
    public static IReadOnlyList<Choice<QuantityUnit>> UnitChoices { get; } =
    [
        new(QuantityUnit.Piece, "бр"),
        new(QuantityUnit.Kilogram, "кг"),
        new(QuantityUnit.Litre, "л"),
    ];

    private readonly IReadOnlyList<string> _products;

    [ObservableProperty]
    private string _product = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHint))]
    private string _quantity = "1";

    [ObservableProperty]
    private Choice<QuantityUnit> _unit = UnitChoices[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHint))]
    private string _unitPrice = string.Empty;

    /// <summary>The discount printed under the product (Lidl, Kaufland: "−0,50"), as a positive amount or with its minus.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHint))]
    private string _discount = string.Empty;

    [ObservableProperty]
    private string _lineTotal = string.Empty;

    /// <summary>The product's group; filled in as the product is typed, and can be changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGroupGuess))]
    private string _group = string.Empty;

    private GroupHints _hints = GroupHints.Empty;

    /// <summary>The last group filled in by the editor itself: replaced as the product changes, unlike a typed one.</summary>
    private string _filledGroup = string.Empty;
    private bool _filledIsGuess;

    /// <summary>The group is a guess from the name of a new product — shown so it is checked.</summary>
    public bool IsGroupGuess => _filledIsGuess && Group.Length > 0 && Group == _filledGroup;

    public IReadOnlyList<string> GroupNames => _hints.Groups;

    public void UseHints(GroupHints hints)
    {
        _hints = hints;
        OnPropertyChanged(nameof(GroupNames));
        if (Group.Length == 0)
        {
            FillGroup();
        }
    }

    partial void OnProductChanged(string value)
    {
        if (Group.Length == 0 || Group == _filledGroup)
        {
            FillGroup();
        }
    }

    private void FillGroup()
    {
        var (group, guessed) = _hints.For(Product);
        _filledGroup = group ?? string.Empty;
        _filledIsGuess = guessed;
        Group = _filledGroup;
        OnPropertyChanged(nameof(IsGroupGuess));
    }

    public ReceiptLineEditRow(IReadOnlyList<string> products, Action<ReceiptLineEditRow> remove)
    {
        _products = products;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public IRelayCommand RemoveCommand { get; }

    public Func<string?, CancellationToken, Task<IEnumerable<object>>> ProductPopulator =>
        (text, _) => Task.FromResult<IEnumerable<object>>(TextSuggestions.Match(_products, text));

    /// <summary>Quantity × price, shown in the sum field until another sum is typed.</summary>
    public string TotalHint => Computed is { } value ? Numbers.Text(value) : "сума";

    public bool IsBlank => string.IsNullOrWhiteSpace(Product) && string.IsNullOrWhiteSpace(UnitPrice) && string.IsNullOrWhiteSpace(LineTotal) && string.IsNullOrWhiteSpace(Discount);

    /// <summary>What the line adds to the receipt: the typed sum, or quantity × price less the discount.</summary>
    public decimal? TotalValue => Numbers.Parse(LineTotal) ?? Computed;

    /// <summary>Quantity × price, before any discount.</summary>
    private decimal? Gross =>
        Numbers.Parse(Quantity) is { } q && Numbers.Parse(UnitPrice) is { } p
            ? decimal.Round(q * p, 2, MidpointRounding.AwayFromZero)
            : null;

    /// <summary>The discount as a positive amount ("0,50" and "-0,50" are the same); null when none or not a number.</summary>
    private decimal? DiscountValue => Numbers.Parse(Discount) is { } d && d != 0m ? Math.Abs(d) : null;

    private decimal? Computed => Gross is { } gross ? gross - (DiscountValue ?? 0m) : null;

    public static ReceiptLineEditRow From(ReceiptLineInput line, IReadOnlyList<string> products, Action<ReceiptLineEditRow> remove)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new ReceiptLineEditRow(products, remove)
        {
            Product = line.Product,
            Quantity = Numbers.Text(line.Quantity, "0.###"),
            Unit = UnitChoices.First(u => u.Value == line.Unit),
            UnitPrice = Numbers.Text(line.UnitPrice),
            Group = line.Group ?? string.Empty,

            // A sum below quantity × price is shown as what it was: a discount.
            Discount = line.LineTotal is { } total && line.Quantity * line.UnitPrice is var gross && decimal.Round(gross, 2, MidpointRounding.AwayFromZero) - total is > 0m and var off
                ? Numbers.Text(off)
                : string.Empty,
            LineTotal = line.LineTotal is { } other && other > decimal.Round(line.Quantity * line.UnitPrice, 2, MidpointRounding.AwayFromZero) ? Numbers.Text(other) : string.Empty,
        };
    }

    public bool TryBuild(out ReceiptLineInput line, out string problem)
    {
        line = null!;
        var name = string.IsNullOrWhiteSpace(Product) ? "без име" : Product.Trim();
        if (Numbers.Parse(Quantity) is not { } quantity)
        {
            problem = $"Количеството на „{name}“ не е число.";
            return false;
        }

        if (Numbers.Parse(UnitPrice) is not { } price)
        {
            problem = $"Цената на „{name}“ не е число.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Discount) && Numbers.Parse(Discount) is null)
        {
            problem = $"Отстъпката на „{name}“ не е число.";
            return false;
        }

        if (DiscountValue is { } off && off > (Gross ?? 0m))
        {
            problem = $"Отстъпката на „{name}“ е по-голяма от цената му.";
            return false;
        }

        decimal? total = DiscountValue is not null ? Computed : null;
        if (!string.IsNullOrWhiteSpace(LineTotal))
        {
            if (Numbers.Parse(LineTotal) is not { } typed)
            {
                problem = $"Сумата на „{name}“ не е число.";
                return false;
            }

            total = typed == Gross ? null : typed;
        }

        line = new ReceiptLineInput(Product, quantity, Unit.Value, price, total, string.IsNullOrWhiteSpace(Group) ? null : Group.Trim());
        problem = string.Empty;
        return true;
    }
}
