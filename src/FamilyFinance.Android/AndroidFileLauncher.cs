using Android.Content;
using Android.Webkit;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Android;

/// <summary>
/// Opens an attachment in the phone's viewer (gallery, PDF reader) through <see cref="CameraFileProvider"/>: Android
/// does not let an app hand its own files to another app by path.
/// </summary>
internal sealed class AndroidFileLauncher : IFileLauncher
{
    public void Open(string path)
    {
        var activity = MainActivity.Current ?? throw new InvalidOperationException("The app is not on screen.");
        global::Android.Net.Uri uri;
        try
        {
            uri = AndroidX.Core.Content.FileProvider.GetUriForFile(activity, CameraFileProvider.Authority(activity), new Java.IO.File(path))!;
        }
        catch (Java.Lang.IllegalArgumentException ex)
        {
            throw new InvalidOperationException("Файлът е извън папките, които приложението може да покаже.", ex);
        }

        var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var type = MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension) ?? "*/*";
        var view = new Intent(Intent.ActionView);
        view.SetDataAndType(uri, type);
        view.AddFlags(ActivityFlags.GrantReadUriPermission);
        try
        {
            activity.StartActivity(Intent.CreateChooser(view, "Отвори с"));
        }
        catch (ActivityNotFoundException ex)
        {
            throw new InvalidOperationException("Няма приложение, което да отвори този файл.", ex);
        }
    }
}
