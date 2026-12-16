using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Runs the work at once, on the calling thread: no dispatcher, so a plain test never touches Avalonia's.</summary>
internal sealed class InlineUiThread : IUiThread
{
    public void Post(Action action) => action();

    public Task InvokeAsync(Func<Task> work) => work();

    public Task AfterLayoutAsync() => Task.CompletedTask;
}
