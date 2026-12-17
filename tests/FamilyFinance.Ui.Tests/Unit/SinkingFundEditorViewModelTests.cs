using FamilyFinance.Application.Queries;
using FamilyFinance.Application.SinkingFunds;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The „купчинка“ editor on its own: checks the amount and the months, then asks the service to save.</summary>
public sealed class SinkingFundEditorViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeScheduledPaymentService _funds = new();
    private readonly FakeDialogHost _host = new();
    private readonly SinkingFundEditorViewModel _editor;

    public SinkingFundEditorViewModelTests()
    {
        _editor = new SinkingFundEditorViewModel(
            new InlineScoped<IScheduledPaymentService>(_funds),
            new InlineScoped<ILookupQueries>(new FakeLookupQueries()),
            _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task Save_WithoutAnyMonth_ShowsAnError_AndSavesNothing()
    {
        _editor.Name = "Данък сгради";
        _editor.Amount = "120";

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(_editor.Error);
        Assert.Empty(_funds.Created);
    }

    [Fact]
    public async Task Save_NewFund_IsCreatedWithItsMonths_AndTheDialogCloses()
    {
        _editor.Name = "Данък сгради";
        _editor.Amount = "120,50";
        _editor.Months[3].IsSelected = true;
        _editor.Months[9].IsSelected = true;

        await _editor.SaveCommand.ExecuteAsync(null);

        var created = Assert.Single(_funds.Created);
        Assert.Equal(120.50m, created.AmountPerPayment);
        Assert.Equal([4, 10], created.DueMonths);
        Assert.True(_host.WasClosed);
    }

    [Fact]
    public async Task InitializeForEdit_ShowsTheFund_AndSaveUpdatesIt()
    {
        var fund = FakeScheduledPaymentService.Fund("Застраховка кола", 600m, [3]);
        _funds.Funds.Add(fund);

        await _editor.InitializeForEditAsync(fund.Id);
        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("600.00", _editor.Amount);
        Assert.Equal([3], _editor.Months.Where(m => m.IsSelected).Select(m => m.Month));
        var (id, input) = Assert.Single(_funds.Updated);
        Assert.Equal(fund.Id, id);
        Assert.Equal("Застраховка кола", input.Name);
    }

    [Fact]
    public async Task Delete_EditedFund_IsDeleted_AndTheDataChanges()
    {
        var fund = FakeScheduledPaymentService.Fund("Застраховка кола", 600m, [3]);
        _funds.Funds.Add(fund);
        await _editor.InitializeForEditAsync(fund.Id);
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        await _editor.DeleteCommand.ExecuteAsync(null);
        Assert.Empty(_funds.Deleted); // the first tap only asks
        await _editor.DeleteCommand.ExecuteAsync(null);

        Assert.Equal([fund.Id], _funds.Deleted);
        Assert.True(dataChanged);
    }
}
