using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FamilyFinance.Ui.Services;

/// <summary>
/// The on-screen keyboard covers the bottom of the app on a phone: a bottom margin as tall as the part it covers
/// shrinks the app above it, and the field being typed in is scrolled back into view. Only the margin changes, so the
/// system bars keep the room the phone gives them.
/// <para>
/// The margin must never outlive the keyboard. Leaving the app with the keyboard open (to look at another app) hides
/// the keyboard without a word to the app, and Android may give the app a new window on return: so the margin goes
/// when the app is left or moved, and on return it is set again from what the keyboard is doing then.
/// </para>
/// </summary>
public sealed class KeyboardRoom
{
    /// <summary>How long after "opened" or a return the phone is asked again whether the keyboard is really there.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(600);

    private readonly Control _root;
    private readonly Func<bool>? _shown;
    private readonly AppLog? _log;
    /// <summary>
    /// The class the root carries while the keyboard is open, so views can give up what is not needed for typing
    /// (the phone's bottom bar) and leave the room to the form.
    /// </summary>
    public const string OpenClass = "keyboard";

    private IKeyboard? _keyboard;
    private TopLevel? _top;

    private KeyboardRoom(Control root, Func<bool>? shown, AppLog? log) => (_root, _shown, _log) = (root, shown, log);

    /// <summary>Keeps <paramref name="root"/> above the keyboard for as long as the app runs.</summary>
    /// <param name="shown">The phone's own answer whether the keyboard is on the screen (<see cref="AppPlatform.KeyboardShown"/>).</param>
    /// <param name="whenBack">Hooks a call for each return of the app to the screen (<see cref="AppPlatform.WhenBack"/>).</param>
    public static KeyboardRoom Keep(Control root, Avalonia.Application? application, Func<bool>? shown = null, Action<Action>? whenBack = null, AppLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        var room = new KeyboardRoom(root, shown, log);
        root.AttachedToVisualTree += (_, _) =>
        {
            var top = TopLevel.GetTopLevel(root);
            room.Watch(top, top?.InputPane is { } pane ? new PaneKeyboard(pane) : null);
        };
        root.DetachedFromVisualTree += (_, _) => room.Watch(null, null);
        if (application?.TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime lifetime)
        {
            lifetime.Deactivated += (_, _) => room.Closed();
            lifetime.Activated += (_, _) => room.Back();
        }

        whenBack?.Invoke(room.Back);
        return room;
    }

    /// <summary>Follows the keyboard of this window (none: the app is not on the screen).</summary>
    public void Watch(TopLevel? top, IKeyboard? keyboard)
    {
        _keyboard?.Changed -= OnChanged;
        _top = top;
        _keyboard = keyboard;
        _keyboard?.Changed += OnChanged;
        Fit();
    }

    /// <summary>
    /// The app is on the screen again: fitted now and once more when the phone has settled, as the keyboard may
    /// have gone while the app was away without the app being told.
    /// </summary>
    public void Back()
    {
        Dispatcher.UIThread.Post(Fit, DispatcherPriority.Background);
        DispatcherTimer.RunOnce(Fit, Settle);
    }

    /// <summary>As the keyboard is now: room for it if it is open, none if not.</summary>
    public void Fit()
    {
        if (_shown?.Invoke() == false)
        {
            if (_root.Margin.Bottom > 0)
            {
                _log?.Info($"Клавиатурата я няма, а за нея бяха пазени {_root.Margin.Bottom:0} px - махнати");
            }

            Closed();
            return;
        }

        if (_keyboard?.Covering is { } keyboard)
        {
            Opened(keyboard);
        }
        else
        {
            Closed();
        }
    }

    public void Opened(Rect keyboard)
    {
        _root.Margin = new Thickness(0, 0, 0, CoveredHeight(keyboard));
        _root.Classes.Set(OpenClass, true);
    }

    public void Closed()
    {
        _root.Margin = default;
        _root.Classes.Set(OpenClass, false);
    }

    private void OnChanged(Rect? keyboard)
    {
        if (keyboard is not { } open)
        {
            Closed();
            return;
        }

        Opened(open);
        Dispatcher.UIThread.Post(() => (_top?.FocusManager?.GetFocusedElement() as Control)?.BringIntoView(), DispatcherPriority.Background);

        // "Opened" can come late, for a keyboard already gone: the phone is asked again once it has settled.
        DispatcherTimer.RunOnce(Fit, Settle);
    }

    /// <summary>How much of the space the app is given lies under the keyboard.</summary>
    private double CoveredHeight(Rect keyboard)
    {
        if (_top is null || keyboard.Height <= 0)
        {
            return 0;
        }

        var host = _root.GetVisualParent() ?? _top;
        var bottom = host.TranslatePoint(new Point(0, host.Bounds.Height), _top)?.Y ?? _top.Bounds.Height;
        return Math.Max(0, bottom - keyboard.Y);
    }

    /// <summary>The phone's keyboard as Avalonia reports it.</summary>
    private sealed class PaneKeyboard : IKeyboard
    {
        private readonly IInputPane _pane;
        private Action<Rect?>? _changed;

        public PaneKeyboard(IInputPane pane) => _pane = pane;

        public Rect? Covering => _pane.State == InputPaneState.Open ? _pane.OccludedRect : null;

        public event Action<Rect?>? Changed
        {
            add
            {
                if (_changed is null)
                {
                    _pane.StateChanged += OnStateChanged;
                }

                _changed += value;
            }

            remove
            {
                _changed -= value;
                if (_changed is null)
                {
                    _pane.StateChanged -= OnStateChanged;
                }
            }
        }

        private void OnStateChanged(object? sender, InputPaneStateEventArgs e) =>
            _changed?.Invoke(e.NewState == InputPaneState.Open ? e.EndRect : null);
    }
}

/// <summary>Where the on-screen keyboard is (null: closed), and when that changes.</summary>
public interface IKeyboard
{
    Rect? Covering { get; }

    event Action<Rect?>? Changed;
}
