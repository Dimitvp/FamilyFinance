using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels;

public abstract class ViewModelBase : ObservableObject;

/// <summary>
/// State shared by all pages: the selected month and whose money is shown.
/// Pages subscribe to <see cref="Changed"/> and reload, so switching the member filter updates everything.
/// </summary>
public sealed partial class AppState : ViewModelBase
{
    [ObservableProperty]
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty]
    private OwnerFilter _filter = OwnerFilter.Everyone;

    public event EventHandler? Changed;

    /// <summary>Raised after data was written (add, edit, delete, import).</summary>
    public event EventHandler? DataChanged;

    public string MonthTitle => Formats.MonthTitle(Month);

    public void NotifyDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>A message for the banner at the top of the window (e.g. where a backup was saved).</summary>
    public event EventHandler<string>? Announced;

    public void Announce(string message) => Announced?.Invoke(this, message);

    partial void OnMonthChanged(DateOnly value)
    {
        OnPropertyChanged(nameof(MonthTitle));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnFilterChanged(OwnerFilter value) => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>Base for pages: the page on screen reloads when month, filter or data change.</summary>
public abstract partial class PageViewModel : ViewModelBase
{
    protected PageViewModel(AppState state)
    {
        State = state;
        State.Changed += async (_, _) => await ReloadIfOnScreenAsync();
        State.DataChanged += async (_, _) => await ReloadIfOnScreenAsync();
    }

    public AppState State { get; }

    /// <summary>
    /// Set by the shell. The pages not on screen do not reload on every change (a sync, the member filter at start):
    /// on a phone that was all twenty pages at once and froze the screen for seconds. The shell loads a page each time it
    /// is opened, so it is never shown stale.
    /// </summary>
    public bool IsOnScreen { get; set; } = true;

    private Task ReloadIfOnScreenAsync() => IsOnScreen ? LoadAsync() : Task.CompletedTask;

    public abstract string Title { get; }

    public abstract Task LoadAsync();

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void PreviousMonth() => State.Month = State.Month.AddMonths(-1);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void NextMonth() => State.Month = State.Month.AddMonths(1);
}

/// <summary>Shows dialogs as an overlay inside the window (works the same on Android, no extra windows).</summary>
public interface IDialogHost
{
    void Show(DialogViewModel dialog);

    void Close();
}

public abstract partial class DialogViewModel : ViewModelBase
{
    [ObservableProperty]
    private string? _error;

    public IDialogHost? Host { get; set; }

    public abstract string Title { get; }

    /// <summary>Overlay width; editors with tables ask for more room.</summary>
    public virtual double Width => 620;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    protected void Cancel() => Host?.Close();
}
