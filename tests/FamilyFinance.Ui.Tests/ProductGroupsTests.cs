using Microsoft.Extensions.DependencyInjection;
using Avalonia.Headless.XUnit;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests;

/// <summary>Категории → „Групи продукти“: which budget category a group counts in, and moving products by hand.</summary>
public sealed class ProductGroupsTests
{
    [AvaloniaFact]
    public async Task Groups_ShowOtherFirst_WithSafeSuggestions_AndMoveOnlyOnSave()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Категории");
        var page = Assert.IsType<CategoriesPageViewModel>(app.Shell.CurrentPage);

        await app.ClickAsync("Групи продукти");

        var groups = page.Groups;
        await AppUnderTest.WaitForAsync(() => groups.Groups.Count > 0 && groups.Products.Count > 0, "групите");
        Assert.Equal("друго", groups.Groups[0].Name);
        var water = groups.Products.Single(p => p.Name.StartsWith("Минерална вода Банкя", StringComparison.Ordinal));
        Assert.Equal("напитки", water.Suggestion); // like „Минерална вода Девин“, already in „напитки“
        Assert.Null(groups.Products.Single(p => p.Name == "Банани").Suggestion);
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("computer-product-groups");

        // One group box at a time, drawn only on click; a search narrows the long list.
        var bananas = groups.Products.Single(p => p.Name == "Банани");
        bananas.EditCommand.Execute(null);
        water.EditCommand.Execute(null);
        Assert.Equal((false, true), (bananas.IsEditing, water.IsEditing));
        groups.Search = "банкя";
        Assert.Equal([water], groups.Products);
        groups.Search = string.Empty;

        water.UseSuggestionCommand.Execute(null);
        Assert.True(groups.HasChanges);
        await groups.SaveCommand.ExecuteAsync(null);

        await AppUnderTest.WaitForAsync(() => groups.Groups.Single(g => g.Name == "напитки").Count == "2 продукта", "преместването");
        Assert.DoesNotContain(groups.Products, p => p.Name == water.Name);
    }

    [AvaloniaFact]
    public async Task OnAPhone_GroupsAndProductsFit()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Категории");
        var page = Assert.IsType<CategoriesPageViewModel>(app.Shell.CurrentPage);
        await app.ClickAsync("Групи продукти");
        await AppUnderTest.WaitForAsync(() => page.Groups.Products.Count > 0, "групите");
        await AppUnderTest.SettleAsync();

        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("phone-product-groups");
    }
}

/// <summary>Coming back to Категории keeps the drawn rows when only the counts changed, and redraws when a category did.</summary>
public sealed class CategoriesReloadTests
{
    [AvaloniaFact]
    public async Task SameCategories_KeepTheirRows_AChangedOneIsRedrawn()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Категории");
        var page = Assert.IsType<CategoriesPageViewModel>(app.Shell.CurrentPage);
        var before = page.Rows.ToList();

        await page.LoadAsync();
        Assert.Equal(before, page.Rows); // the same row objects: nothing drawn again

        var top = before.First(r => r.IsTopLevel);
        using (var scope = app.Services.CreateScope())
        {
            var categories = scope.ServiceProvider.GetRequiredService<FamilyFinance.Application.Queries.ILookupQueries>();
            var option = (await categories.CategoriesAsync(CancellationToken.None)).Single(c => c.Name == top.Name && c.ParentId is null);
            await scope.ServiceProvider.GetRequiredService<FamilyFinance.Application.Categories.ICategoryService>().UpdateAsync(
                option.Id, new(option.Name + " (нова)", option.Kind, null, option.Look.Icon, option.Look.Color, option.BudgetGroup), CancellationToken.None);
        }

        await page.LoadAsync();
        Assert.Contains(page.Rows, r => r.Name == top.Name + " (нова)");
    }
}
