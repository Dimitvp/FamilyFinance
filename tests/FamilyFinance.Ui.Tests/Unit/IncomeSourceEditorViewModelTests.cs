using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The regular income editor on its own (amounts are invented).</summary>
public sealed class IncomeSourceEditorViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeIncomeSourceService _incomes = new();
    private readonly FakeDialogHost _host = new();
    private readonly IncomeSourceEditorViewModel _editor;

    public IncomeSourceEditorViewModelTests()
    {
        _editor = new IncomeSourceEditorViewModel(new InlineScoped<IIncomeSourceService>(_incomes), new InlineScoped<ILookupQueries>(new FakeLookupQueries()), _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task Save_WithoutTheNet_ShowsAnError_AndSavesNothing()
    {
        await _editor.InitializeForNewAsync();

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(_editor.Error);
        Assert.Empty(_incomes.Created);
    }

    [Fact]
    public async Task Save_NewIncome_WithoutAGross_LeavesTheGrossToBeEstimated()
    {
        await _editor.InitializeForNewAsync();
        _editor.Net = "1234,56";

        await _editor.SaveCommand.ExecuteAsync(null);

        var created = Assert.Single(_incomes.Created);
        Assert.Equal(1234.56m, created.NetMonthly);
        Assert.Null(created.GrossMonthly);
        Assert.True(_host.WasClosed);
    }

    [Fact]
    public async Task InitializeForEdit_ThenSave_UpdatesTheIncome()
    {
        var id = Guid.NewGuid();
        _incomes.Sources[id] = new IncomeSourceInput("Хонорар", null, 500m, 600m);

        await _editor.InitializeForEditAsync(id);
        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("500.00", _editor.Net);
        var (updatedId, input) = Assert.Single(_incomes.Updated);
        Assert.Equal(id, updatedId);
        Assert.Equal(600m, input.GrossMonthly);
    }
}
