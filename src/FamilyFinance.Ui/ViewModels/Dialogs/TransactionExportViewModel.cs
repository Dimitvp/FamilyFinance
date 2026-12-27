using FamilyFinance.Application.Export;
using FamilyFinance.Application.Search;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// „Свали транзакциите“: the transactions of a chosen period to Excel or CSV. Opened from a search, it saves only what
/// the search finds, and starts from the search's own dates.
/// </summary>
public sealed class TransactionExportViewModel(IScoped<ITransactionExportService> transactions, IFilePicker filePicker, AppState state)
    : PeriodExportViewModel(filePicker, state)
{
    /// <summary>The search on screen, or null when the page shows a month.</summary>
    private TransactionSearch? _search;

    public override string Title => "Свали транзакциите";

    public override string Hint => _search is null
        ? "Всяка транзакция е на отделен ред, с датата, категорията, сумата и сметката си."
        : "Само намерените с търсенето и филтрите, всяка на отделен ред.";

    protected override string FileName => _search is null ? "Транзакции" : "Транзакции - търсене";

    protected override string NothingFound => "Няма транзакции за този период, файлът е празен.";

    /// <summary>Keeps to what <paramref name="search"/> finds, starting from its dates.</summary>
    public void LimitTo(TransactionSearch search)
    {
        ArgumentNullException.ThrowIfNull(search);
        _search = search;
        OnPropertyChanged(nameof(Hint));
        Choose(new ExportPeriod(search.From, search.To));
    }

    protected override Task<int> WriteAsync(ExportPeriod period, ExportFormat format, Stream destination)
    {
        var criteria = (_search ?? new TransactionSearch(State.Filter, [])) with { From = period.From, To = period.To };
        return transactions.RunInBackgroundAsync(service => service.ExportAsync(criteria, format, destination, CancellationToken.None));
    }

    protected override string Saved(int count) => count == 1 ? "Свалена е 1 транзакция." : $"Свалени са {count} транзакции.";
}
