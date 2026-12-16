using FamilyFinance.Application.Categories;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The category editor on its own: a subcategory starts in its parent's budget group; delete asks where the records go.</summary>
public sealed class CategoryEditorViewModelTests
{
    private static readonly CategoryOption Home = new(Guid.NewGuid(), "Дом", null, CategoryKind.Expense, CategoryLook.Auto, BudgetGroup: BudgetGroup.Utilities);
    private static readonly CategoryOption Food = new(Guid.NewGuid(), "Храна", null, CategoryKind.Expense, CategoryLook.Auto);

    private readonly AppState _state = new();
    private readonly FakeCategoryService _categories = new();
    private readonly FakeDialogHost _host = new();
    private readonly CategoryEditorViewModel _editor;

    public CategoryEditorViewModelTests()
    {
        var lookups = new FakeLookupQueries();
        lookups.Categories.AddRange([Home, Food]);
        _editor = new CategoryEditorViewModel(new InlineScoped<ICategoryService>(_categories), new InlineScoped<ILookupQueries>(lookups), _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task InitializeForNew_UnderAParent_StartsInTheParentsBudgetGroup()
    {
        await _editor.InitializeForNewAsync(CategoryKind.Expense, Home.Id);

        Assert.Equal(Home.Id, _editor.Parent?.Id);
        Assert.Equal(BudgetGroup.Utilities, _editor.BudgetGroup?.Value);
    }

    [Fact]
    public async Task Save_NewSubcategory_IsCreatedUnderItsParent()
    {
        await _editor.InitializeForNewAsync(CategoryKind.Expense, Home.Id);
        _editor.Name = "Ток";

        await _editor.SaveCommand.ExecuteAsync(null);

        var created = Assert.Single(_categories.Created);
        Assert.Equal("Ток", created.Name);
        Assert.Equal(Home.Id, created.ParentId);
        Assert.True(_host.WasClosed);
    }

    [Fact]
    public async Task Delete_AUsedCategory_AsksFirst_ThenMovesTheRecordsToTheReplacement()
    {
        _categories.Usage = new CategoryUsage(Transactions: 7, Subcategories: 0, ScheduledPayments: 0, Merchants: 0);
        await _editor.InitializeForEditAsync(Food.Id);
        _editor.Replacement = _editor.Replacements.Single(r => r.Id == Home.Id);

        await _editor.DeleteCommand.ExecuteAsync(null);
        Assert.True(_editor.NeedsReplacement);
        Assert.Empty(_categories.Deleted);

        await _editor.DeleteCommand.ExecuteAsync(null);
        Assert.Equal([(Food.Id, (Guid?)Home.Id)], _categories.Deleted);
        Assert.True(_host.WasClosed);
    }
}
