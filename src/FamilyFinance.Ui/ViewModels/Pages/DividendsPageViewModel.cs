using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Export;
using FamilyFinance.Application.Investments;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>„Дивиденти“: a year's dividends, what was kept abroad and the Bulgarian tax still due, with export.</summary>
public sealed partial class DividendsPageViewModel(AppState state, IScopeRunner scopes, IDialogHost dialogs, IFilePicker filePicker, Func<DividendEditorViewModel> newEditor)
    : PageViewModel(state)
{
    private bool _loading;

    [ObservableProperty]
    private int? _year;

    [ObservableProperty]
    private bool _hasDividends;

    [ObservableProperty]
    private string _gross = string.Empty;

    [ObservableProperty]
    private string _withheld = string.Empty;

    [ObservableProperty]
    private string _net = string.Empty;

    [ObservableProperty]
    private string _due = string.Empty;

    [ObservableProperty]
    private string _taxNote = string.Empty;

    [ObservableProperty]
    private bool _convertedAtTodaysRate;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private string? _missingRates;

    public override string Title => "Дивиденти";

    public ObservableCollection<int> Years { get; } = [];

    public ObservableCollection<DividendLine> Rows { get; } = [];

    public ObservableCollection<SymbolLine> BySymbol { get; } = [];

    public override async Task LoadAsync()
    {
        var year = Year ?? DateTime.Today.Year;
        var filter = State.Filter;
        var view = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<DividendService>().ListAsync(year, filter, CancellationToken.None));

        _loading = true;
        Years.Clear();
        foreach (var y in view.Years)
        {
            Years.Add(y);
        }

        Year = view.Year;
        _loading = false;

        Rows.Clear();
        foreach (var row in view.Rows)
        {
            Rows.Add(new DividendLine(row, DeleteAsync));
        }

        BySymbol.Clear();
        foreach (var total in view.BySymbol)
        {
            BySymbol.Add(new SymbolLine(total));
        }

        HasDividends = view.Rows.Count > 0;
        Gross = Formats.Money(view.GrossInBase);
        Withheld = Formats.Money(view.WithheldInBase);
        Net = Formats.Money(view.NetInBase);
        Due = Formats.Money(view.DueInBase);
        ConvertedAtTodaysRate = view.ConvertedAtTodaysRate;
        MissingRates = view.WithoutRate.Count == 0 ? null
            : $"Няма курс за {string.Join(", ", view.WithoutRate)} — тези дивиденти не са в сумите горе. Добави курса в Настройки → Валути.";
        TaxNote = $"Дивидент от чужбина се облага в България с {DividendTax.RatePercent:0} % окончателен данък върху брутната сума (чл. 38 и чл. 46 ЗДДФЛ). "
            + "Удържаният в чужбина данък се приспада за всеки дивидент поотделно, но не повече от българския (чл. 76 ЗДДФЛ) — надвзетото не се връща. "
            + $"Декларира се в Приложение № 8 към годишната декларация до 30 април {view.Year + 1} г. Спогодба за избягване на двойно облагане може да промени сметката — това е ориентир, не данъчен съвет.";
    }

    partial void OnYearChanged(int? value)
    {
        if (!_loading && value is not null)
        {
            _ = LoadAsync();
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = newEditor();
        await editor.InitializeAsync();
        dialogs.Show(editor);
    }

    [RelayCommand]
    private async Task ExportAsync(ExportFormat format)
    {
        var year = Year ?? DateTime.Today.Year;
        var extension = format == ExportFormat.Excel ? "xlsx" : "csv";
        await using var file = await filePicker.SaveAsync("Износ на дивидентите", $"Дивиденти {year}.{extension}", extension);
        if (file is null)
        {
            return;
        }

        var filter = State.Filter;
        var count = await scopes.RunAsync(sp => sp.GetRequiredService<DividendService>().ExportAsync(year, filter, format, file, CancellationToken.None));
        Message = $"Изнесени {count} дивидента.";
    }

    private async Task DeleteAsync(Guid id)
    {
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<DividendService>().DeleteAsync(id, CancellationToken.None);
            return true;
        });
        State.NotifyDataChanged();
    }
}

public sealed class DividendLine
{
    public DividendLine(DividendRow row, Func<Guid, Task> delete)
    {
        ArgumentNullException.ThrowIfNull(row);
        Date = row.PaidOn.ToString("dd.MM.yyyy", Formats.Bulgarian);
        Symbol = row.Symbol;
        Details = string.Join(" · ", new[] { row.Country, row.Account, row.Note }.Where(t => !string.IsNullOrEmpty(t)));
        Gross = Formats.Money(row.Gross, row.Currency);
        Withheld = row.WithheldAbroad == 0m ? "—" : Formats.Money(row.WithheldAbroad, row.Currency);
        Due = Formats.Money(row.Tax.DueInBulgaria, row.Currency);
        DeleteCommand = new AsyncRelayCommand(() => delete(row.Id));
    }

    public string Date { get; }

    public string Symbol { get; }

    public string Details { get; }

    public string Gross { get; }

    public string Withheld { get; }

    public string Due { get; }

    public IAsyncRelayCommand DeleteCommand { get; }
}

public sealed class SymbolLine(DividendSymbolTotal total)
{
    public string Symbol { get; } = total.Symbol;

    public string Payments { get; } = $"{total.Payments} {(total.Payments == 1 ? "плащане" : "плащания")}";

    public string Gross { get; } = Formats.Money(total.GrossInBase);

    public string Net { get; } = Formats.Money(total.NetInBase);
}
