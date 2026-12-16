using FamilyFinance.Application.Insurance;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Застраховки“ on its own: both insurance services are fakes, so only what the page does with them is tested.</summary>
public sealed class InsurancePageViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeInsuranceService _insurance = new();
    private readonly FakePolicyPaymentsService _payments = new();
    private readonly FakeDialogHost _dialogs = new();
    private readonly InsurancePageViewModel _page;

    public InsurancePageViewModelTests()
    {
        var insurance = new InlineScoped<IInsuranceService>(_insurance);
        var payments = new InlineScoped<IPolicyPaymentsService>(_payments);
        _page = new InsurancePageViewModel(
            _state,
            insurance,
            payments,
            _dialogs,
            () => new InsurancePolicyEditorViewModel(insurance, new InlineScoped<ILookupQueries>(new FakeLookupQueries()), _state),
            () => new PolicyStatementEditorViewModel(payments, _state));
    }

    [Fact]
    public async Task LoadAsync_NoPolicies_HasNoData_AndChecksNoPayments()
    {
        await _page.LoadAsync();

        Assert.False(_page.HasData);
        Assert.Empty(_page.Policies);
        Assert.Empty(_payments.Checked);
    }

    [Fact]
    public async Task LoadAsync_EveryPolicy_GetsACard_WithItsMoneyChecked()
    {
        var first = AddPolicy();
        var second = AddPolicy();

        await _page.LoadAsync();

        Assert.True(_page.HasData);
        Assert.Equal(2, _page.Policies.Count);
        Assert.Equal([first, second], _payments.Checked);
    }

    [Fact]
    public async Task RemoveStatement_OfAPolicyWithSeveral_RemovesIt_AndTheDataChanges()
    {
        var id = AddPolicy(Policies.Statement(new DateOnly(2025, 3, 1), 2400m), Policies.Statement(new DateOnly(2026, 3, 1), 3000m));
        await _page.LoadAsync();
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        var newest = _page.Policies.Single().Statements[0];
        newest.RemoveCommand!.Execute(null);

        Assert.Equal([(id, new DateOnly(2026, 3, 1))], _payments.Removed);
        Assert.True(dataChanged);
    }

    [Fact]
    public async Task OnlyStatement_CannotBeRemoved()
    {
        AddPolicy();

        await _page.LoadAsync();

        Assert.False(_page.Policies.Single().Statements.Single().CanRemove);
    }

    [Fact]
    public async Task AddStatement_ShowsTheStatementEditor()
    {
        AddPolicy();
        await _page.LoadAsync();

        _page.Policies.Single().AddStatementCommand!.Execute(null);

        Assert.IsType<PolicyStatementEditorViewModel>(Assert.Single(_dialogs.Shown));
    }

    private Guid AddPolicy(params PolicyValuation[] statements)
    {
        var id = Guid.NewGuid();
        _insurance.Overviews.Add(Policies.Overview(id));
        _payments.Money[id] = Policies.Money(id, statements.Length > 0 ? statements : [Policies.Statement(new DateOnly(2026, 3, 1), 3000m)]);
        return id;
    }
}
