using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using FamilyFinance.Ui.ViewModels.Dialogs;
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
    public async Task Letters_OpenAndClose_AndANewGroupIsShownUnderItsLetter()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Категории");
        var groups = Assert.IsType<CategoriesPageViewModel>(app.Shell.CurrentPage).Groups;
        await app.ClickAsync("Групи продукти");
        await AppUnderTest.WaitForAsync(() => groups.Sections.Count > 1, "буквите");
        await AppUnderTest.SettleAsync();

        Assert.True(app.Shows("друго"));
        Assert.All(groups.Sections.Where(s => s.HasLetter), s => Assert.False(s.IsOpen));

        await app.ClickTextAsync("Н");
        Assert.True(IsListed("напитки"));
        app.Snap("computer-product-groups-letter");
        await app.ClickTextAsync("Н");
        Assert.False(IsListed("напитки"));

        groups.NewGroupName = "ябълки";
        await groups.CreateCommand.ExecuteAsync(null);
        await AppUnderTest.SettleAsync();

        Assert.Equal("ябълки", groups.Selected?.Name);
        Assert.Equal("Я", Assert.Single(groups.Sections, s => s is { HasLetter: true, IsOpen: true }).Letter);
        Assert.True(IsListed("ябълки"));
        Assert.Empty(Layout.Problems(app.Window));

        // The whole text: a suggestion next to a product names a group too.
        bool IsListed(string group) => app.VisibleTexts().Contains(group);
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

    [AvaloniaFact]
    public async Task AProduct_OpensToItsPurchases_AndAPurchaseOpensItsReceipt()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Категории");
        var page = Assert.IsType<CategoriesPageViewModel>(app.Shell.CurrentPage);
        await app.ClickAsync("Групи продукти");
        var groups = page.Groups;
        await AppUnderTest.WaitForAsync(() => groups.Products.Any(p => p.Name == "Банани"), "продуктите");
        var bananas = groups.Products.Single(p => p.Name == "Банани");

        await app.ClickTextAsync("Банани");
        await AppUnderTest.WaitForAsync(() => bananas.Purchases.Count > 0, "покупките");

        Assert.True(bananas.ArePurchasesOpen);
        var newest = bananas.Purchases[0];
        Assert.True(app.Shows(newest.WhenAndWhere));
        Assert.Equal(bananas.Purchases.OrderByDescending(p => DateOnly.ParseExact(p.Date, "dd.MM.yyyy")).Select(p => p.Date), bananas.Purchases.Select(p => p.Date));
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("computer-product-purchases");

        groups.OpenPurchaseCommand.Execute(newest);
        await AppUnderTest.WaitForAsync(() => FindReceipt(app) is not null, "бележката");
        Assert.Equal("Банани", Assert.Single(FindReceipt(app)!.Lines, l => l.IsMarked).Product);
    }

    [AvaloniaFact]
    public async Task OnAPhone_PickingAGroup_FoldsTheGroupList_AndTheGroupBoxGoesUnderTheName()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Категории");
        var page = Assert.IsType<CategoriesPageViewModel>(app.Shell.CurrentPage);
        await app.ClickAsync("Групи продукти");
        await AppUnderTest.WaitForAsync(() => page.Groups.Products.Count > 0, "групите");
        await AppUnderTest.SettleAsync();
        Assert.False(page.Groups.GroupsCollapsed);

        page.Groups.Groups[^1].SelectCommand.Execute(null);
        await AppUnderTest.WaitForAsync(() => page.Groups.Products.Count > 0, "продуктите");
        await AppUnderTest.SettleAsync();

        Assert.True(page.Groups.GroupsCollapsed);
        var name = app.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("productname") && t.IsEffectivelyVisible);
        var box = app.Window.GetVisualDescendants().OfType<StackPanel>().First(s => s.Classes.Contains("productgroup") && s.IsEffectivelyVisible);
        Assert.True(box.TranslatePoint(default, app.Window)!.Value.Y > name.TranslatePoint(default, app.Window)!.Value.Y + name.Bounds.Height - 1,
            "кутийката за група е под името на продукта");
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("phone-product-groups-folded");

        page.Groups.ToggleGroupsCommand.Execute(null);
        Assert.False(page.Groups.GroupsCollapsed);
    }

    private static ReceiptDetailViewModel? FindReceipt(AppUnderTest app) =>
        app.Window.GetVisualDescendants().OfType<Control>().Select(c => c.DataContext).OfType<ReceiptDetailViewModel>().FirstOrDefault();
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
