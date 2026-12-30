using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// Категории → „Групи продукти“: the groups the products from the receipts are in, which budget category each counts
/// in (variant „В“ - the reports count a payment by what it bought), and moving products between groups by hand.
/// </summary>
public sealed partial class ProductGroupsViewModel(
    IScopeRunner scopes, IScoped<IReceiptQueries> receipts, IDialogHost dialogs, Func<ReceiptDetailViewModel> newReceipt) : ObservableObject
{
    [ObservableProperty]
    private ProductGroupRow? _selected;

    [ObservableProperty]
    private string _newGroupName = string.Empty;

    [ObservableProperty]
    private string _renameTo = string.Empty;

    [ObservableProperty]
    private string? _message;

    /// <summary>On a phone the group list folds away once a group is picked, so its products are not a long scroll down.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupsToggleText))]
    private bool _groupsCollapsed;

    private IReadOnlyList<ProductGroupInfo> _shown = [];
    private List<GroupedProductRow> _all = [];
    private List<GroupedProductRow> _matching = [];

    [ObservableProperty]
    private string _search = string.Empty;
    private GroupedProductRow? _editing;

    public ObservableCollection<ProductGroupRow> Groups { get; } = [];

    /// <summary>The same groups as they are drawn: „друго“, then a section for each letter.</summary>
    public ObservableCollection<ProductGroupSection> Sections { get; } = [];

    public ObservableCollection<GroupedProductRow> Products { get; } = [];

    /// <summary>The budget categories a group may count in; the first is „the payment's own“.</summary>
    public ObservableCollection<BudgetChoice> BudgetChoices { get; } = [];

    /// <summary>Group names for the product rows' group box.</summary>
    public ObservableCollection<string> GroupNames { get; } = [];

    public bool HasSelection => Selected is not null;

    /// <summary>„друго“ is where the ungrouped products wait; it is not renamed.</summary>
    public bool CanRename => Selected is { IsOther: false };

    public bool HasChanges => _all.Any(p => p.IsChanged);

    /// <summary>How many more products match than are drawn (the list is drawn a page at a time).</summary>
    public int More => _matching.Count - Products.Count;

    public bool HasMore => More > 0;

    public string MoreText => $"Покажи още ({More})";

    /// <summary>Products are drawn this many at a time: hundreds of rows made the page slow to open.</summary>
    public const int PageSize = 40;

    public string GroupsToggleText => GroupsCollapsed ? $"Покажи групите ({Groups.Count})" : "Скрий групите";

    public string ProductsTitle => Selected is null ? "Избери група" : $"Продукти в „{Selected.Name}“";

    public Task LoadAsync() => LoadAsync(Selected?.Name);

    /// <summary>Loads the groups and selects the one named <paramref name="select"/>, or the first when there is none.</summary>
    private async Task LoadAsync(string? select)
    {
        var (groups, categories) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<ProductGroupService>().GroupsAsync(CancellationToken.None),
            await sp.GetRequiredService<ILookupQueries>().CategoriesAsync(CancellationToken.None)));

        if (BudgetChoices.Count == 0 || BudgetChoices.Count != categories.Count(c => c.Kind == CategoryKind.Expense) + 1)
        {
            BudgetChoices.Clear();
            BudgetChoices.Add(BudgetChoice.Own);
            foreach (var c in Expense(categories))
            {
                BudgetChoices.Add(c);
            }
        }

        // Coming back to the page usually finds the same groups: keep what is drawn (the product list is long).
        if (groups.SequenceEqual(_shown))
        {
            return;
        }

        _shown = groups;
        Groups.Clear();
        GroupNames.Clear();
        foreach (var group in groups)
        {
            Groups.Add(new ProductGroupRow(group, BudgetChoices, Select, SetBudgetAsync));
            GroupNames.Add(group.Name);
        }

        ShowSections();
        Selected = Groups.FirstOrDefault(g => string.Equals(g.Name, select, StringComparison.OrdinalIgnoreCase)) ?? Groups.FirstOrDefault();
        OnPropertyChanged(nameof(GroupsToggleText));
    }

    /// <summary>Puts the groups under their letters; a letter that was open stays open.</summary>
    private void ShowSections()
    {
        var open = Sections.Where(s => s.IsOpen).Select(s => s.Letter).OfType<string>().ToHashSet();
        Sections.Clear();
        foreach (var section in ProductGroupSection.ByLetter(Groups, open))
        {
            Sections.Add(section);
        }
    }

    /// <summary>A selected group is never hidden under a closed letter, for example right after it is made.</summary>
    private void OpenSectionOf(ProductGroupRow group)
    {
        if (Sections.FirstOrDefault(s => s.Groups.Contains(group)) is { } section)
        {
            section.IsOpen = true;
        }
    }

    /// <summary>Top-level expense categories, then their subcategories as „Храна › Алкохол“.</summary>
    private static IEnumerable<BudgetChoice> Expense(IReadOnlyList<CategoryOption> categories)
    {
        var expense = categories.Where(c => c.Kind == CategoryKind.Expense).ToList();
        foreach (var top in expense.Where(c => c.ParentId is null).OrderBy(c => c.Name, StringComparer.CurrentCulture))
        {
            yield return new BudgetChoice(top.Id, top.Name);
            foreach (var sub in expense.Where(c => c.ParentId == top.Id).OrderBy(c => c.Name, StringComparer.CurrentCulture))
            {
                yield return new BudgetChoice(sub.Id, $"{top.Name} › {sub.Name}");
            }
        }
    }

    partial void OnSelectedChanged(ProductGroupRow? value)
    {
        foreach (var g in Groups)
        {
            g.IsSelected = ReferenceEquals(g, value);
        }

        if (value is not null)
        {
            OpenSectionOf(value);
        }

        RenameTo = value?.Name ?? string.Empty;
        Message = null;
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanRename));
        OnPropertyChanged(nameof(ProductsTitle));
        _ = LoadProductsAsync();
    }

    private void Select(ProductGroupRow row)
    {
        Selected = row;
        GroupsCollapsed = true;
    }

    [RelayCommand]
    private void ToggleGroups() => GroupsCollapsed = !GroupsCollapsed;

    /// <summary>
    /// Opens or closes a product's purchases: when and where it was bought, so a vague name such as „Аксесоари“
    /// can be traced back to its receipt. Loaded on the first open only.
    /// </summary>
    [RelayCommand]
    private async Task TogglePurchasesAsync(GroupedProductRow? row)
    {
        if (row is null)
        {
            return;
        }

        row.ArePurchasesOpen = !row.ArePurchasesOpen;
        if (!row.ArePurchasesOpen || row.Purchases.Count > 0)
        {
            return;
        }

        var history = await receipts.RunAsync(q => q.ProductHistoryAsync(row.Id, OwnerFilter.Everyone, CancellationToken.None));
        row.ShowPurchases(history?.Points ?? []);
    }

    /// <summary>Opens the receipt a purchase came from, with its line marked, where its photo can be seen.</summary>
    [RelayCommand]
    private async Task OpenPurchaseAsync(GroupedProductPurchase? purchase)
    {
        if (purchase is null)
        {
            return;
        }

        var receipt = newReceipt();
        await receipt.InitializeAsync(purchase.ReceiptId, purchase.LineId);
        dialogs.Show(receipt);
    }

    private async Task LoadProductsAsync()
    {
        var group = Selected?.Name;
        _editing = null;
        _all = [];
        Show();
        if (group is null)
        {
            return;
        }

        var products = await scopes.RunAsync(sp => sp.GetRequiredService<ProductGroupService>().ProductsAsync(group, CancellationToken.None));
        if (Selected?.Name != group)
        {
            return;
        }

        _all = [.. products.Select(product =>
        {
            var row = new GroupedProductRow(product, GroupNames, Edit);
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GroupedProductRow.Group))
                {
                    OnPropertyChanged(nameof(HasChanges));
                }
            };
            return row;
        })];
        Show();
    }

    partial void OnSearchChanged(string value) => Show();

    /// <summary>Draws the first page of the products that match the search.</summary>
    private void Show()
    {
        var search = Search.Trim();
        _matching = search.Length == 0
            ? _all
            : [.. _all.Where(p => p.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) || p.Group.Contains(search, StringComparison.CurrentCultureIgnoreCase))];
        Products.Clear();
        foreach (var row in _matching.Take(PageSize))
        {
            Products.Add(row);
        }

        OnMoreChanged();
    }

    [RelayCommand]
    private void ShowMore()
    {
        foreach (var row in _matching.Skip(Products.Count).Take(PageSize))
        {
            Products.Add(row);
        }

        OnMoreChanged();
    }

    private void OnMoreChanged()
    {
        OnPropertyChanged(nameof(More));
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreText));
        OnPropertyChanged(nameof(HasChanges));
    }

    /// <summary>One product's group box at a time: a box per row would make the long list slow to draw.</summary>
    private void Edit(GroupedProductRow row)
    {
        if (_editing is not null && !ReferenceEquals(_editing, row))
        {
            _editing.IsEditing = false;
        }

        _editing = row;
        row.IsEditing = true;
    }

    private async Task SetBudgetAsync(ProductGroupRow row, Guid? categoryId)
    {
        _shown = [.. _shown.Select(g => g.Name == row.Name ? g with { BudgetCategoryId = categoryId } : g)];
        await ChangeAsync(s => s.SetBudgetAsync(row.Name, categoryId, CancellationToken.None));
        Message = categoryId is null
            ? $"„{row.Name}“ остава в категорията на плащането."
            : $"„{row.Name}“ се брои в „{BudgetChoices.FirstOrDefault(c => c.Id == categoryId)?.Name}“ в отчетите.";
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        var name = NewGroupName.Trim();
        if (name.Length == 0)
        {
            return;
        }

        await ChangeAsync(s => s.CreateAsync(name, CancellationToken.None));
        _shown = [];
        NewGroupName = string.Empty;
        await LoadAsync(name);
    }

    /// <summary>Renames the selected group - to the name of another one, it merges into it.</summary>
    [RelayCommand]
    private async Task RenameAsync()
    {
        var from = Selected?.Name;
        var to = RenameTo.Trim();
        if (from is null || to.Length == 0 || to == from)
        {
            return;
        }

        var merges = Groups.Any(g => !ReferenceEquals(g, Selected) && string.Equals(g.Name, to, StringComparison.OrdinalIgnoreCase));
        await ChangeAsync(s => s.RenameAsync(from, to, CancellationToken.None));
        _shown = [];
        await LoadAsync(to);
        Message = merges ? $"„{from}“ е слята с „{to}“." : $"„{from}“ е преименувана на „{to}“.";
    }

    /// <summary>Takes the suggestions: every product with a suggestion gets it (still to be saved).</summary>
    [RelayCommand]
    private void TakeSuggestions()
    {
        foreach (var p in _all.Where(p => p.Suggestion is not null))
        {
            p.Group = p.Suggestion!;
        }
    }

    /// <summary>Saves the products moved to other groups - nothing moves before this.</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        var moves = _all.Where(p => p.IsChanged).ToDictionary(p => p.Id, p => p.Group.Trim());
        if (moves.Count == 0)
        {
            return;
        }

        await ChangeAsync(s => s.MoveAsync(moves, CancellationToken.None));
        _shown = [];
        await LoadAsync();
        Message = moves.Count == 1 ? "1 продукт е преместен." : $"{moves.Count} продукта са преместени.";
    }

    [RelayCommand]
    private Task UndoAsync() => LoadProductsAsync();

    private Task<bool> ChangeAsync(Func<ProductGroupService, Task> change) =>
        scopes.RunAsync(async sp =>
        {
            await change(sp.GetRequiredService<ProductGroupService>());
            return true;
        });
}

/// <summary>A budget category a group can count in; <see cref="Own"/> keeps the payment's own.</summary>
public sealed record BudgetChoice(Guid? Id, string Name)
{
    public static BudgetChoice Own { get; } = new(null, "- категорията на плащането -");

    public override string ToString() => Name;
}

public sealed partial class ProductGroupRow : ObservableObject
{
    private readonly Func<ProductGroupRow, Guid?, Task> _setBudget;
    private BudgetChoice _budget;

    [ObservableProperty]
    private bool _isSelected;

    public ProductGroupRow(ProductGroupInfo group, IReadOnlyList<BudgetChoice> choices, Action<ProductGroupRow> select, Func<ProductGroupRow, Guid?, Task> setBudget)
    {
        Name = group.Name;
        IsOther = group.IsOther;
        Count = group.Products switch
        {
            0 => "няма продукти",
            1 => "1 продукт",
            _ => $"{group.Products} продукта",
        };
        Choices = choices;
        _budget = choices.FirstOrDefault(c => c.Id == group.BudgetCategoryId) ?? BudgetChoice.Own;
        _setBudget = setBudget;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public string Name { get; }

    /// <summary>„друго“: where the products nobody grouped yet are; it never counts in another category.</summary>
    public bool IsOther { get; }

    public bool CanCount => !IsOther;

    public string Count { get; }

    public IReadOnlyList<BudgetChoice> Choices { get; }

    /// <summary>„Брои се като“ - saved as soon as it is chosen.</summary>
    public BudgetChoice Budget
    {
        get => _budget;
        set
        {
            if (value is null || value == _budget)
            {
                return;
            }

            _budget = value;
            OnPropertyChanged();
            _ = _setBudget(this, value.Id);
        }
    }

    public IRelayCommand SelectCommand { get; }
}

public sealed partial class GroupedProductRow : ObservableObject
{
    private readonly string _original;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged), nameof(IsSuggested))]
    private string _group;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editor))]
    private bool _isEditing;

    public GroupedProductRow(GroupedProduct product, IReadOnlyList<string> groupNames, Action<GroupedProductRow> edit)
    {
        GroupNames = groupNames;
        EditCommand = new RelayCommand(() => edit(this));
        Id = product.Id;
        Name = product.Name;
        _original = product.Group;
        _group = product.Group;
        Suggestion = product.Suggestion;
        Info = string.Create(CultureInfo.GetCultureInfo("bg-BG"), $"{product.Purchases} {(product.Purchases == 1 ? "покупка" : "покупки")} · {product.Spent:N2} €");
    }

    public Guid Id { get; }

    public IReadOnlyList<string> GroupNames { get; }

    /// <summary>The row itself while its group is being edited (the box is drawn only then), otherwise null.</summary>
    public GroupedProductRow? Editor => IsEditing ? this : null;

    public IRelayCommand EditCommand { get; }

    public string Name { get; }

    public string Info { get; }

    /// <summary>A group guessed from the name; null when it is not safe to guess.</summary>
    public string? Suggestion { get; }

    public bool HasSuggestion => Suggestion is not null;

    public string SuggestionText => $"предложение: {Suggestion}";

    public bool IsSuggested => Suggestion is not null && string.Equals(Group, Suggestion, StringComparison.OrdinalIgnoreCase) && IsChanged;

    public bool IsChanged => Group.Trim().Length > 0 && !string.Equals(Group.Trim(), _original.Trim(), StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void UseSuggestion() => Group = Suggestion ?? Group;

    /// <summary>Whether the product's purchases are shown under it.</summary>
    [ObservableProperty]
    private bool _arePurchasesOpen;

    /// <summary>Every purchase of the product, newest first; empty until first opened.</summary>
    public ObservableCollection<GroupedProductPurchase> Purchases { get; } = [];

    public void ShowPurchases(IEnumerable<PricePoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        Purchases.Clear();
        foreach (var point in points.OrderByDescending(p => p.Date))
        {
            Purchases.Add(new GroupedProductPurchase(point, Name));
        }
    }
}

/// <summary>One purchase of a product, as a line that opens its receipt: date, shop, amount and the name as printed.</summary>
public sealed class GroupedProductPurchase(PricePoint point, string productName)
{
    public string Date { get; } = point.Date.ToString("dd.MM.yyyy", Formats.Bulgarian);

    public string Merchant { get; } = point.Merchant;

    public string WhenAndWhere => $"{Date} · {Merchant}";

    public string Paid { get; } = Formats.Money(point.Total);

    /// <summary>The name printed on the receipt, when it says more than the product's own name; otherwise null.</summary>
    public string? PrintedName { get; } = string.Equals(point.RawName.Trim(), productName.Trim(), StringComparison.OrdinalIgnoreCase)
        ? null
        : $"на бележката: „{point.RawName.Trim()}“";

    public bool HasPrintedName => PrintedName is not null;

    public Guid ReceiptId { get; } = point.ReceiptId;

    public Guid LineId { get; } = point.LineId;
}
