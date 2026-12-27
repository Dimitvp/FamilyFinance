using FamilyFinance.Application.Export;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Свали бележките“: choosing the period and what happens after saving.</summary>
public sealed class ReceiptExportViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeReceiptExportService _service = new() { Count = 3 };
    private readonly FakeFilePicker _files = new();
    private readonly FakeDialogHost _host = new();
    private readonly List<string> _announced = [];
    private readonly ReceiptExportViewModel _dialog;

    public ReceiptExportViewModelTests()
    {
        _state.Announced += (_, message) => _announced.Add(message);
        _dialog = new ReceiptExportViewModel(new InlineScoped<IReceiptExportService>(_service), _files, _state) { Host = _host };
        _dialog.InitializeFor(new DateOnly(2026, 11, 1));
    }

    [Fact]
    public async Task Export_WritesTheChosenPeriod_ClosesAndSaysHowMany()
    {
        _dialog.ChooseMonthsCommand.Execute(6);

        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Csv);

        Assert.Equal((new ExportPeriod(new DateOnly(2026, 6, 1), new DateOnly(2026, 11, 30)), ExportFormat.Csv), Assert.Single(_service.Asked));
        Assert.Equal("Бележки 2026-06-01 до 2026-11-30.csv", Assert.Single(_files.SavedNames));
        Assert.True(_host.WasClosed);
        Assert.Equal("Свалени са 3 бележки.", Assert.Single(_announced));
    }

    [Fact]
    public async Task ChooseAll_HasNoLimits()
    {
        _dialog.ChooseAllCommand.Execute(null);

        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Excel);

        Assert.Equal((ExportPeriod.All, ExportFormat.Excel), Assert.Single(_service.Asked));
        Assert.Equal("Бележки за целия период.xlsx", Assert.Single(_files.SavedNames));
    }

    [Fact]
    public async Task Export_FromAfterTo_AsksForNoFile()
    {
        _dialog.From = new DateTime(2026, 12, 1);

        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Csv);

        Assert.Equal("Началната дата е след крайната.", _dialog.Error);
        Assert.Empty(_files.SavedNames);
    }

    [Fact]
    public async Task Export_Cancelled_StaysOpen_AndWritesNothing()
    {
        _files.Cancels = true;

        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Csv);

        Assert.Empty(_service.Asked);
        Assert.False(_host.WasClosed);
    }

    [Fact]
    public async Task Export_NoReceipts_SaysSo_AndStaysOpen()
    {
        _service.Count = 0;

        await _dialog.ExportCommand.ExecuteAsync(ExportFormat.Csv);

        Assert.StartsWith("Няма бележки", _dialog.Error, StringComparison.Ordinal);
        Assert.False(_host.WasClosed);
    }
}
