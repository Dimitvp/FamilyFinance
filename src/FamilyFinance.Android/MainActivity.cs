using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Avalonia.Android;

namespace FamilyFinance.Android;

[Activity(
    Label = "Семейни финанси",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>The activity on screen, for starting the camera app.</summary>
    public static MainActivity? Current { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Current = this;
        base.OnCreate(savedInstanceState);
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Current, this))
        {
            Current = null;
        }

        base.OnDestroy();
    }

    /// <summary>Raised each time the app's window has the focus again (back from another app, the screen on again).</summary>
    public static event Action? Back;

    /// <summary>Whether the on-screen keyboard is really on the screen, as the phone itself says.</summary>
    public static bool KeyboardShown()
    {
        var view = Current?.Window?.DecorView;
        var insets = view is null ? null : AndroidX.Core.View.ViewCompat.GetRootWindowInsets(view);
        return insets?.IsVisible(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()) ?? false;
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
        {
            Back?.Invoke();
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (!AndroidCamera.OnActivityResult(requestCode, resultCode))
        {
            base.OnActivityResult(requestCode, resultCode, data);
        }
    }
}
