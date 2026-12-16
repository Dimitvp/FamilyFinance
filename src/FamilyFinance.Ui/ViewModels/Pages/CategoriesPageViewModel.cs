using FamilyFinance.Application.Reports;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Transactions;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>Expense and income categories with their subcategories; add, edit and delete them here.</summary>
public sealed partial class CategoriesPageViewModel(AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<CategoryEditorViewModel> newEditor)
    : PageViewModel(state)
{
    [ObservableProperty]
    private CategoryKind _kind = CategoryKind.Expense;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCategories))]
    private bool _showsGroups;

    /// <summary>The third segment: the groups of products from the receipts.</summary>
    public ProductGroupsViewModel Groups { get; } = new(scopes);

    public bool ShowsCategories => !ShowsGroups;

    public override string Title => "Категории";

    public bool ShowsExpenses
    {
        get => Kind == CategoryKind.Expense && !ShowsGroups;
        set => Show(value, CategoryKind.Expense);
    }

    public bool ShowsIncome
    {
        get => Kind == CategoryKind.Income && !ShowsGroups;
        set => Show(value, CategoryKind.Income);
    }

    public bool ShowsProductGroups
    {
        get => ShowsGroups;
        set
        {
            if (value && !ShowsGroups)
            {
                ShowsGroups = true;
                OnPropertyChanged(nameof(ShowsExpenses));
                OnPropertyChanged(nameof(ShowsIncome));
                _ = Groups.LoadAsync();
            }
        }
    }

    private void Show(bool value, CategoryKind kind)
    {
        if (!value)
        {
            return;
        }

        var wasGroups = ShowsGroups;
        ShowsGroups = false;
        OnPropertyChanged(nameof(ShowsProductGroups));
        if (Kind != kind)
        {
            Kind = kind;
        }
        else if (wasGroups)
        {
            OnPropertyChanged(nameof(ShowsExpenses));
            OnPropertyChanged(nameof(ShowsIncome));
        }
    }

    public ObservableCollection<CategoryRow> Rows { get; } = [];

    public override async Task LoadAsync()
    {
        if (ShowsGroups)
        {
            await Groups.LoadAsync();
        }

        var (categories, usage) = await scopes.RunAsync(async sp =>
        {
            var lookups = sp.GetRequiredService<ILookupQueries>();
            return (await lookups.CategoriesAsync(CancellationToken.None), await lookups.CategoryUsageAsync(CancellationToken.None));
        });

        var wanted = new List<(CategoryOption Category, string? Parent, int Transactions)>();
        var ofKind = categories.Where(c => c.Kind == Kind).ToList();
        foreach (var top in ofKind.Where(c => c.ParentId is null).OrderBy(c => c.Name, StringComparer.CurrentCulture))
        {
            var subs = ofKind.Where(c => c.ParentId == top.Id).OrderBy(c => c.Name, StringComparer.CurrentCulture).ToList();
            wanted.Add((top, null, usage.GetValueOrDefault(top.Id) + subs.Sum(c => usage.GetValueOrDefault(c.Id))));
            wanted.AddRange(subs.Select(sub => (sub, (string?)top.Name, usage.GetValueOrDefault(sub.Id))));
        }

        // Coming back to the page usually finds the same categories: only the counts are updated, so the list is not
        // drawn again row by row (that was most of the time the page took to open).
        if (Rows.Count == wanted.Count && Rows.Zip(wanted).All(x => x.First.Shows(x.Second.Category, x.Second.Parent)))
        {
            foreach (var (row, want) in Rows.Zip(wanted))
            {
                row.Transactions = want.Transactions;
            }

            return;
        }

        Rows.Clear();
        foreach (var (category, parent, transactions) in wanted)
        {
            Rows.Add(new CategoryRow(category, parent, transactions, Edit, AddSubcategory));
        }
    }

    partial void OnKindChanged(CategoryKind value)
    {
        OnPropertyChanged(nameof(ShowsExpenses));
        OnPropertyChanged(nameof(ShowsIncome));
        _ = LoadAsync();
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = newEditor();
        await editor.InitializeForNewAsync(Kind, parentId: null);
        dialogs.Show(editor);
    }

    private async void AddSubcategory(Guid parentId)
    {
        var editor = newEditor();
        await editor.InitializeForNewAsync(Kind, parentId);
        dialogs.Show(editor);
    }

    private async void Edit(Guid id)
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }
}

public sealed partial class CategoryRow : ObservableObject
{
    private readonly CategoryOption _category;
    private readonly string? _parent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Usage))]
    private int _transactions;

    public CategoryRow(CategoryOption category, string? parent, int transactions, Action<Guid> edit, Action<Guid> addSubcategory)
    {
        (_category, _parent, _transactions) = (category, parent, transactions);
        Name = category.Name;
        IsSubcategory = parent is not null;
        var visual = CategoryVisuals.For(category.Look.Icon, category.Look.Color, parent is null ? category.Name : $"{parent} {category.Name}");
        Icon = visual.Icon;
        Color = visual.Color;
        BudgetGroup = BudgetGroupNames.Of(category.BudgetGroup);
        EditCommand = new RelayCommand(() => edit(category.Id));
        AddSubcategoryCommand = new RelayCommand(() => addSubcategory(category.Id));
    }

    public string Name { get; }

    public bool IsSubcategory { get; }

    public bool IsTopLevel => !IsSubcategory;

    public MaterialIconKind Icon { get; }

    public string Color { get; }

    public string Usage => Transactions switch
    {
        0 => "няма записи",
        1 => "1 запис",
        _ => $"{Transactions} записа",
    };

    /// <summary>Whether the row already shows this category (same name, look, budget line, parent): only the count may differ.</summary>
    public bool Shows(CategoryOption category, string? parent) => category == _category && parent == _parent;

    public string BudgetGroup { get; }

    public IRelayCommand EditCommand { get; }

    public IRelayCommand AddSubcategoryCommand { get; }
}
