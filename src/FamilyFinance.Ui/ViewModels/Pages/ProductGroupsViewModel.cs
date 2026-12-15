using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// Категории → „Групи продукти“: the groups the products from the receipts are in, which budget category each counts
/// in (variant „В“ — the reports count a payment by what it bought), and moving products between groups by hand.
/// </summary>
public sealed partial class ProductGroupsViewModel(IScopeRunner scopes) : ObservableObject
{
    [ObservableProperty]
    private ProductGroupRow? _selected;

    [ObservableProperty]
    private string _newGroupName = string.Empty;

    [ObservableProperty]
    private string _renameTo = string.Empty;

    [ObservableProperty]
    private string? _message;

    public ObservableCollection<ProductGroupRow> Groups { get; } = [];

    public ObservableCollection<GroupedProductRow> Products { get; } = [];

    /// <summary>The budget categories a group may count in; the first is „the payment's own“.</summary>
    public ObservableCollection<BudgetChoice> BudgetChoices { get; } = [];

    /// <summary>Group names for the product rows' group box.</summary>
    public ObservableCollection<string> GroupNames { get; } = [];

    public bool HasSelection => Selected is not null;

    /// <summary>„друго“ is where the ungrouped products wait; it is not renamed.</summary>
    public bool CanRename => Selected is { IsOther: false };

    public bool HasChanges => Products.Any(p => p.IsChanged);

    public string ProductsTitle => Selected is null ? "Избери група" : $"Продукти в „{Selected.Name}“";

    public async Task LoadAsync()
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

        var keep = Selected?.Name;
        Groups.Clear();
        GroupNames.Clear();
        foreach (var group in groups)
        {
            Groups.Add(new ProductGroupRow(group, BudgetChoices, Select, SetBudgetAsync));
            GroupNames.Add(group.Name);
        }

        Selected = Groups.FirstOrDefault(g => string.Equals(g.Name, keep, StringComparison.OrdinalIgnoreCase)) ?? Groups.FirstOrDefault();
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

        RenameTo = value?.Name ?? string.Empty;
        Message = null;
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanRename));
        OnPropertyChanged(nameof(ProductsTitle));
        _ = LoadProductsAsync();
    }

    private void Select(ProductGroupRow row) => Selected = row;

    private async Task LoadProductsAsync()
    {
        var group = Selected?.Name;
        Products.Clear();
        OnPropertyChanged(nameof(HasChanges));
        if (group is null)
        {
            return;
        }

        var products = await scopes.RunAsync(sp => sp.GetRequiredService<ProductGroupService>().ProductsAsync(group, CancellationToken.None));
        if (Selected?.Name != group)
        {
            return;
        }

        foreach (var product in products)
        {
            var row = new GroupedProductRow(product);
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GroupedProductRow.Group))
                {
                    OnPropertyChanged(nameof(HasChanges));
                }
            };
            Products.Add(row);
        }

        OnPropertyChanged(nameof(HasChanges));
    }

    private async Task SetBudgetAsync(ProductGroupRow row, Guid? categoryId)
    {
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
        NewGroupName = string.Empty;
        Selected = null;
        await LoadAsync();
        Selected = Groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Selected;
    }

    /// <summary>Renames the selected group — to the name of another one, it merges into it.</summary>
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
        Selected = null;
        await LoadAsync();
        Selected = Groups.FirstOrDefault(g => string.Equals(g.Name, to, StringComparison.OrdinalIgnoreCase)) ?? Selected;
        Message = merges ? $"„{from}“ е слята с „{to}“." : $"„{from}“ е преименувана на „{to}“.";
    }

    /// <summary>Takes the suggestions: every product with a suggestion gets it (still to be saved).</summary>
    [RelayCommand]
    private void TakeSuggestions()
    {
        foreach (var p in Products.Where(p => p.Suggestion is not null))
        {
            p.Group = p.Suggestion!;
        }
    }

    /// <summary>Saves the products moved to other groups — nothing moves before this.</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        var moves = Products.Where(p => p.IsChanged).ToDictionary(p => p.Id, p => p.Group.Trim());
        if (moves.Count == 0)
        {
            return;
        }

        await ChangeAsync(s => s.MoveAsync(moves, CancellationToken.None));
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
    public static BudgetChoice Own { get; } = new(null, "— категорията на плащането —");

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

    /// <summary>„Брои се като“ — saved as soon as it is chosen.</summary>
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

    public GroupedProductRow(GroupedProduct product)
    {
        Id = product.Id;
        Name = product.Name;
        _original = product.Group;
        _group = product.Group;
        Suggestion = product.Suggestion;
        Info = string.Create(CultureInfo.GetCultureInfo("bg-BG"), $"{product.Purchases} {(product.Purchases == 1 ? "покупка" : "покупки")} · {product.Spent:N2} €");
    }

    public Guid Id { get; }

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
}
