using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// Edits a product made from receipts: its real name (brand the receipt didn't print), category and package size,
/// and which purchases are really something else. A name another product has merges the two.
/// </summary>
public sealed partial class ProductEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private Guid _id;
    private string _originalName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MergeNote))]
    private string _name = string.Empty;

    [ObservableProperty] private string _category = string.Empty;
    [ObservableProperty] private string _amount = "1";
    [ObservableProperty] private SizeUnitOption _unit = SizeUnitOption.All[0];
    [ObservableProperty] private BudgetCategoryChoice? _budgetCategory;
    private Guid? _originalBudgetCategory;

    public override string Title => "Продукт";

    public override double Width => 860;

    public IReadOnlyList<SizeUnitOption> Units { get; } = SizeUnitOption.All;

    public ObservableCollection<string> Categories { get; } = [];

    /// <summary>Where the product counts when a payment is split by its receipt; the first is "as its group".</summary>
    public ObservableCollection<BudgetCategoryChoice> BudgetCategories { get; } = [];

    public ObservableCollection<ProductPurchaseRow> Purchases { get; } = [];

    /// <summary>Products that exist, to warn that saving under one of these names merges.</summary>
    private HashSet<string> _otherNames = new(StringComparer.OrdinalIgnoreCase);

    public string MergeNote => !string.Equals(Name.Trim(), _originalName, StringComparison.OrdinalIgnoreCase) && _otherNames.Contains(Name.Trim())
        ? "Има продукт с това име — при запис двата ще станат един (покупките, имената от бележките и връзките с магазините се събират)."
        : string.Empty;

    /// <summary>Raised after saving with the product's id afterwards (null when nothing was left of it).</summary>
    public event EventHandler<Guid?>? Saved;

    public async Task InitializeAsync(Guid productId)
    {
        _id = productId;
        var (details, names, budget) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<ProductService>().GetAsync(productId, CancellationToken.None),
            (await sp.GetRequiredService<IReceiptQueries>().ProductsAsync(Application.Queries.OwnerFilter.Everyone, CancellationToken.None)).Select(p => p.Name).ToList(),
            await sp.GetRequiredService<Application.Queries.ILookupQueries>().CategoriesAsync(CancellationToken.None)));
        BudgetCategories.Clear();
        foreach (var choice in BudgetCategoryChoice.From(budget, "както групата му"))
        {
            BudgetCategories.Add(choice);
        }

        _originalBudgetCategory = details.BudgetCategoryId;
        BudgetCategory = BudgetCategories.FirstOrDefault(c => c.Id == details.BudgetCategoryId) ?? BudgetCategories[0];
        _originalName = details.Name;
        _otherNames = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        Name = details.Name;
        Category = details.Category;
        (Amount, Unit) = SizeUnitOption.From(details.Size);
        Categories.Clear();
        foreach (var c in details.Categories)
        {
            Categories.Add(c);
        }

        Purchases.Clear();
        foreach (var p in details.Purchases)
        {
            Purchases.Add(new ProductPurchaseRow(p, details.Name));
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (Numbers.Parse(Amount) is not { } amount || amount <= 0m)
        {
            Error = "Разфасовката трябва да е положително число, напр. 0,5 или 240.";
            return;
        }

        var change = new ProductChange(Name, Category, Unit.ToSize(amount));
        var moved = Purchases.Where(p => p.IsChanged).ToDictionary(p => p.LineId, p => p.ProductName);
        try
        {
            var id = await scopes.RunAsync(async sp =>
            {
                var after = await sp.GetRequiredService<ProductService>().SaveAsync(_id, change, moved, CancellationToken.None);
                if (after is { } kept && BudgetCategory?.Id != _originalBudgetCategory)
                {
                    await sp.GetRequiredService<ProductBudgetService>().SetProductAsync(kept, BudgetCategory?.Id, CancellationToken.None);
                }

                return after;
            });
            Host?.Close();
            Saved?.Invoke(this, id);
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException or ArgumentException)
        {
            Error = ex.Message;
        }
    }
}

/// <summary>How the package size is typed: 240 г, 0,5 л, 10 бр.</summary>
public sealed record SizeUnitOption(string Name, QuantityUnit Unit, decimal Factor)
{
    public static IReadOnlyList<SizeUnitOption> All { get; } =
    [
        new("бр.", QuantityUnit.Piece, 1m),
        new("г", QuantityUnit.Kilogram, 0.001m),
        new("кг", QuantityUnit.Kilogram, 1m),
        new("мл", QuantityUnit.Litre, 0.001m),
        new("л", QuantityUnit.Litre, 1m),
    ];

    public ProductSize ToSize(decimal amount) => new(Unit, amount * Factor);

    /// <summary>0.24 kg is shown as 240 г, 0.5 l as 500 мл, 1.5 l as 1,5 л.</summary>
    public static (string Amount, SizeUnitOption Unit) From(ProductSize size)
    {
        var small = size.Unit != QuantityUnit.Piece && size.Amount < 1m;
        var unit = All.First(o => o.Unit == size.Unit && (o.Factor < 1m) == small);
        return ((size.Amount / unit.Factor).ToString("0.###", Formats.Bulgarian), unit);
    }

    public override string ToString() => Name;
}

/// <summary>One purchase counted as the product; a name typed here moves just this purchase to that product.</summary>
public sealed partial class ProductPurchaseRow : ObservableObject
{
    private readonly string _current;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    private string _productName = string.Empty;

    public ProductPurchaseRow(PricePoint p, string productName)
    {
        ArgumentNullException.ThrowIfNull(p);
        LineId = p.LineId;
        Date = p.Date.ToString("dd.MM.yyyy", Formats.Bulgarian);
        Merchant = p.Merchant;
        RawName = p.RawName;
        Paid = $"{p.Quantity.ToString("0.###", Formats.Bulgarian)} × · {Formats.Money(p.Total)}";
        _current = productName;
    }

    public Guid LineId { get; }

    public string Date { get; }

    public string Merchant { get; }

    /// <summary>The name as printed on the receipt.</summary>
    public string RawName { get; }

    public string Paid { get; }

    public bool IsChanged => ProductName.Trim().Length > 0 && !string.Equals(ProductName.Trim(), _current, StringComparison.OrdinalIgnoreCase);
}
