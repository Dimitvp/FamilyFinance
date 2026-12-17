using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;

namespace FamilyFinance.Ui.Services;

/// <summary>
/// A short diary of errors and slow spots, kept on the device (<c>app.log</c>, at most about half a megabyte) and
/// shown in Settings → Дневник, so a problem on the phone can be copied and sent. Nothing leaves the device by itself,
/// and no amounts, names or notes are written - only what failed or was slow, and where in the code.
/// </summary>
public sealed class AppLog
{
    public static readonly TimeSpan SlowWork = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan SlowBackgroundWork = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Stall = TimeSpan.FromMilliseconds(700);
    private const long MaxBytes = 512 * 1024;
    private readonly Lock _gate = new();
    private readonly string _file;
    private volatile MarkEntry? _lastMark; // set on the screen's thread, read by the stall watcher

    public AppLog(string file)
    {
        _file = file;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    }

    /// <summary>Raised after a line is written (on the writing thread).</summary>
    public event EventHandler? Written;

    /// <summary>
    /// While the app is in the background the screen's thread may be held by the system: a wait then is not the app's
    /// lag, so it is not written.
    /// </summary>
    public bool IsPaused { get; set; }

    /// <summary>
    /// What the person just did (a page or a window opened or closed). Not written by itself: it is added to the next
    /// "Екранът не отговаряше", so a freeze says what it followed. Only names from the code, never data.
    /// </summary>
    public void Mark(string what) => _lastMark = new MarkEntry(what, Stopwatch.GetTimestamp());

    public void Info(string message) => Write("INFO", message);

    /// <summary>Expected trouble, one line without a stack: no internet, the phone asleep.</summary>
    public void Warn(string message) => Write("WARN", message);

    public void Slow(string what, TimeSpan took) => Write("SLOW", $"{what}: {took.TotalMilliseconds:0} ms");

    /// <summary>The error with the causes inside it ("See the inner exception" says nothing on its own) and where it happened.</summary>
    public void Error(string what, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var causes = new System.Text.StringBuilder();
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            causes.Append(Environment.NewLine).Append("  ← ").Append(inner.GetType().Name).Append(": ").Append(inner.Message);
        }

        Write("ERROR", $"{what}: {exception.GetType().Name}: {exception.Message}{causes}{Environment.NewLine}{exception.StackTrace}");
    }

    public string Read()
    {
        lock (_gate)
        {
            return File.Exists(_file) ? File.ReadAllText(_file) : string.Empty;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            File.Delete(_file);
        }

        Written?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Errors nobody caught, anywhere, are written down. On the screen's thread the app then shows them and goes on (App.Show).</summary>
    public void WatchUnhandled()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Error("Необработена грешка", e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject?.ToString()));
        TaskScheduler.UnobservedTaskException += (_, e) => Error("Необработена грешка в задача", e.Exception);
        Dispatcher.UIThread.UnhandledException += (_, e) => Error("Необработена грешка в интерфейса", e.Exception);
    }

    /// <summary>Notes every time the screen stopped answering for longer than <see cref="Stall"/>: the felt "lag".</summary>
    /// <remarks>
    /// Started once the first screen is up: drawing it the first time is measured on its own. The watcher asks the
    /// <paramref name="screen"/> it was given, never the static <see cref="Dispatcher.UIThread"/>: read from its
    /// background thread, that would make the watcher's thread the screen's when none is set (see <see cref="IUiThread"/>).
    /// </remarks>
    public void WatchStalls(Dispatcher screen, CancellationToken cancellationToken) => _ = Task.Run(async () =>
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            var waited = Stopwatch.StartNew();
            await screen.InvokeAsync(() => { }, DispatcherPriority.Input);
            if (waited.Elapsed > Stall && !IsPaused)
            {
                Slow("Екранът не отговаряше" + AfterMark(), waited.Elapsed);
            }
        }
    }, cancellationToken);

    /// <summary>" (след: страница „Транзакции“, преди 1,2 s)" when something was done in the last half minute.</summary>
    private string AfterMark()
    {
        if (_lastMark is not { } mark)
        {
            return string.Empty;
        }

        var ago = Stopwatch.GetElapsedTime(mark.At);
        return ago > TimeSpan.FromSeconds(30)
            ? string.Empty
            : string.Create(CultureInfo.GetCultureInfo("bg-BG"), $" (след: {mark.What}, преди {ago.TotalSeconds:0.0} s)");
    }

    private sealed record MarkEntry(string What, long At);

    private void Write(string level, string message)
    {
        var line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} {level} {message}{Environment.NewLine}";
        try
        {
            lock (_gate)
            {
                File.AppendAllText(_file, line);
                if (new FileInfo(_file).Length > MaxBytes)
                {
                    var text = File.ReadAllText(_file);
                    File.WriteAllText(_file, text[(text.Length / 2)..]); // keep the newer half
                }
            }
        }
        catch (IOException)
        {
            return; // the diary must never be the thing that breaks the app
        }

        Written?.Invoke(this, EventArgs.Empty);
    }
}
