using FamilyFinance.Application.Reports;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Categories;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>Add / edit / delete a category: name, place (main or subcategory), icon, colour and Стойне's budget row.</summary>
public sealed partial class CategoryEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private static readonly MaterialIconKind[] IconChoices =
    [
        MaterialIconKind.FoodForkDrink, MaterialIconKind.Silverware, MaterialIconKind.Cart, MaterialIconKind.Basket, MaterialIconKind.Coffee,
        MaterialIconKind.GlassMugVariant, MaterialIconKind.GlassWine, MaterialIconKind.ReceiptText, MaterialIconKind.LightningBolt, MaterialIconKind.Water,
        MaterialIconKind.Radiator, MaterialIconKind.Wifi, MaterialIconKind.Cellphone, MaterialIconKind.Television, MaterialIconKind.HomeOutline,
        MaterialIconKind.HammerWrench, MaterialIconKind.Flower, MaterialIconKind.Car, MaterialIconKind.GasStation, MaterialIconKind.CarWrench,
        MaterialIconKind.Bus, MaterialIconKind.Train, MaterialIconKind.Airplane, MaterialIconKind.Bicycle, MaterialIconKind.BabyFaceOutline,
        MaterialIconKind.HumanChild, MaterialIconKind.Paw, MaterialIconKind.HeartPulse, MaterialIconKind.Pill, MaterialIconKind.Tooth,
        MaterialIconKind.Soccer, MaterialIconKind.Swim, MaterialIconKind.Dumbbell, MaterialIconKind.Spa, MaterialIconKind.ContentCut,
        MaterialIconKind.Hanger, MaterialIconKind.ShoeSneaker, MaterialIconKind.Gift, MaterialIconKind.AccountGroup, MaterialIconKind.Theater,
        MaterialIconKind.MovieOpen, MaterialIconKind.MusicNote, MaterialIconKind.GamepadVariant, MaterialIconKind.BookOpenVariant, MaterialIconKind.School,
        MaterialIconKind.Laptop, MaterialIconKind.ShieldCheck, MaterialIconKind.Bank, MaterialIconKind.CreditCard, MaterialIconKind.PercentOutline,
        MaterialIconKind.FileDocumentOutline, MaterialIconKind.Cash, MaterialIconKind.CashMultiple, MaterialIconKind.HandCoin, MaterialIconKind.Briefcase,
        MaterialIconKind.Star, MaterialIconKind.PiggyBank, MaterialIconKind.ChartLine, MaterialIconKind.SwapHorizontal, MaterialIconKind.DotsHorizontal,
    ];

    private Guid? _editingId;
    private IReadOnlyList<CategoryOption> _all = [];

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private CategoryKind _kind = CategoryKind.Expense;

    [ObservableProperty]
    private ParentOption? _parent;

    [ObservableProperty]
    private ChoiceItem? _icon;

    [ObservableProperty]
    private ChoiceItem? _color;

    [ObservableProperty]
    private BudgetGroupOption? _budgetGroup;

    [ObservableProperty]
    private CategoryUsage? _usage;

    [ObservableProperty]
    private ParentOption? _replacement;

    [ObservableProperty]
    private bool _isConfirmingDelete;

    public override string Title => _editingId is null ? (Kind == CategoryKind.Income ? "Нова категория за приходи" : "Нова категория за разходи") : "Категория";

    public bool IsEditing => _editingId is not null;

    public bool IsNew => _editingId is null;

    public bool IsExpense
    {
        get => Kind == CategoryKind.Expense;
        set
        {
            if (value)
            {
                Kind = CategoryKind.Expense;
            }
        }
    }

    public bool IsIncome
    {
        get => Kind == CategoryKind.Income;
        set
        {
            if (value)
            {
                Kind = CategoryKind.Income;
            }
        }
    }

    public ObservableCollection<ParentOption> Parents { get; } = [];

    public ObservableCollection<ParentOption> Replacements { get; } = [];

    public ObservableCollection<ChoiceItem> Icons { get; } = [];

    public ObservableCollection<ChoiceItem> Colors { get; } = [];

    public IReadOnlyList<BudgetGroupOption> BudgetGroups { get; } =
        Enum.GetValues<BudgetGroup>().Select(g => new BudgetGroupOption(g, BudgetGroupNames.Of(g))).ToList();

    /// <summary>Preview of the badge with the current choices; "auto" falls back to what the name suggests.</summary>
    public CategoryVisual Preview => CategoryVisuals.For(
        Icon?.Value, Color?.Value, Parent?.Id is null ? Name : $"{Parent.Name} {Name}");

    public bool NeedsReplacement => Usage?.IsUsed == true;

    public string UsageText => Usage is not { } u ? string.Empty
        : u.Subcategories > 0 ? $"Има {u.Subcategories} подкатегории — изтрий ги или ги премести първо."
        : u.IsUsed ? $"Ползва се от {u.Transactions} записа" + (u.ScheduledPayments > 0 ? $", {u.ScheduledPayments} плащания в копчинките" : string.Empty)
            + (u.Merchants > 0 ? $", {u.Merchants} магазина" : string.Empty) + ". Къде да се преместят?"
        : "Не се ползва от записи — ще бъде изтрита направо.";

    public bool CanDelete => Usage is { Subcategories: 0 };

    public async Task InitializeForNewAsync(CategoryKind kind, Guid? parentId)
    {
        await LoadAsync();
        Kind = kind;
        FillParents();
        Parent = Parents.FirstOrDefault(p => p.Id == parentId) ?? Parents[0];
        Icon = Icons[0];
        Color = Colors[0];
        BudgetGroup = BudgetGroups.First(g => g.Value == (parentId is { } p ? _all.First(c => c.Id == p).BudgetGroup : Domain.Transactions.BudgetGroup.Other));
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadAsync();
        var category = _all.FirstOrDefault(c => c.Id == id) ?? throw new NotFoundException("Category", id);
        Name = category.Name;
        Kind = category.Kind;
        FillParents();
        Parent = Parents.FirstOrDefault(p => p.Id == category.ParentId) ?? Parents[0];
        Icon = Icons.FirstOrDefault(i => i.Value == category.OwnIcon) ?? Icons[0];
        Color = Colors.FirstOrDefault(c => c.Value == category.OwnColor) ?? Colors[0];
        BudgetGroup = BudgetGroups.First(g => g.Value == category.BudgetGroup);
        Usage = await scopes.RunAsync(sp => sp.GetRequiredService<CategoryService>().UsageAsync(id, CancellationToken.None));
        Replacements.Clear();
        foreach (var option in Options(c => c.Kind == Kind && c.Id != id))
        {
            Replacements.Add(option);
        }

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(IsNew));
    }

    partial void OnKindChanged(CategoryKind value)
    {
        OnPropertyChanged(nameof(IsExpense));
        OnPropertyChanged(nameof(IsIncome));
        OnPropertyChanged(nameof(Title));
        if (IsNew)
        {
            FillParents();
            Parent = Parents[0];
        }
    }

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(Preview));

    partial void OnParentChanged(ParentOption? value) => OnPropertyChanged(nameof(Preview));

    partial void OnIconChanged(ChoiceItem? oldValue, ChoiceItem? newValue)
    {
        oldValue?.Select(false);
        newValue?.Select(true);
        OnPropertyChanged(nameof(Preview));
    }

    partial void OnColorChanged(ChoiceItem? oldValue, ChoiceItem? newValue)
    {
        oldValue?.Select(false);
        newValue?.Select(true);
        OnPropertyChanged(nameof(Preview));
    }

    partial void OnUsageChanged(CategoryUsage? value)
    {
        OnPropertyChanged(nameof(NeedsReplacement));
        OnPropertyChanged(nameof(UsageText));
        OnPropertyChanged(nameof(CanDelete));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        var input = new CategoryInput(Name, Kind, Parent?.Id, Icon?.Value, Color?.Value, BudgetGroup?.Value ?? Domain.Transactions.BudgetGroup.Other);
        try
        {
            await scopes.RunAsync(async sp =>
            {
                var service = sp.GetRequiredService<CategoryService>();
                if (_editingId is { } id)
                {
                    await service.UpdateAsync(id, input, CancellationToken.None);
                }
                else
                {
                    await service.CreateAsync(input, CancellationToken.None);
                }

                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    /// <summary>First click shows where the records go; the second deletes.</summary>
    [RelayCommand]
    private async Task DeleteAsync()
    {
        Error = null;
        if (_editingId is not { } id)
        {
            return;
        }

        if (!IsConfirmingDelete)
        {
            IsConfirmingDelete = true;
            return;
        }

        try
        {
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<CategoryService>().DeleteAsync(id, Replacement?.Id, CancellationToken.None);
                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    private async Task LoadAsync()
    {
        _all = await scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().CategoriesAsync(CancellationToken.None));
        Icons.Clear();
        Icons.Add(new ChoiceItem(null, MaterialIconKind.AutoFix, null, "Автоматично по името", item => Icon = item));
        foreach (var kind in IconChoices)
        {
            Icons.Add(new ChoiceItem(kind.ToString(), kind, null, kind.ToString(), item => Icon = item));
        }

        Colors.Clear();
        Colors.Add(new ChoiceItem(null, MaterialIconKind.AutoFix, null, "Автоматично по името", item => Color = item));
        foreach (var hex in CategoryVisuals.Palette)
        {
            Colors.Add(new ChoiceItem(hex, null, hex, hex, item => Color = item));
        }
    }

    /// <summary>A category can only go under a main category of the same kind; one with subcategories stays a main category.</summary>
    private void FillParents()
    {
        var hasChildren = _editingId is { } id && _all.Any(c => c.ParentId == id);
        Parents.Clear();
        Parents.Add(new ParentOption(null, "— основна категория —"));
        if (hasChildren)
        {
            return;
        }

        foreach (var option in Options(c => c.Kind == Kind && c.ParentId is null && c.Id != _editingId))
        {
            Parents.Add(option);
        }
    }

    private IEnumerable<ParentOption> Options(Func<CategoryOption, bool> filter)
    {
        var names = _all.ToDictionary(c => c.Id, c => c.Name);
        return _all.Where(filter)
            .Select(c => new ParentOption(c.Id, c.ParentId is { } p ? $"{names.GetValueOrDefault(p)} › {c.Name}" : c.Name))
            .OrderBy(o => o.Name, StringComparer.CurrentCulture);
    }
}

public sealed record ParentOption(Guid? Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record BudgetGroupOption(BudgetGroup Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A tile in the icon or colour grid; Value null means "automatic".</summary>
public sealed partial class ChoiceItem : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public ChoiceItem(string? value, MaterialIconKind? icon, string? color, string tip, Action<ChoiceItem> pick)
    {
        Value = value;
        Icon = icon ?? MaterialIconKind.AutoFix;
        HasIcon = icon is not null;
        Color = color ?? "#8A94A3";
        Tip = tip;
        PickCommand = new RelayCommand(() => pick(this));
    }

    public string? Value { get; }

    public MaterialIconKind Icon { get; }

    public bool HasIcon { get; }

    public string Color { get; }

    public string Tip { get; }

    public IRelayCommand PickCommand { get; }

    internal void Select(bool selected) => IsSelected = selected;
}
