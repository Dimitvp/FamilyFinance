using FamilyFinance.Application.Insurance;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The yearly statement editor on its own: prefilled from the last statement, then recorded through the service.</summary>
public sealed class PolicyStatementEditorViewModelTests
{
    private static readonly Guid PolicyId = Guid.NewGuid();

    private readonly AppState _state = new();
    private readonly FakePolicyPaymentsService _payments = new();
    private readonly FakeDialogHost _host = new();
    private readonly PolicyStatementEditorViewModel _editor;

    public PolicyStatementEditorViewModelTests()
    {
        _payments.Money[PolicyId] = Policies.Money(PolicyId, Policies.Statement(new DateOnly(2026, 3, 1), 3000m));
        _editor = new PolicyStatementEditorViewModel(new InlineScoped<IPolicyPaymentsService>(_payments), _state) { Host = _host };
    }

    [Fact]
    public async Task Initialize_PrefillsTheFundsAndThePaidIn_FromTheLastStatement()
    {
        await _editor.InitializeAsync(PolicyId);

        var fund = Assert.Single(_editor.Funds);
        Assert.Equal("Глобален фонд", fund.Name);
        Assert.Equal("100", fund.Units);
        Assert.Equal("3000.00", _editor.PaidIn);
        Assert.Empty(_editor.Cash);
    }

    [Fact]
    public async Task Save_WithAWrongDate_ShowsAnError_AndRecordsNothing()
    {
        await _editor.InitializeAsync(PolicyId);
        _editor.AsOf = "2027-02-27";
        _editor.Cash = "0";

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(_editor.Error);
        Assert.Empty(_payments.Recorded);
    }

    [Fact]
    public async Task Save_RecordsTheStatement_AndTheDialogCloses()
    {
        await _editor.InitializeAsync(PolicyId);
        _editor.AsOf = "27.02.2027";
        _editor.Cash = "15";
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        await _editor.SaveCommand.ExecuteAsync(null);

        var (policyId, statement) = Assert.Single(_payments.Recorded);
        Assert.Equal(PolicyId, policyId);
        Assert.Equal(new DateOnly(2027, 2, 27), statement.AsOf);
        Assert.Equal(15m, statement.Cash);
        Assert.Equal(3000m, statement.PaidIn);
        Assert.Equal("Глобален фонд", Assert.Single(statement.Funds).Fund);
        Assert.True(_host.WasClosed);
        Assert.True(dataChanged);
    }

    [Fact]
    public async Task Save_RejectedByADomainRule_ShowsTheRule_AndKeepsTheDialogOpen()
    {
        await _editor.InitializeAsync(PolicyId);
        _editor.Cash = "0";
        _payments.RejectStatements = new DomainException("Извлечението е по-старо от последното.");

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Извлечението е по-старо от последното.", _editor.Error);
        Assert.False(_host.WasClosed);
    }
}
