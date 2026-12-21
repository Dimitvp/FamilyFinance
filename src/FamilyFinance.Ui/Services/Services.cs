using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Services;

public static class AppPaths
{
    public static string DataFolder
    {
        get
        {
            // A trial copy (the automatic tests, or docker/lab.ps1) runs in a folder of its own, never in the real one.
            var folder = TrialFolder
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FamilyFinance");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    /// <summary>FAMILYFINANCE_DATA_FOLDER: the folder of a trial copy of the app; null for the real one.</summary>
    public static string? TrialFolder => Environment.GetEnvironmentVariable("FAMILYFINANCE_DATA_FOLDER") is { Length: > 0 } given ? given : null;

    /// <summary>
    /// FAMILYFINANCE_ENVIRONMENT: the name of a test environment ("проба" for preview\preview.ps1, "лаборатория" for
    /// docker/lab.ps1); empty or "production" for the real app. A test environment looks unmistakably different.
    /// </summary>
    public static string? TestEnvironment => Environment.GetEnvironmentVariable("FAMILYFINANCE_ENVIRONMENT")?.Trim() is { Length: > 0 } name
        && !string.Equals(name, "production", StringComparison.OrdinalIgnoreCase) ? name : null;

    /// <summary>
    /// FAMILYFINANCE_READONLY_ATTACHMENTS: for a trial copy without sync, the real app's photos folder, where photos the
    /// copy lacks are read from (never written). Null for the real app.
    /// </summary>
    public static string? ReadOnlyAttachmentsFolder => TrialFolder is not null
        && Environment.GetEnvironmentVariable("FAMILYFINANCE_READONLY_ATTACHMENTS") is { Length: > 0 } given ? given : null;

    /// <summary>The sync server; FAMILYFINANCE_RELAY points a trial copy at a local one (docker/compose.yml).</summary>
    public static Uri RelayAddress => Environment.GetEnvironmentVariable("FAMILYFINANCE_RELAY") is { Length: > 0 } given
        ? new Uri(given)
        : new Uri("https://sync.svara.bg");

    public static string DatabaseFile => Path.Combine(DataFolder, "finance.db");

    /// <summary>The database key, locked to this Windows user (DPAPI).</summary>
    public static string DatabaseKeyFile => Path.Combine(DataFolder, "finance.key");

    /// <summary>The diary of errors and slow spots (Settings → Дневник).</summary>
    public static string LogFile => Path.Combine(DataFolder, "app.log");

    /// <summary>This computer's place in the family on the sync server, locked to this Windows user (DPAPI).</summary>
    public static string SyncIdentityFile => Path.Combine(DataFolder, "sync.identity");

    /// <summary>Photos of receipts and other attached files.</summary>
    public static string AttachmentsFolder => Path.Combine(DataFolder, "attachments");

    /// <summary>The last few daily price archives from kolkostruva.bg.</summary>
    public static string ShopPricesFolder => Path.Combine(DataFolder, "shop-prices");
    public static string BrochuresFolder => Path.Combine(DataFolder, "brochures");
}

/// <summary>Opens a file chosen by the user. Abstracted so view models stay testable without a window.</summary>
public interface IFilePicker
{
    Task<Stream?> OpenAsync(string title, string extension);

    /// <summary>Local paths of the files the user picked (empty when cancelled).</summary>
    Task<IReadOnlyList<string>> PickFilesAsync(string title, string typeName, IReadOnlyList<string> extensions);

    Task<string?> PickFolderAsync(string title);

    /// <summary>One file with its name and content, for imports that recognise the file by what's in it.</summary>
    Task<PickedFile?> PickFileAsync(string title, string typeName, IReadOnlyList<string> extensions);

    /// <summary>A stream to write the file the user named (null when cancelled).</summary>
    Task<Stream?> SaveAsync(string title, string suggestedName, string extension);
}

/// <summary>A file the user chose: its name (for messages and a first guess of the bank) and its bytes.</summary>
public sealed record PickedFile(string Name, byte[] Content);

/// <summary>Closes the app, e.g. so a restore can be applied on the next start.</summary>
public interface IAppLifetime
{
    void Shutdown();
}

internal sealed class AvaloniaAppLifetime : IAppLifetime
{
    public void Shutdown() =>
        (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
}

/// <summary>A message from start-up (e.g. how a restore went), shown once at the top of the window.</summary>
public sealed class StartupNotice(string? message)
{
    public string? Message { get; } = message;
}

/// <summary>The key the database was opened with; null when the database is not encrypted on this platform.</summary>
public sealed class DatabaseKeyInfo(FamilyFinance.Infrastructure.Persistence.Encryption.DatabaseKey? key)
{
    public bool IsEncrypted => key is not null;

    /// <summary>The <c>FFDB1-…</c> text to write down; shown only when asked for.</summary>
    public string? ToKitText() => key?.ToKitText();
}

/// <summary>The phone's camera, for a photo of a receipt straight into the entry.</summary>
public interface ICameraCapture
{
    bool IsAvailable { get; }

    /// <summary>The local path of the photo taken, or null when cancelled or there is no camera app.</summary>
    Task<string?> TakePhotoAsync();
}

/// <summary>Desktop: no camera button; photos come from files.</summary>
public sealed class NoCamera : ICameraCapture
{
    public bool IsAvailable => false;

    public Task<string?> TakePhotoAsync() => Task.FromResult<string?>(null);
}

/// <summary>Opens a file in the program the system uses for it (photo viewer, PDF reader).</summary>
public interface IFileLauncher
{
    void Open(string path);
}

/// <summary>Through the platform's launcher, so it works on the phone too; without a view (tests), through the shell.</summary>
internal sealed class AvaloniaFileLauncher(Func<TopLevel?> topLevel) : IFileLauncher
{
    public void Open(string path)
    {
        if (topLevel() is { } top)
        {
            _ = top.Launcher.LaunchFileInfoAsync(new FileInfo(path));
            return;
        }

        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }
}

/// <param name="topLevel">The window, or the phone's view, once it is on screen.</param>
internal sealed class AvaloniaFilePicker(Func<TopLevel?> topLevel) : IFilePicker
{
    private IStorageProvider Storage => (topLevel() ?? throw new InvalidOperationException("The app is not on screen yet.")).StorageProvider;

    public async Task<Stream?> OpenAsync(string title, string extension)
    {
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(extension) { Patterns = [$"*.{extension}"] }],
        });

        return files.Count == 0 ? null : await files[0].OpenReadAsync();
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(string title, string typeName, IReadOnlyList<string> extensions)
    {
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = extensions.Select(e => $"*{e}").ToList() }],
        });

        var paths = new List<string>();
        foreach (var file in files)
        {
            paths.Add(file.TryGetLocalPath() ?? await PickedCopies.SaveAsync(file.Name, file.OpenReadAsync));
            file.Dispose();
        }

        return paths;
    }

    public async Task<PickedFile?> PickFileAsync(string title, string typeName, IReadOnlyList<string> extensions)
    {
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = extensions.Select(e => $"*{e}").ToList() }],
        });

        if (files.Count == 0)
        {
            return null;
        }

        await using var stream = await files[0].OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return new PickedFile(files[0].Name, memory.ToArray());
    }

    public async Task<Stream?> SaveAsync(string title, string suggestedName, string extension)
    {
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(extension) { Patterns = [$"*.{extension}"] }],
            ShowOverwritePrompt = true,
        });

        return file is null ? null : await file.OpenWriteAsync();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await Storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }
}

/// <summary>
/// Runs work inside a fresh DI scope. View models are long-lived, but the DbContext must be short-lived,
/// so every load or import gets its own scope.
/// </summary>
public interface IScopeRunner
{
    /// <param name="caller">Filled in by the compiler; names the slow spot in the diary.</param>
    /// <param name="file">Filled in by the compiler.</param>
    Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> work, [System.Runtime.CompilerServices.CallerMemberName] string caller = "", [System.Runtime.CompilerServices.CallerFilePath] string file = "");

    /// <summary>
    /// Off the screen's thread, for work that touches no control (sync, prices, shop data). Written to the diary only
    /// when slower than <see cref="AppLog.SlowBackgroundWork"/>: nobody waits on it with a frozen screen.
    /// </summary>
    Task<T> RunInBackgroundAsync<T>(Func<IServiceProvider, Task<T>> work, [System.Runtime.CompilerServices.CallerMemberName] string caller = "", [System.Runtime.CompilerServices.CallerFilePath] string file = "");

    /// <summary>
    /// Off the screen's thread, for work that is long by nature and runs to a budget (putting photos on the server):
    /// never written as slow, only its errors.
    /// </summary>
    Task<T> RunLongInBackgroundAsync<T>(Func<IServiceProvider, Task<T>> work, [System.Runtime.CompilerServices.CallerMemberName] string caller = "", [System.Runtime.CompilerServices.CallerFilePath] string file = "");
}

/// <summary>One scope per piece of work; work slower than <see cref="AppLog.SlowWork"/> is written to the diary.</summary>
internal sealed class ScopeRunner(IServiceScopeFactory scopeFactory, AppLog log) : IScopeRunner
{
    /// <summary>No answer at all (offline, phone asleep, timeout) - not an error of the app or of the server.</summary>
    internal static bool IsOffline(Exception ex) =>
        ex is HttpRequestException { StatusCode: null } or TaskCanceledException { InnerException: TimeoutException };

    public Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> work, string caller = "", string file = "") =>
        TimedAsync(work, AppLog.SlowWork, caller, file);

    public Task<T> RunInBackgroundAsync<T>(Func<IServiceProvider, Task<T>> work, string caller = "", string file = "") =>
        Task.Run(() => TimedAsync(work, AppLog.SlowBackgroundWork, caller, file));

    public Task<T> RunLongInBackgroundAsync<T>(Func<IServiceProvider, Task<T>> work, string caller = "", string file = "") =>
        Task.Run(() => TimedAsync(work, TimeSpan.MaxValue, caller, file));

    private async Task<T> TimedAsync<T>(Func<IServiceProvider, Task<T>> work, TimeSpan slow, string caller, string file)
    {
        ArgumentNullException.ThrowIfNull(work);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            return await work(scope.ServiceProvider);
        }
        catch (Exception ex) when (IsOffline(ex))
        {
            log.Warn($"{Path.GetFileNameWithoutExtension(file)}.{caller}: няма връзка ({ex.Message})");
            throw;
        }
        catch (Domain.Common.DomainException)
        {
            throw; // a rule the person is told about on screen („Избери категория.“), not a fault of the app
        }
        catch (Exception ex)
        {
            log.Error($"{Path.GetFileNameWithoutExtension(file)}.{caller}", ex);
            throw;
        }
        finally
        {
            if (watch.Elapsed > slow)
            {
                log.Slow($"{Path.GetFileNameWithoutExtension(file)}.{caller}", watch.Elapsed);
            }
        }
    }
}

/// <summary>Copies text for pasting elsewhere (the diary, to send it).</summary>
public interface ITextClipboard
{
    Task CopyAsync(string text);
}

internal sealed class AvaloniaTextClipboard(Func<TopLevel?> topLevel) : ITextClipboard
{
    public async Task CopyAsync(string text)
    {
        if (topLevel()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }
}
