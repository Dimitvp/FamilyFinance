using Avalonia.Data.Converters;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

public static class DateConverters
{
    /// <summary>CalendarDatePicker works with DateTime; the view model keeps DateTimeOffset.</summary>
    public static readonly IValueConverter OffsetToDate = new FuncValueConverter<DateTimeOffset?, DateTime?>(
        offset => offset?.DateTime,
        date => date is { } d ? new DateTimeOffset(d) : null);

    public static readonly IValueConverter FromLabel = new FuncValueConverter<bool, string>(isTransfer => isTransfer ? "От сметка" : "Сметка");
}
