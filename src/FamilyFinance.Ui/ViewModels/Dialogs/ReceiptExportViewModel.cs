using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Export;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>„Свали бележките“: the receipts of a chosen period, with their products, to Excel or CSV.</summary>
public sealed partial class ReceiptExportViewModel(IScoped<IReceiptExportService> receipts, IFilePicker filePicker, AppState state) : DialogViewModel
{
    private DateOnly _month = state.Month;

    /// <summary>The first day, or null for no limit.</summary>
    [ObservableProperty]
    private DateTime? _from;

    /// <summary>The last day, or null for no limit.</summary>
    [ObservableProperty]
    private DateTime? _to;

    public override string Title => "Свали бележките";

    public string MonthText => Visuals.Formats.MonthTitle(_month);

    /// <summary>Starts from the month shown on the page.</summary>
    public void InitializeFor(DateOnly month)
    {
        _month = month;
        OnPropertyChanged(nameof(MonthText));
        ChooseMonths(1);
    }

    /// <summary>The month shown on the page and the ones before it, <paramref name="count"/> in all.</summary>
    [RelayCommand]
    private void ChooseMonths(int count)
    {
        From = _month.AddMonths(1 - count).ToDateTime(TimeOnly.MinValue);
        To = _month.AddMonths(1).AddDays(-1).ToDateTime(TimeOnly.MinValue);
    }

    [RelayCommand]
    private void ChooseAll() => (From, To) = (null, null);

    [RelayCommand]
    private async Task ExportAsync(ExportFormat format)
    {
        Error = null;
        var period = new ExportPeriod(DayOf(From), DayOf(To));
        if (period.From > period.To)
        {
            Error = "Началната дата е след крайната.";
            return;
        }

        var extension = format.FileExtension();
        int count;
        try
        {
            await using var file = await filePicker.SaveAsync("Сваляне на бележките", $"{FileName(period)}.{extension}", extension);
            if (file is null)
            {
                return;
            }

            count = await receipts.RunAsync(service => service.ExportAsync(period, state.Filter, format, file, CancellationToken.None));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"Файлът не се записа: {ex.Message}";
            return;
        }

        if (count == 0)
        {
            Error = "Няма бележки за този период, файлът е празен.";
            return;
        }

        Host?.Close();
        state.Announce(count == 1 ? "Свалена е 1 бележка." : $"Свалени са {count} бележки.");
    }

    private static DateOnly? DayOf(DateTime? date) => date is { } day ? DateOnly.FromDateTime(day) : null;

    private static string FileName(ExportPeriod period) => period switch
    {
        (null, null) => "Бележки - всички",
        ({ } first, null) => $"Бележки от {first:yyyy-MM-dd}",
        (null, { } last) => $"Бележки до {last:yyyy-MM-dd}",
        ({ } first, { } last) => $"Бележки {first:yyyy-MM-dd} до {last:yyyy-MM-dd}",
    };
}
