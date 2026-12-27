using FamilyFinance.Application.Export;
using FamilyFinance.Application.Search;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Свали транзакциите“: a month, a year or everything in one file, and only what a search finds.</summary>
public sealed class TransactionExportViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeTransactionExportService _service = new() { Count = 640 };
    private readonly FakeFilePicker _files = new();
    private readonly FakeDialogHost _host = new();
    private readonly List<string> _announced = [];
    private readonly TransactionExportViewModel _dialog;

    public TransactionExportViewModelTests()
    {
        _state.Announced += (_, message) => _announced.Add(message);
        _dialog = new TransactionExportViewModel(new InlineScoped<ITransactionExportService>(_service), _files, _state) { Host = _host };
        _dialog.InitializeFor(new DateOnly(2026, 4, 1));
    }

    [Fact]
    public async Task Export_AsOpened_IsTheMonthShown()
    {
        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Excel);

        AssertAsked(new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30));
        Assert.Equal("Транзакции 2026-04.xlsx", Assert.Single(_files.SavedNames));
        Assert.True(_host.WasClosed);
        Assert.Equal("Свалени са 640 транзакции.", Assert.Single(_announced));
    }

    [Fact]
    public async Task ChooseYear_IsTheYearOfTheMonthShown()
    {
        _dialog.ChooseYearCommand.Execute(null);

        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Excel);

        AssertAsked(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        Assert.Equal("Транзакции 2026.xlsx", Assert.Single(_files.SavedNames));
    }

    [Fact]
    public async Task ChoosePreviousYear_IsTheOneBefore()
    {
        _dialog.ChoosePreviousYearCommand.Execute(null);

        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Excel);

        AssertAsked(new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));
    }

    [Fact]
    public async Task ChooseAll_HasNoLimits()
    {
        _dialog.ChooseAllCommand.Execute(null);

        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Csv);

        AssertAsked(null, null);
        Assert.Equal("Транзакции за целия период.csv", Assert.Single(_files.SavedNames));
    }

    [Fact]
    public async Task LimitTo_KeepsTheSearch_AndTakesOnlyTheDatesFromTheDialog()
    {
        var search = new TransactionSearch(_state.Filter, ["лидл"], From: new DateOnly(2026, 2, 1), To: new DateOnly(2026, 4, 30));
        _dialog.LimitTo(search);
        Assert.Equal(new DateTime(2026, 2, 1), _dialog.From);

        _dialog.ChooseYearCommand.Execute(null);
        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Excel);

        Assert.Equal(search with { From = new DateOnly(2026, 1, 1), To = new DateOnly(2026, 12, 31) }, Assert.Single(_service.Asked).Search);
        Assert.Equal("Транзакции - търсене 2026.xlsx", Assert.Single(_files.SavedNames));
    }

    private void AssertAsked(DateOnly? from, DateOnly? to)
    {
        var search = Assert.Single(_service.Asked).Search;
        Assert.Equal((from, to), (search.From, search.To));
        Assert.Equal(_state.Filter, search.Owner);
        Assert.Empty(search.Words);
    }
}
