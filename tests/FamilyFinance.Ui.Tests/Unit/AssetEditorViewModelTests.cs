using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The asset editor on its own: offers loans and categories for a property, then saves through the balance sheet.</summary>
public sealed class AssetEditorViewModelTests
{
    private static readonly AccountOption Mortgage = new(Guid.NewGuid(), "Ипотека", "BGN", nameof(AccountType.Loan));
    private static readonly AccountOption Savings = new(Guid.NewGuid(), "Спестовна", "BGN", nameof(AccountType.Savings));
    private static readonly CategoryOption Rent = new(Guid.NewGuid(), "Наем", null, CategoryKind.Income, CategoryLook.Auto);

    private readonly AppState _state = new();
    private readonly FakeBalanceSheetService _balanceSheet = new();
    private readonly FakeDialogHost _host = new();
    private readonly AssetEditorViewModel _editor;

    public AssetEditorViewModelTests()
    {
        var lookups = new FakeLookupQueries();
        lookups.Accounts.AddRange([Mortgage, Savings]);
        lookups.Categories.Add(Rent);
        _editor = new AssetEditorViewModel(new InlineScoped<IBalanceSheetService>(_balanceSheet), new InlineScoped<ILookupQueries>(lookups), _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task InitializeForANewProperty_StartsAsAProperty_AndOffersOnlyLoansToLinkTo()
    {
        await _editor.InitializeAsync(null, AssetKind.RealEstate);

        Assert.True(_editor.IsProperty);
        Assert.False(_editor.IsEditing);
        Assert.Equal([null, Mortgage.Id], _editor.Loans.Select(l => l.Id));
        Assert.Equal([null, Rent.Id], _editor.IncomeCategories.Select(c => c.Id));
    }

    [Fact]
    public async Task InitializeForEdit_ShowsTheAsset_AndSaveKeepsItsLoan()
    {
        var id = Guid.NewGuid();
        _balanceSheet.Assets[id] = new AssetInput(
            "Апартамент", AssetKind.Home, 180000m, new DateOnly(2026, 1, 1), null, null,
            Property: new PropertyDetails(PurchasePrice: 150000m, LoanAccountId: Mortgage.Id));

        await _editor.InitializeAsync(id);
        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Апартамент", _editor.Name);
        Assert.Equal(Mortgage.Id, _editor.Loan?.Id);
        var (savedId, input) = Assert.Single(_balanceSheet.Saved);
        Assert.Equal(id, savedId);
        Assert.Equal(180000m, input.Value);
        Assert.Equal(150000m, input.Property?.PurchasePrice);
        Assert.Equal(Mortgage.Id, input.Property?.LoanAccountId);
        Assert.True(_host.WasClosed);
    }

    [Fact]
    public async Task Save_WithoutAValue_ShowsAnError_AndSavesNothing()
    {
        await _editor.InitializeAsync(null);
        _editor.Name = "Кола";

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains(Formats.BaseCurrency, _editor.Error, StringComparison.Ordinal);
        Assert.Empty(_balanceSheet.Saved);
    }

    [Fact]
    public async Task Delete_AsksToConfirmFirst_ThenDeletes()
    {
        var id = Guid.NewGuid();
        _balanceSheet.Assets[id] = new AssetInput("Кола", AssetKind.Car, 9000m, new DateOnly(2026, 1, 1), null, null);
        await _editor.InitializeAsync(id);

        await _editor.DeleteCommand.ExecuteAsync(null);
        Assert.True(_editor.IsConfirmingDelete);
        Assert.Empty(_balanceSheet.Deleted);

        await _editor.DeleteCommand.ExecuteAsync(null);
        Assert.Equal([id], _balanceSheet.Deleted);
        Assert.True(_host.WasClosed);
    }
}
