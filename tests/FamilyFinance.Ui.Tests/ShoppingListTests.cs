using Avalonia.Headless.XUnit;

namespace FamilyFinance.Ui.Tests;

/// <summary>The shopping list as a person uses it on the phone.</summary>
public sealed class ShoppingListTests
{
    [AvaloniaFact]
    public async Task EnterOnTheKeyboard_AddsTheThing_AndEmptiesTheField()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Списък за пазар");

        await app.TypeAsync("Какво да купим?", "Зехтин", enter: true);

        await AppUnderTest.WaitForAsync(() => app.Shows("Зехтин"), "„Зехтин“ в списъка");
        Assert.Equal(string.Empty, app.TextIn("Какво да купим?"));
        app.Snap("phone-shopping-after-enter");
    }

    [AvaloniaFact]
    public async Task ThingsStayInTheirGroups_InTheOrderTheyWereAdded_OrByName()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Списък за пазар");

        // the made-up list: "Домати", "Банани", "Ябълки" go in "Плодове и зеленчуци", in that order
        Assert.True(app.TopOf("Плодове и зеленчуци") < app.TopOf("Домати"));
        Assert.True(app.TopOf("Домати") < app.TopOf("Банани"));
        Assert.True(app.TopOf("Банани") < app.TopOf("Ябълки"));

        await app.ClickAsync("По азбука");

        Assert.True(app.TopOf("Плодове и зеленчуци") < app.TopOf("Банани"));
        Assert.True(app.TopOf("Банани") < app.TopOf("Домати"));
        Assert.True(app.TopOf("Домати") < app.TopOf("Ябълки"));
        Assert.True(app.TopOf("Ябълки") < app.TopOf("Хлебни"), "по азбука, но пак в групата си");
        app.Snap("phone-shopping-by-name");
    }

    [AvaloniaFact]
    public async Task AGroup_ClosesWithItsHeading_AndStaysClosedNextTime()
    {
        await using (var app = await AppUnderTest.StartAsync(AppUnderTest.Phone))
        {
            await app.OpenPageAsync("Списък за пазар");
            Assert.True(app.Shows("Банани"));

            await app.ClickAsync("Плодове и зеленчуци");

            Assert.False(app.Shows("Банани"));
            Assert.True(app.Shows("Плодове и зеленчуци"));
            Assert.True(app.Shows("Хлебни"), "другите групи си стоят отворени");
            app.Snap("phone-shopping-group-closed");

            await app.OpenPageAsync("Транзакции");
            await app.OpenPageAsync("Списък за пазар");
            Assert.False(app.Shows("Банани"));

            await app.ClickAsync("Плодове и зеленчуци");
            Assert.True(app.Shows("Банани"));
        }
    }

    [AvaloniaFact]
    public async Task ANewGroup_CanBeAddedWithEnter()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Списък за пазар");
        await app.ClickAsync("Групи");

        await app.TypeAsync("Нова група, напр. Замразени", "Замразени", enter: true);

        Assert.Contains(app.Shell.CurrentPage is ViewModels.Pages.ShoppingListPageViewModel page ? page.GroupsEditor.Rows.Select(g => g.Name) : [], n => n == "Замразени");
        Assert.Empty(Layout.Problems(app.Window));
    }

    [AvaloniaFact]
    public async Task AGroupThatIsAlreadyThere_IsRefused_AndTheMessageStaysOnScreen()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Списък за пазар");
        await app.ClickAsync("Групи");

        await app.TypeAsync("Нова група, напр. Замразени", "Хлебни", enter: true);

        await AppUnderTest.WaitForAsync(() => app.Shows("Вече има група „Хлебни“."), "съобщението, че групата я има");
        Assert.Single(app.Shell.CurrentPage is ViewModels.Pages.ShoppingListPageViewModel page ? page.GroupsEditor.Rows.Where(g => g.Name == "Хлебни") : []);
    }

    [AvaloniaFact]
    public async Task TheMessage_GoesWithTheNextChangeThatWorks()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Списък за пазар");
        await app.ClickAsync("Групи");
        await app.TypeAsync("Нова група, напр. Замразени", "Хлебни", enter: true);
        await AppUnderTest.WaitForAsync(() => app.Shows("Вече има група „Хлебни“."), "съобщението, че групата я има");

        await app.TypeAsync("Нова група, напр. Замразени", "Замразени", enter: true);

        await AppUnderTest.WaitForAsync(() => !app.Shows("Вече има група „Хлебни“."), "съобщението да изчезне");
    }
}
