using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>Products that look like the same thing written differently; each group is merged only when the user says so.</summary>
public sealed partial class ProductDuplicatesViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private int _merged;

    [ObservableProperty] private string _summary = string.Empty;

    public override string Title => "Еднакви продукти";

    public override double Width => 900;

    public ObservableCollection<DuplicateGroupRow> Groups { get; } = [];

    public async Task InitializeAsync()
    {
        var groups = await scopes.RunAsync(sp => sp.GetRequiredService<ProductDuplicateService>().FindAsync(CancellationToken.None));
        Groups.Clear();
        foreach (var g in groups)
        {
            Groups.Add(new DuplicateGroupRow(g, this));
        }

        UpdateSummary();
    }

    [RelayCommand]
    private async Task MergeAllAsync()
    {
        foreach (var group in Groups.ToList())
        {
            await MergeAsync(group);
        }
    }

    internal async Task MergeAsync(DuplicateGroupRow group)
    {
        Error = null;
        try
        {
            var others = group.Products.Where(p => p.Id != group.Keep.Id).Select(p => p.Id).ToList();
            await scopes.RunAsync(sp => sp.GetRequiredService<ProductDuplicateService>().MergeAsync(group.Keep.Id, others, CancellationToken.None));
            Groups.Remove(group);
            _merged++;
            UpdateSummary();
            state.NotifyDataChanged();
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
        }
    }

    internal void Skip(DuplicateGroupRow group)
    {
        Groups.Remove(group);
        UpdateSummary();
    }

    private void UpdateSummary() => Summary = (Groups.Count == 0 ? "Няма повече предложения." : $"{Groups.Count} групи изглеждат като един и същ продукт.")
        + (_merged > 0 ? $" Слети: {_merged}." : string.Empty)
        + " Сравняват се думите в произволен ред (на кирилица и латиница), числата и разфасовката (500 мл = 0,5 л).";
}

/// <summary>A group of look-alike products and which name to keep.</summary>
public sealed partial class DuplicateGroupRow : ObservableObject
{
    private readonly ProductDuplicatesViewModel _owner;

    [ObservableProperty] private DuplicateProduct _keep;

    public DuplicateGroupRow(DuplicateGroup group, ProductDuplicatesViewModel owner)
    {
        ArgumentNullException.ThrowIfNull(group);
        _owner = owner;
        Products = group.Products;
        _keep = group.Suggested;
        Detail = string.Join(" · ", group.Products.Select(p => $"{p.Name} ({p.Purchases})"));
    }

    public IReadOnlyList<DuplicateProduct> Products { get; }

    /// <summary>Every name with its number of purchases.</summary>
    public string Detail { get; }

    [RelayCommand]
    private Task Merge() => _owner.MergeAsync(this);

    [RelayCommand]
    private void Skip() => _owner.Skip(this);
}
