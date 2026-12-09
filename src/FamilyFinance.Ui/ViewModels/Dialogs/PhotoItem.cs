using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Attachments;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// One photo or document in an editor: already stored (has a key) or just picked and saved together with the record.
/// </summary>
public sealed partial class PhotoItem : ObservableObject
{
    private const int ThumbnailWidth = 240;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    /// <summary>Clockwise turn shown: the photo's EXIF orientation plus the turn the user saved.</summary>
    [ObservableProperty]
    private int _rotation;

    private int _exifDegrees;
    private int _savedDegrees;

    private PhotoItem(string? key, string? path, bool fromReceipt, int savedDegrees, Action<PhotoItem> open, Action<PhotoItem> remove, Func<PhotoItem, Task<int>>? rotate)
    {
        Key = key;
        Path = path;
        FromReceipt = fromReceipt;
        _savedDegrees = savedDegrees;
        OpenCommand = new RelayCommand(() => open(this), () => Path is not null);
        RemoveCommand = new RelayCommand(() => remove(this));
        RotateCommand = new AsyncRelayCommand(async () =>
        {
            _savedDegrees = await rotate!(this);
            Rotation = (_exifDegrees + _savedDegrees) % 360;
        }, () => rotate is not null && Key is not null && !IsDocument);
    }

    public string? Key { get; }

    public string? Path { get; }

    public bool FromReceipt { get; }

    public bool IsPending => Key is null;

    public bool CanRemove => !FromReceipt;

    public bool IsMissing => Path is null;

    /// <summary>Why a stored file is not here, and whether it is on its way.</summary>
    [ObservableProperty]
    private string _missingText = "снимката е на друго устройство";

    public bool IsDocument => Path is not null && !AttachmentService.IsImage(Path);

    public string Caption => FromReceipt ? "от касовата бележка" : IsPending ? "нова" : string.Empty;

    public string Name => System.IO.Path.GetFileName(Path ?? Key ?? string.Empty);

    public IRelayCommand OpenCommand { get; }

    public IRelayCommand RemoveCommand { get; }

    /// <summary>Turns the preview a quarter clockwise and remembers it (stored photos only).</summary>
    public IAsyncRelayCommand RotateCommand { get; }

    public bool CanRotate => Key is not null && !IsDocument && !IsMissing;

    public static PhotoItem Stored(AttachmentItem item, Action<PhotoItem> open, Action<PhotoItem> remove, Func<PhotoItem, Task<int>> rotate) =>
        new(item.Key, item.Path, item.FromReceipt, item.Degrees, open, remove, rotate);

    public static PhotoItem Picked(string path, Action<PhotoItem> open, Action<PhotoItem> remove) =>
        new(null, path, fromReceipt: false, savedDegrees: 0, open, remove, rotate: null);

    /// <summary>Decodes a small preview off the UI thread; files that cannot be decoded (PDF, HEIC) keep the document icon.</summary>
    public async Task LoadThumbnailAsync()
    {
        if (Path is null || IsDocument)
        {
            return;
        }

        try
        {
            var (bitmap, rotation) = await Task.Run(() =>
            {
                using var stream = File.OpenRead(Path);
                var degrees = Services.ExifOrientation.RotationDegrees(stream);
                stream.Position = 0;
                return (Bitmap.DecodeToWidth(stream, ThumbnailWidth), degrees);
            });
            _exifDegrees = rotation;
            Rotation = (_exifDegrees + _savedDegrees) % 360;
            Thumbnail = bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            Thumbnail = null;
        }
    }
}
