namespace FamilyFinance.Ui.Services;

/// <summary>Runs the work once the person has stopped typing, not on every key.</summary>
internal sealed class Debouncer(TimeProvider time, Action work)
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(300);
    private int _version;

    public async Task RunLaterAsync()
    {
        var version = ++_version;
        await Task.Delay(Pause, time);
        if (version == _version)
        {
            work(); // only the last edit within the pause runs it
        }
    }
}
