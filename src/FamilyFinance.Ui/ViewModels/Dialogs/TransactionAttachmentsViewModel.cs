using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Attachments;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// Photos of receipts and other documents of one transaction. Files are picked or taken here; adding and removing
/// them is applied when the transaction is saved (<see cref="PendingPaths"/>, <see cref="RemovedKeys"/>).
/// </summary>
public sealed partial class TransactionAttachmentsViewModel(IScopeRunner scopes, IFilePicker filePicker, IFileLauncher launcher, ICameraCapture camera) : ObservableObject
{
    private static readonly string[] AttachableExtensions = [".jpg", ".jpeg", ".png", ".webp", ".heic", ".bmp", ".pdf"];

    private readonly List<string> _removedKeys = [];

    /// <summary>A file could not be opened; the message says why.</summary>
    public event EventHandler<string>? Failed;

    public ObservableCollection<PhotoItem> Photos { get; } = [];

    public bool HasPhotos => Photos.Count > 0;

    /// <summary>Only where there is a camera (the phone).</summary>
    public bool CanTakePhoto => camera.IsAvailable;

    /// <summary>Stored files taken off, to be detached on save.</summary>
    public IReadOnlyList<string> RemovedKeys => [.. _removedKeys];

    /// <summary>Files picked or taken, to be attached on save.</summary>
    public IReadOnlyList<string> PendingPaths => [.. Photos.Where(p => p.IsPending).Select(p => p.Path!)];

    /// <summary>The files of a saved transaction; those still on another device of the family are fetched meanwhile.</summary>
    public async Task LoadAsync(Guid transactionId)
    {
        var attachments = await scopes.RunAsync(sp => sp.GetRequiredService<AttachmentService>().ListAsync(transactionId, CancellationToken.None));
        foreach (var item in attachments)
        {
            Add(PhotoItem.Stored(item, Open, Remove, RotateAsync));
        }

        _ = BringMissingAsync(transactionId);
    }

    [RelayCommand]
    private async Task AddPhotosAsync()
    {
        var files = await filePicker.PickFilesAsync("Снимка на касова бележка или документ", "Снимки и PDF", AttachableExtensions);
        foreach (var file in files)
        {
            Add(PhotoItem.Picked(file, Open, Remove));
        }
    }

    [RelayCommand]
    private async Task TakePhotoAsync()
    {
        if (await camera.TakePhotoAsync() is { } path)
        {
            Add(PhotoItem.Picked(path, Open, Remove));
        }
    }

    private void Add(PhotoItem photo)
    {
        Photos.Add(photo);
        OnPropertyChanged(nameof(HasPhotos));
        _ = photo.LoadThumbnailAsync();
    }

    /// <summary>
    /// Photos taken on another device of the family come from the sync server the first time they are shown; the
    /// editor stays usable meanwhile and each photo appears when it arrives.
    /// </summary>
    private async Task BringMissingAsync(Guid transactionId)
    {
        var missing = Photos.Where(p => p is { IsMissing: true, Key: not null }).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        if (!await scopes.RunAsync(sp => Task.FromResult(sp.GetRequiredService<IAttachmentCopies>().IsAvailable)))
        {
            missing.ForEach(p => p.MissingText = "снимката е на друго устройство - включи синхронизацията (Настройки), за да дойде тук");
            return;
        }

        missing.ForEach(p => p.MissingText = "изтегля се от другото устройство…");
        try
        {
            var keys = missing.Select(p => p.Key!).ToList();
            var here = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<IAttachmentCopies>().FetchAsync(keys, CancellationToken.None));
            var fresh = (await scopes.RunAsync(sp => sp.GetRequiredService<AttachmentService>().ListAsync(transactionId, CancellationToken.None))).ToDictionary(i => i.Key);
            foreach (var photo in missing)
            {
                var index = Photos.IndexOf(photo);
                if (index >= 0 && here.Contains(photo.Key!) && fresh.TryGetValue(photo.Key!, out var item))
                {
                    var arrived = PhotoItem.Stored(item, Open, Remove, RotateAsync);
                    Photos[index] = arrived;
                    _ = arrived.LoadThumbnailAsync();
                }
                else
                {
                    photo.MissingText = "още не е качена от устройството, където е - ще дойде, когато то се синхронизира";
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or Application.Sync.SyncServerException)
        {
            missing.ForEach(p => p.MissingText = AppPaths.TestEnvironment is null
                ? "не успях да я изтегля - провери връзката и отвори записа пак"
                : "тестовата версия не синхронизира: отвори записа веднъж в истинското приложение и снимката ще се появи и тук");
        }
    }

    private void Open(PhotoItem photo)
    {
        if (photo.Path is null)
        {
            return;
        }

        try
        {
            launcher.Open(photo.Path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Failed?.Invoke(this, $"Файлът не можа да се отвори: {ex.Message}");
        }
    }

    private Task<int> RotateAsync(PhotoItem photo) =>
        scopes.RunAsync(sp => sp.GetRequiredService<AttachmentService>().RotateAsync(photo.Key!, CancellationToken.None));

    private void Remove(PhotoItem photo)
    {
        if (photo.Key is { } key)
        {
            _removedKeys.Add(key);
        }

        Photos.Remove(photo);
        OnPropertyChanged(nameof(HasPhotos));
    }
}
