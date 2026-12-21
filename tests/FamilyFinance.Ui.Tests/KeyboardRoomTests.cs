using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// Typing a payment on the phone, a look at another app, back: the app must fill the screen again, not stay squeezed
/// above a keyboard that is no longer there (13.12.2026).
/// </summary>
public sealed class KeyboardRoomTests
{
    private static readonly Rect Keyboard = new(0, 500, 412, 360);

    [AvaloniaFact]
    public void TheKeyboard_MakesRoom_AndClosingItGivesTheRoomBack()
    {
        var (window, root, room, pane) = Phone();

        pane.Open(Keyboard);
        room.Fit();
        Assert.Equal(360, root.Margin.Bottom);
        Assert.Contains(KeyboardRoom.OpenClass, root.Classes);

        pane.Close();
        room.Fit();
        Assert.Equal(0, root.Margin.Bottom);
        Assert.DoesNotContain(KeyboardRoom.OpenClass, root.Classes);
        window.Close();
    }

    [AvaloniaFact]
    public void LeavingTheApp_WithTheKeyboardOpen_LeavesNoRoomForIt()
    {
        var (window, root, room, pane) = Phone();
        pane.Open(Keyboard);
        room.Fit();

        room.Closed();             // the app is left (Deactivated); Android hides the keyboard and says nothing
        pane.Close();
        room.Fit();                // back (Activated)

        Assert.Equal(0, root.Margin.Bottom);
        window.Close();
    }

    [AvaloniaFact]
    public void ANewWindowOnReturn_StartsFromTheKeyboardItHas()
    {
        var (window, root, room, pane) = Phone();
        pane.Open(Keyboard);
        room.Fit();

        room.Watch(null, null);          // the old window goes
        Assert.Equal(0, root.Margin.Bottom);
        room.Watch(window, new FakePane()); // the new one, its keyboard closed

        Assert.Equal(0, root.Margin.Bottom);
        Assert.Equal(0, pane.Listeners);    // the old keyboard is no longer listened to
        window.Close();
    }

    [AvaloniaFact]
    public void BackInTheApp_AKeyboardThatAvaloniaStillThinksOpen_ButThePhoneSaysGone_GetsNoRoom()
    {
        var phoneSaysShown = true;
        var (window, root, room, pane) = Phone(() => phoneSaysShown);
        pane.Open(Keyboard);
        room.Fit();
        Assert.Equal(360, root.Margin.Bottom);

        phoneSaysShown = false;    // left with the keyboard open, back: the keyboard is gone, Avalonia was not told
        room.Fit();

        Assert.Equal(0, root.Margin.Bottom);
        window.Close();
    }

    private static (Window Window, Border Root, KeyboardRoom Room, FakePane Pane) Phone(Func<bool>? shown = null)
    {
        var root = new Border();
        var window = new Window { Width = 412, Height = 860, Content = root };
        window.Show();
        var room = KeyboardRoom.Keep(root, null, shown);
        var pane = new FakePane();
        room.Watch(window, pane);
        return (window, root, room, pane);
    }

    private sealed class FakePane : IKeyboard
    {
        private Action<Rect?>? _changed;

        public Rect? Covering { get; private set; }

        public int Listeners => _changed?.GetInvocationList().Length ?? 0;

        public event Action<Rect?>? Changed
        {
            add => _changed += value;
            remove => _changed -= value;
        }

        public void Open(Rect rect) => Covering = rect;

        public void Close() => Covering = null;
    }
}
