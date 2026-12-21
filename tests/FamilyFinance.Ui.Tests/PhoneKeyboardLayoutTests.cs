using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// Typing on a phone (21.12.2026): a dialog scrolls as one, so the form is not squeezed into a strip between the title
/// and the buttons, and the bottom bar steps aside while the keyboard is open. On a computer dialogs stay as before.
/// </summary>
public sealed class PhoneKeyboardLayoutTests
{
    /// <summary>A phone screen with the keyboard taking its lower part.</summary>
    private static readonly Size PhoneWithKeyboard = new(AppUnderTest.Phone.Width, 480);

    [AvaloniaFact]
    public async Task OnAPhoneWithTheKeyboard_TheWholeDialogScrolls_NotAStripOfIt()
    {
        await using var app = await OpenNewEntryAsync(PhoneWithKeyboard);
        app.Snap("phone-keyboard-new-entry");

        var body = DialogBody(app);
        Assert.True(body.Extent.Height > body.Viewport.Height + 1, "the dialog should scroll as a whole");
        Assert.All(InnerScrolls(body), inner => Assert.True(inner.Extent.Height <= inner.Viewport.Height + 1,
            $"a scroll inside the dialog is squeezed: {inner.Viewport.Height:0} of {inner.Extent.Height:0} px shown"));
    }

    [AvaloniaFact]
    public async Task OnAPhoneWithTheKeyboard_SaveIsReachedByScrolling()
    {
        await using var app = await OpenNewEntryAsync(PhoneWithKeyboard);
        var body = DialogBody(app);

        body.ScrollToEnd();
        await AppUnderTest.SettleAsync();

        var save = app.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SaveButton");
        var bottom = save.TranslatePoint(new Point(0, save.Bounds.Height), app.Window)!.Value.Y;
        Assert.InRange(bottom, 0, PhoneWithKeyboard.Height);
    }

    [AvaloniaFact]
    public async Task OnAComputer_TheDialogItselfDoesNotScroll()
    {
        await using var app = await OpenNewEntryAsync(AppUnderTest.Computer);

        var body = DialogBody(app);
        Assert.True(body.Extent.Height <= body.Viewport.Height + 1, "on a computer only the form inside scrolls");
    }

    [AvaloniaFact]
    public async Task WhileTheKeyboardIsOpen_TheBottomBarStepsAside()
    {
        await using var app = await AppUnderTest.StartAsync(PhoneWithKeyboard);
        var shell = (Control)app.Window.Content!;
        var bottomBar = app.Window.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "BottomBar");
        Assert.True(bottomBar.IsEffectivelyVisible);

        shell.Classes.Add(KeyboardRoom.OpenClass);
        await AppUnderTest.SettleAsync();
        Assert.False(bottomBar.IsEffectivelyVisible);

        shell.Classes.Remove(KeyboardRoom.OpenClass);
        await AppUnderTest.SettleAsync();
        Assert.True(bottomBar.IsEffectivelyVisible);
    }

    private static async Task<AppUnderTest> OpenNewEntryAsync(Size size)
    {
        var app = await AppUnderTest.StartAsync(size);
        await app.OpenPageAsync("Транзакции");
        await app.ClickAsync("Нов запис");
        await AppUnderTest.WaitForAsync(() => app.Shell.Dialogs.IsOpen, "the new entry dialog");
        await AppUnderTest.SettleAsync();
        return app;
    }

    private static ScrollViewer DialogBody(AppUnderTest app) =>
        app.Window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "DialogBody");

    private static IEnumerable<ScrollViewer> InnerScrolls(ScrollViewer body) =>
        body.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible && s.Bounds.Height > 0);
}
