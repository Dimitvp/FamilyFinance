using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// Work from a background thread reaches the screen's thread it was bound to, without looking the screen's thread up
/// again: such a lookup between two headless tests made the background thread the screen's, and the next test failed.
/// </summary>
public sealed class UiThreadTests
{
    [AvaloniaFact]
    public async Task Post_FromABackgroundThread_RunsOnTheScreensThread()
    {
        var screen = Dispatcher.UIThread;
        var ui = new AvaloniaUiThread(screen);
        var ranOnScreen = false;

        await Task.Run(() => ui.Post(() => ranOnScreen = screen.CheckAccess()));
        await AppUnderTest.WaitForAsync(() => ranOnScreen, "работата да мине на екранната нишка");
    }

    [AvaloniaFact]
    public async Task InvokeAsync_FromABackgroundThread_RunsOnTheScreensThread_AndCompletesWithIt()
    {
        var screen = Dispatcher.UIThread;
        var ui = new AvaloniaUiThread(screen);
        var ranOnScreen = false;

        await Task.Run(() => ui.InvokeAsync(() =>
        {
            ranOnScreen = screen.CheckAccess();
            return Task.CompletedTask;
        }));

        Assert.True(ranOnScreen);
    }
}
