using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Export;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// Records of a chosen period to Excel or CSV: a month, a year, everything or any two dates. What the records are and
/// how they are written is up to the dialog that derives from it.
/// </summary>
public abstract partial class PeriodExportViewModel(IFilePicker filePicker, AppState state) : DialogViewModel
{
    private DateOnly _month = state.Month;

    /// <summary>The first day, or null for no limit.</summary>
    [ObservableProperty]
    private DateTime? _from;

    /// <summary>The last day, or null for no limit.</summary>
    [ObservableProperty]
    private DateTime? _to;

    /// <summary>One sentence under the title: what goes to the file.</summary>
    public abstract string Hint { get; }

    public string MonthText => Formats.MonthTitle(_month);

    public string YearText => YearTitle(_month.Year);

    public string PreviousYearText => YearTitle(_month.Year - 1);

    protected AppState State { get; } = state;

    /// <summary>What the file is called, before its period.</summary>
    protected abstract string FileName { get; }

    /// <summary>Shown when the period has no records.</summary>
    protected abstract string NothingFound { get; }

    /// <summary>Starts from the month shown on the page.</summary>
    public void InitializeFor(DateOnly month)
    {
        _month = month;
        OnPropertyChanged(nameof(MonthText));
        OnPropertyChanged(nameof(YearText));
        OnPropertyChanged(nameof(PreviousYearText));
        ChooseMonths(1);
    }

    /// <returns>How many records were written.</returns>
    protected abstract Task<int> WriteAsync(ExportPeriod period, ExportFormat format, Stream destination);

    /// <summary>The message after a file with <paramref name="count"/> records was saved.</summary>
    protected abstract string Saved(int count);

    protected void Choose(ExportPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        (From, To) = (period.From?.ToDateTime(TimeOnly.MinValue), period.To?.ToDateTime(TimeOnly.MinValue));
    }

    /// <summary>The month shown on the page and the ones before it, <paramref name="count"/> in all.</summary>
    [RelayCommand]
    private void ChooseMonths(int count) => Choose(ExportPeriod.Months(_month, count));

    /// <summary>The whole year of the month shown on the page.</summary>
    [RelayCommand]
    private void ChooseYear() => Choose(ExportPeriod.Year(_month.Year));

    [RelayCommand]
    private void ChoosePreviousYear() => Choose(ExportPeriod.Year(_month.Year - 1));

    [RelayCommand]
    private void ChooseAll() => Choose(ExportPeriod.All);

    [RelayCommand]
    private async Task ExportAsync(ExportFormat format)
    {
        Error = null;
        var period = new ExportPeriod(DayOf(From), DayOf(To));
        if (period.IsReversed)
        {
            Error = "Началната дата е след крайната.";
            return;
        }

        var extension = format.FileExtension();
        int count;
        try
        {
            await using var file = await filePicker.SaveAsync(Title, $"{FileName} {period.FileNamePart}.{extension}", extension);
            if (file is null)
            {
                return;
            }

            count = await WriteAsync(period, format, file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"Файлът не се записа: {ex.Message}";
            return;
        }

        if (count == 0)
        {
            Error = NothingFound;
            return;
        }

        Host?.Close();
        State.Announce(Saved(count));
    }

    private static DateOnly? DayOf(DateTime? date) => date is { } day ? DateOnly.FromDateTime(day) : null;

    private static string YearTitle(int year) => $"{year} г.";
}
