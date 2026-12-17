using FamilyFinance.Application.Insurance;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The policy editor on its own: shows a policy, reads back what is typed and asks the service to save it.</summary>
public sealed class InsurancePolicyEditorViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeInsuranceService _insurance = new();
    private readonly FakeDialogHost _host = new();
    private readonly InsurancePolicyEditorViewModel _editor;

    public InsurancePolicyEditorViewModelTests()
    {
        _editor = new InsurancePolicyEditorViewModel(
            new InlineScoped<IInsuranceService>(_insurance),
            new InlineScoped<ILookupQueries>(new FakeLookupQueries()),
            _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task InitializeForEdit_ThenSave_UpdatesThePolicyWithWhatItShowed()
    {
        var id = Guid.NewGuid();
        var policy = Policies.Input();
        _insurance.Policies[id] = policy;

        await _editor.InitializeForEditAsync(id);
        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.True(_editor.IsEditing);
        Assert.Equal("01.03.2021", _editor.Start);
        Assert.Equal("80; 50", _editor.SurrenderFees);
        var (updatedId, input) = Assert.Single(_insurance.Updated);
        Assert.Equal(id, updatedId);
        Assert.Equal(policy.Start, input.Start);
        Assert.Equal(policy.Terms.SurrenderFeePercents, input.Terms.SurrenderFeePercents);
        Assert.Equal(policy.Valuation.Funds, input.Valuation.Funds);
        Assert.True(_host.WasClosed);
    }

    [Fact]
    public async Task Save_WithAWrongStartDate_NamesTheField_AndSavesNothing()
    {
        await _editor.InitializeForNewAsync();
        _editor.Start = "март 2021";

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("начало", _editor.Error, StringComparison.Ordinal);
        Assert.Empty(_insurance.Created);
        Assert.False(_host.WasClosed);
    }

    [Fact]
    public async Task Delete_EditedPolicy_IsDeleted_AndTheDataChanges()
    {
        var id = Guid.NewGuid();
        _insurance.Policies[id] = Policies.Input();
        await _editor.InitializeForEditAsync(id);
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        await _editor.DeleteCommand.ExecuteAsync(null);
        Assert.Empty(_insurance.Deleted); // the first tap only asks
        await _editor.DeleteCommand.ExecuteAsync(null);

        Assert.Equal([id], _insurance.Deleted);
        Assert.True(dataChanged);
    }
}
