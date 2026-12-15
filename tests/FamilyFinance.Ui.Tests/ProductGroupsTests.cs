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
