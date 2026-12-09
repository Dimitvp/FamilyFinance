using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>A home, car, furniture or gold valued by hand for the personal balance.</summary>
public sealed partial class AssetEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private Guid? _id;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private AssetKindOption? _kind;

    [ObservableProperty]
    private string _value = string.Empty;

    [ObservableProperty]
    private DateTimeOffset _valuedOn = DateTimeOffset.Now;

    [ObservableProperty]
    private OwnerOption? _owner;

    [ObservableProperty]
    private string _note = string.Empty;

    /// <summary>For gold and silver: how many pieces of the product, so the value follows the dealers' buyback; empty = by hand.</summary>
    [ObservableProperty]
    private string _pieces = string.Empty;

    /// <summary>The product's pages at the dealers (igold, Tavex), one per line.</summary>
    [ObservableProperty]
    private string _pricePages = string.Empty;

    public bool IsGold => Kind?.Value == AssetKind.Gold;

    /// <summary>A home or a property to let: purchase, mortgage, rent and costs can be filled in.</summary>
    public bool IsProperty => Kind?.Value is AssetKind.Home or AssetKind.RealEstate;

    [ObservableProperty]
    private string _purchasePrice = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _purchasedOn;

    [ObservableProperty]
    private Choice? _loan;

    [ObservableProperty]
    private Choice? _rentCategory;

    [ObservableProperty]
    private Choice? _costCategory;

    public ObservableCollection<Choice> Loans { get; } = [];

    public ObservableCollection<Choice> IncomeCategories { get; } = [];

    public ObservableCollection<Choice> ExpenseCategories { get; } = [];

    [ObservableProperty]
    private bool _isConfirmingDelete;

    public override string Title => _id is null ? "Нов актив" : "Актив";

    public bool IsEditing => _id is not null;

    public IReadOnlyList<AssetKindOption> Kinds { get; } =
    [
        new(AssetKind.Home, "Жилище (лично)"),
        new(AssetKind.Car, "Автомобил (личен)"),
        new(AssetKind.Household, "Обзавеждане, техника, вещи (лични)"),
        new(AssetKind.OtherPersonal, "Друг личен актив"),
        new(AssetKind.Gold, "Злато, сребро (финансов)"),
        new(AssetKind.RealEstate, "Имот под наем (финансов)"),
        new(AssetKind.Business, "Дял от бизнес (финансов)"),
        new(AssetKind.OtherFinancial, "Друг финансов актив"),
    ];

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    partial void OnKindChanged(AssetKindOption? value)
    {
        OnPropertyChanged(nameof(IsGold));
        OnPropertyChanged(nameof(IsProperty));
    }

    /// <param name="kind">For a new asset: the kind to start with (the Имоти page starts with a property to let).</param>
    public async Task InitializeAsync(Guid? id, AssetKind? kind = null)
    {
        _id = id;
        var (members, input, accounts, categories) = await scopes.RunAsync(async sp =>
        {
            var lookups = sp.GetRequiredService<ILookupQueries>();
            return (
                await lookups.MembersAsync(CancellationToken.None),
                id is { } existing ? await sp.GetRequiredService<BalanceSheetService>().GetAssetAsync(existing, CancellationToken.None) : null,
                await lookups.AccountsAsync(CancellationToken.None),
                await lookups.CategoriesAsync(CancellationToken.None));
        });
        Fill(Loans, accounts.Where(a => a.Type == "Loan").Select(a => new Choice(a.Id, a.Name)));
        Fill(IncomeCategories, categories.Where(c => c.Kind == CategoryKind.Income).Select(c => new Choice(c.Id, c.Name)));
        Fill(ExpenseCategories, categories.Where(c => c.Kind == CategoryKind.Expense).Select(c => new Choice(c.Id, c.Name)));
        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }

        if (input is not null)
        {
            Name = input.Name;
            Kind = Kinds.First(k => k.Value == input.Kind);
            Value = input.Value.ToString("0.##", Formats.Bulgarian);
            ValuedOn = new DateTimeOffset(input.ValuedOn.ToDateTime(TimeOnly.MinValue));
            Owner = Owners.FirstOrDefault(o => o.MemberId == input.OwnerMemberId) ?? Owners[0];
            Note = input.Note ?? string.Empty;
            Pieces = input.Pieces?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            PricePages = input.PricePages ?? string.Empty;
            var details = input.Property;
            PurchasePrice = details?.PurchasePrice?.ToString("0.##", Formats.Bulgarian) ?? string.Empty;
            PurchasedOn = details?.PurchasedOn is { } bought ? new DateTimeOffset(bought.ToDateTime(TimeOnly.MinValue)) : null;
            Loan = Loans.FirstOrDefault(c => c.Id == details?.LoanAccountId) ?? Loans[0];
            RentCategory = IncomeCategories.FirstOrDefault(c => c.Id == details?.RentCategoryId) ?? IncomeCategories[0];
            CostCategory = ExpenseCategories.FirstOrDefault(c => c.Id == details?.CostCategoryId) ?? ExpenseCategories[0];
        }
        else
        {
            Kind = Kinds.FirstOrDefault(k => k.Value == kind) ?? Kinds[0];
            Owner = Owners[0];
            (Loan, RentCategory, CostCategory) = (Loans[0], IncomeCategories[0], ExpenseCategories[0]);
        }

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (Numbers.Parse(Value) is not { } value)
        {
            Error = $"Въведи стойност в {Formats.BaseCurrency}, напр. 8000.";
            return;
        }

        decimal? purchase = null;
        if (IsProperty && !string.IsNullOrWhiteSpace(PurchasePrice))
        {
            if (Numbers.Parse(PurchasePrice) is not { } paid)
            {
                Error = "Цената на покупка трябва да е число (или празно).";
                return;
            }

            purchase = paid;
        }

        var property = IsProperty
            ? new PropertyDetails(purchase, PurchasedOn is { } on ? DateOnly.FromDateTime(on.Date) : null, Loan?.Id, RentCategory?.Id, CostCategory?.Id)
            : null;
        var pieces = int.TryParse(Pieces, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : (int?)null;
        var input = new AssetInput(Name, Kind?.Value ?? AssetKind.OtherPersonal, value, DateOnly.FromDateTime(ValuedOn.Date), Owner?.MemberId, Note,
            IsGold ? pieces : null, IsGold ? PricePages : null, property);
        try
        {
            await scopes.RunAsync(sp => sp.GetRequiredService<BalanceSheetService>().SaveAssetAsync(_id, input, CancellationToken.None));
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    private static void Fill(ObservableCollection<Choice> list, IEnumerable<Choice> items)
    {
        list.Clear();
        list.Add(new Choice(null, "— няма —"));
        foreach (var item in items.OrderBy(i => i.Name, StringComparer.CurrentCulture))
        {
            list.Add(item);
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_id is not { } id)
        {
            return;
        }

        if (!IsConfirmingDelete)
        {
            IsConfirmingDelete = true;
            return;
        }

        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<BalanceSheetService>().DeleteAssetAsync(id, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }
}

/// <summary>An optional choice in a drop-down; the first, with no id, is "none".</summary>
public sealed record Choice(Guid? Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record AssetKindOption(AssetKind Value, string Name)
{
    public override string ToString() => Name;
}
