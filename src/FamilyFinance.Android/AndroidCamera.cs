using Android.App;
using Android.Content;
using Android.Provider;
using Android.Runtime;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Android;

/// <summary>
/// The phone's own camera app (no camera permission needed): it writes the photo into this app's cache through
/// <see cref="CameraFileProvider"/>, and the entry attaches it like a picked file.
/// </summary>
internal sealed class AndroidCamera : ICameraCapture
{
    private const int RequestCode = 4711;
    private static TaskCompletionSource<bool>? _pending;

    public bool IsAvailable => true;

    public async Task<string?> TakePhotoAsync()
    {
        if (MainActivity.Current is not { } activity)
        {
            return null;
        }

        var folder = Path.Combine(activity.CacheDir!.AbsolutePath, "camera");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"bon-{DateTime.Now:yyyyMMdd-HHmmss}.jpg");
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(activity, CameraFileProvider.Authority(activity), new Java.IO.File(path));
        var intent = new Intent(MediaStore.ActionImageCapture);
        intent.PutExtra(MediaStore.ExtraOutput, uri);
        intent.AddFlags(ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantReadUriPermission);

        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending?.TrySetResult(false);
        _pending = pending;
        try
        {
            activity.StartActivityForResult(intent, RequestCode);
        }
        catch (ActivityNotFoundException)
        {
            return null;
        }

        var taken = await pending.Task.ConfigureAwait(true);
        return taken && File.Exists(path) && new FileInfo(path).Length > 0 ? path : null;
    }

    /// <summary>From <see cref="MainActivity"/> when the camera app returns.</summary>
    public static bool OnActivityResult(int requestCode, Result resultCode)
    {
        if (requestCode != RequestCode)
        {
            return false;
        }

        _pending?.TrySetResult(resultCode == Result.Ok);
        return true;
    }
}

/// <summary>
/// Our own provider class (camera photos in, attachments out to a viewer), so it cannot clash with one a library
/// declares for <c>androidx.core.content.FileProvider</c>.
/// </summary>
[Register("bg.svara.familyfinance.CameraFileProvider")]
public sealed class CameraFileProvider : AndroidX.Core.Content.FileProvider
{
    public static string Authority(Context context) => context.PackageName + ".camera";
}
