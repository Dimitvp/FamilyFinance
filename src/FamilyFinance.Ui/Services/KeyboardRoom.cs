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
    private readonly Control _root;
    private IKeyboard? _keyboard;
    private TopLevel? _top;

    private KeyboardRoom(Control root) => _root = root;

    /// <summary>Keeps <paramref name="root"/> above the keyboard for as long as the app runs.</summary>
    public static KeyboardRoom Keep(Control root, Avalonia.Application? application)
    {
        ArgumentNullException.ThrowIfNull(root);
        var room = new KeyboardRoom(root);
        root.AttachedToVisualTree += (_, _) =>
        {
            var top = TopLevel.GetTopLevel(root);
            room.Watch(top, top?.InputPane is { } pane ? new PaneKeyboard(pane) : null);
        };
        root.DetachedFromVisualTree += (_, _) => room.Watch(null, null);
        if (application?.TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime lifetime)
        {
            lifetime.Deactivated += (_, _) => room.Closed();
            lifetime.Activated += (_, _) => Dispatcher.UIThread.Post(room.Fit, DispatcherPriority.Background);
        }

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

    /// <summary>As the keyboard is now: room for it if it is open, none if not.</summary>
    public void Fit()
    {
        if (_keyboard?.Covering is { } keyboard)
        {
            Opened(keyboard);
        }
        else
        {
            Closed();
        }
    }

    public void Opened(Rect keyboard) => _root.Margin = new Thickness(0, 0, 0, CoveredHeight(keyboard));

    public void Closed() => _root.Margin = default;

    private void OnChanged(Rect? keyboard)
    {
        if (keyboard is not { } open)
        {
            Closed();
            return;
        }

        Opened(open);
        Dispatcher.UIThread.Post(() => (_top?.FocusManager?.GetFocusedElement() as Control)?.BringIntoView(), DispatcherPriority.Background);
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
