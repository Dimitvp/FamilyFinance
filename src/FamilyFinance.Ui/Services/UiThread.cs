using Avalonia.Threading;

namespace FamilyFinance.Ui.Services;

/// <summary>
/// The screen's thread, for work that comes back to it from elsewhere (a timer, a download, a line in the diary).
/// View models take this instead of the static <see cref="Dispatcher.UIThread"/>: that getter, read from a background
/// thread at a moment when no screen's thread is set (between two headless UI tests), makes that background thread the
/// screen's thread, and the next test then fails to start („a different thread owns it“). This one is bound once, on
/// the screen's thread, to the dispatcher it was given, so any thread may use it, and a test can run the work inline.
/// </summary>
public interface IUiThread
{
    /// <summary>Runs <paramref name="action"/> on the screen's thread later and returns at once.</summary>
    void Post(Action action);

    /// <summary>Runs <paramref name="work"/> on the screen's thread and completes when it does.</summary>
    Task InvokeAsync(Func<Task> work);

    /// <summary>Completes once the screen's thread has done the more urgent work before it (layout, drawing).</summary>
    Task AfterLayoutAsync();
}

/// <summary>The screen's thread of the running app: the dispatcher it was created with, never looked up again.</summary>
public sealed class AvaloniaUiThread(Dispatcher dispatcher) : IUiThread
{
    public void Post(Action action) => dispatcher.Post(action);

    public Task InvokeAsync(Func<Task> work) => dispatcher.InvokeAsync(work);

    public Task AfterLayoutAsync() => dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background).GetTask();
}
