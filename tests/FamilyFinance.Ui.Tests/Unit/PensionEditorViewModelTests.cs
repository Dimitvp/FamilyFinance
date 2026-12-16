using FamilyFinance.Application.Pensions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Pensions;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The pension editor on its own: shows the NOI and УПФ data, reads them back and saves through the service.</summary>
public sealed class PensionEditorViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakePensionService _pensions = new();
    private readonly FakeDialogHost _host = new();
    private readonly PensionEditorViewModel _editor;

    public PensionEditorViewModelTests()
    {
        _editor = new PensionEditorViewModel(new InlineScoped<IPensionService>(_pensions), new InlineScoped<ILookupQueries>(new FakeLookupQueries()), _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task InitializeForEdit_ThenSave_UpdatesTheProfileWithWhatItShowed()
    {
        var id = Guid.NewGuid();
        var profile = Profile();
        _pensions.Profiles[id] = profile;

        await _editor.InitializeForEditAsync(id);
        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.True(_editor.IsEditing);
        Assert.Equal("06.2049", _editor.RetirementDate);
        var (updatedId, input) = Assert.Single(_pensions.Updated);
        Assert.Equal(id, updatedId);
        Assert.Equal(profile.State, input.State);
        Assert.Equal(profile.SecondPillar, input.SecondPillar);
        Assert.Equal(profile.RetirementDate, input.RetirementDate);
        Assert.True(_host.WasClosed);
    }

    [Fact]
    public async Task Save_WithoutTheSecondPillar_SavesNoPillar()
    {
        var id = Guid.NewGuid();
        _pensions.Profiles[id] = Profile();
        await _editor.InitializeForEditAsync(id);
        _editor.HasSecondPillar = false;

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(Assert.Single(_pensions.Updated).Input.SecondPillar);
    }

    [Fact]
    public async Task Save_NewProfileWithAWrongDate_NamesTheField_AndSavesNothing()
    {
        await _editor.InitializeForNewAsync();
        _editor.RetirementDate = "скоро";

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(_editor.Error);
        Assert.Empty(_pensions.Created);
    }

    private static PensionProfileInput Profile() => new(
        OwnerMemberId: null,
        RetirementDate: new DateOnly(2049, 6, 1),
        RequiredServiceYears: 40,
        State: new StatePensionData(new DateOnly(2026, 1, 1), 20, 4, 1.25m, 1.1m, 1800m, 1.35m),
        SecondPillar: new SecondPillarData("ДЗИ", new DateOnly(2026, 1, 1), 21000m, 3.75m, 18));
}
