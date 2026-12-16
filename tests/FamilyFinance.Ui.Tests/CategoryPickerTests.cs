using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests;

/// <summary>The category tiles of the transaction editor.</summary>
public sealed class CategoryPickerTests
{
    private static readonly CategoryOption Food = Category("Храна", CategoryKind.Expense);
    private static readonly CategoryOption Shop = Category("Магазин", CategoryKind.Expense, Food.Id);
    private static readonly CategoryOption Car = Category("Кола", CategoryKind.Expense);
    private static readonly CategoryOption Salary = Category("Заплата", CategoryKind.Income);

    [Fact]
    public void AnExpense_ShowsTheExpenseCategories_EachUnderItsParent()
    {
        var picker = Picker(TransactionKind.Expense);

        Assert.Equal(["Кола", "Храна", "Магазин"], picker.Tiles.Select(t => t.Name));
        Assert.Equal("Храна", picker.Tiles.Single(t => t.Id == Shop.Id).Parent);
    }

    [Theory]
    [InlineData(TransactionKind.Income, "Заплата")]
    [InlineData(TransactionKind.Refund, "Кола")]
    public void TheKind_DecidesWhichCategoriesAreShown(TransactionKind kind, string first)
    {
        Assert.Equal(first, Picker(kind).Tiles[0].Name);
    }

    [Fact]
    public void TappingATile_SelectsIt_ClosesTheTiles_AndMovesOn()
    {
        var picker = Picker(TransactionKind.Expense);
        picker.IsPicking = true;
        var movedOn = false;
        picker.Picked += (_, _) => movedOn = true;
        var tile = picker.Tiles.Single(t => t.Id == Shop.Id);

        tile.PickCommand.Execute(null);

        Assert.Same(tile, picker.Selected);
        Assert.True(tile.IsSelected);
        Assert.False(picker.IsPicking);
        Assert.True(movedOn);
        Assert.Equal("Магазин · Храна", picker.Label);
    }

    [Fact]
    public void ANewPick_UnmarksTheOldTile()
    {
        var picker = Picker(TransactionKind.Expense);
        picker.Select(Car.Id);
        var car = picker.Selected!;

        picker.Select(Food.Id);

        Assert.False(car.IsSelected);
        Assert.Equal("Храна", picker.Label);
    }

    [Fact]
    public void AnotherKind_KeepsTheCategoryOnlyWhenItIsShownThere()
    {
        var picker = Picker(TransactionKind.Expense);
        picker.Select(Food.Id);

        picker.Show(TransactionKind.Refund);
        Assert.Equal(Food.Id, picker.Selected?.Id);

        picker.Show(TransactionKind.Income);
        Assert.Null(picker.Selected);
        Assert.Equal("Избери категория", picker.Label);
    }

    [Fact]
    public void TheField_OpensAndClosesTheTiles()
    {
        var picker = Picker(TransactionKind.Expense);

        picker.ToggleCommand.Execute(null);
        Assert.True(picker.IsPicking);

        picker.ToggleCommand.Execute(null);
        Assert.False(picker.IsPicking);
    }

    private static CategoryPickerViewModel Picker(TransactionKind kind)
    {
        var picker = new CategoryPickerViewModel();
        picker.Load([Food, Shop, Car, Salary], kind);
        return picker;
    }

    private static CategoryOption Category(string name, CategoryKind kind, Guid? parent = null) =>
        new(Guid.NewGuid(), name, parent, kind, CategoryLook.Auto);
}
