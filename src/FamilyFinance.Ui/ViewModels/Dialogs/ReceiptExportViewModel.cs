using FamilyFinance.Application.Export;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>„Свали бележките“: the receipts of a chosen period, with their products, to Excel or CSV.</summary>
public sealed class ReceiptExportViewModel(IScoped<IReceiptExportService> receipts, IFilePicker filePicker, AppState state)
    : PeriodExportViewModel(filePicker, state)
{
    public override string Title => "Свали бележките";

    public override string Hint => "Всеки продукт от бележките е на отделен ред, с магазина, датата и цената си.";

    protected override string FileName => "Бележки";

    protected override string NothingFound => "Няма бележки за този период, файлът е празен.";

    protected override Task<int> WriteAsync(ExportPeriod period, ExportFormat format, Stream destination) =>
        receipts.RunInBackgroundAsync(service => service.ExportAsync(period, State.Filter, format, destination, CancellationToken.None));

    protected override string Saved(int count) => count == 1 ? "Свалена е 1 бележка." : $"Свалени са {count} бележки.";
}
