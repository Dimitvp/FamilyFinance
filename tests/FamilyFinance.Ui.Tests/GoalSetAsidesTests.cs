using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests;

/// <summary>Цели: money set aside for a goal from an account counts, the account's whole balance does not.</summary>
public sealed class GoalSetAsidesTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingMoneyAside_FillsTheGoalByThatAmount_AndTheEditorFitsTheScreen(bool onPhone)
    {
        await using var app = await AppUnderTest.StartAsync(onPhone ? AppUnderTest.Phone : AppUnderTest.Computer);
        await app.OpenPageAsync("Цели");
        var page = Assert.IsType<GoalsPageViewModel>(app.Shell.CurrentPage);
        await AppUnderTest.WaitForAsync(() => page.Sections.Count > 0, "целите");
        var card = page.Sections[0].Goals[0];
        var before = card.Amounts;

        await card.EditCommand.ExecuteAsync(null);
        await AppUnderTest.WaitForAsync(() => FindEditor(app) is { SetAsides.Accounts.Count: > 0 }, "редактора");
        var editor = FindEditor(app)!;
        editor.SetAsides.Amount = "40";
        editor.SetAsides.AddCommand.Execute(null);
        await AppUnderTest.SettleAsync();

        Assert.Empty(Layout.Problems(app.Window));
        app.Snap($"{(onPhone ? "phone" : "computer")}-goal-set-aside");

        await editor.SaveCommand.ExecuteAsync(null);
        await AppUnderTest.WaitForAsync(() => page.Sections.Count > 0 && page.Sections[0].Goals[0].Amounts != before, "новата сума");
        Assert.Contains("Заделено 40", page.Sections[0].Goals[0].FundedFrom, StringComparison.Ordinal);
    }

    private static GoalEditorViewModel? FindEditor(AppUnderTest app) =>
        app.Window.GetVisualDescendants().OfType<Control>().Select(c => c.DataContext).OfType<GoalEditorViewModel>().FirstOrDefault();
}
