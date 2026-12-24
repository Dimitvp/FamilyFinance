namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>A clock on which waits end only when the test says so.</summary>
internal sealed class ManualClock : TimeProvider
{
    private readonly List<Action> _waits = [];

    public void LetThePausePass()
    {
        var ended = _waits.ToList();
        _waits.Clear();
        ended.ForEach(end => end());
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        _waits.Add(() => callback(state));
        return new Wait();
    }

    private sealed class Wait : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
