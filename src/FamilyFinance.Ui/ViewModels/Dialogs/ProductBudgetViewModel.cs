using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// „Продукти в бюджета“: which budget category each group of products from the receipts counts in, for
/// „Раздели по бележката“. All optional — a group left at "—" stays in the payment's own category.
/// </summary>
public sealed partial class ProductBudgetViewModel(IScopeRunner scopes, AppState state, IReceiptSplitStore store) : DialogViewModel
{
    [ObservableProperty] private bool _splitNewReceipts;
    [ObservableProperty] private string _pastNote = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPast))]
    private int _pastCount;

    public bool HasPast => PastCount > 0;

    public override string Title => "Продукти в бюджета";

    public override double Width => 640;

    public ObservableCollection<ProductGroupRow> Groups { get; } = [];

    public ObservableCollection<BudgetCategoryChoice> Choices { get; } = [];

    public async Task InitializeAsync()
    {
        var (groups, categories) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<ProductBudgetService>().GroupsAsync(CancellationToken.None),
            await sp.GetRequiredService<ILookupQueries>().CategoriesAsync(CancellationToken.None)));
        Choices.Clear();
        foreach (var choice in BudgetCategoryChoice.From(categories, "—"))
        {
            Choices.Add(choice);
        }

        Groups.Clear();
        foreach (var g in groups)
        {
            Groups.Add(new ProductGroupRow(g, Choices.FirstOrDefault(c => c.Id == g.BudgetCategoryId) ?? Choices[0]));
        }

        _loading = true;
        SplitNewReceipts = store.SplitNewReceipts;
        _loading = false;
        await CountPastAsync();
    }

    private bool _loading;

    partial void OnSplitNewReceiptsChanged(bool value)
    {
        if (!_loading)
        {
            store.SaveSplitNewReceipts(value);
        }
    }

    /// <summary>Saves the groups that changed.</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        try
        {
            await scopes.RunAsync(async sp =>
            {
                var budget = sp.GetRequiredService<ProductBudgetService>();
                foreach (var row in Groups.Where(g => g.IsChanged))
                {
                    await budget.SetGroupAsync(row.Group, row.Choice?.Id, CancellationToken.None);
                }

                return true;
            });
            foreach (var row in Groups)
            {
                row.Saved();
            }

            state.NotifyDataChanged();
            await CountPastAsync();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    /// <summary>Splits the payments already entered, now that their products have categories.</summary>
    [RelayCommand]
    private async Task SplitPastAsync()
    {
        var split = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<ReceiptSplitService>().SplitAllAsync(CancellationToken.None));
        state.NotifyDataChanged();
        await CountPastAsync();
        PastNote = $"Разделени плащания: {split}. Всяко може да се поправи или върне от „Раздели по категории“ в него.";
    }

    private async Task CountPastAsync()
    {
        PastCount = (await scopes.RunAsync(sp => sp.GetRequiredService<ReceiptSplitService>().CandidatesAsync(CancellationToken.None))).Count;
        PastNote = PastCount == 0
            ? "Няма въведени плащания, които бележките им биха разделили."
            : $"{PastCount} вече въведени плащания с бележка биха се разделили по тези настройки.";
    }
}

/// <summary>One group of products and the budget category it counts in.</summary>
public sealed partial class ProductGroupRow : ObservableObject
{
    private BudgetCategoryChoice _saved;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    private BudgetCategoryChoice? _choice;

    public ProductGroupRow(ProductGroupBudget group, BudgetCategoryChoice choice)
    {
        ArgumentNullException.ThrowIfNull(group);
        Group = group.Group;
        Products = group.Products == 1 ? "1 продукт" : $"{group.Products} продукта";
        _saved = choice;
        _choice = choice;
    }

    public string Group { get; }

    public string Products { get; }

    public bool IsChanged => Choice?.Id != _saved.Id;

    internal void Saved()
    {
        _saved = Choice ?? _saved;
        OnPropertyChanged(nameof(IsChanged));
    }
}
