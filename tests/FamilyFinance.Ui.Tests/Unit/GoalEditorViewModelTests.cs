using FamilyFinance.Application.Goals;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The goal editor on its own: checks what is typed, then asks the goal service to save it.</summary>
public sealed class GoalEditorViewModelTests
{
    private static readonly MemberOption Ana = new(Guid.NewGuid(), "Ана", MemberRole.Self);
    private static readonly AccountOption Savings = new(Guid.NewGuid(), "Спестовна", "BGN", nameof(AccountType.Savings));
    private static readonly AccountOption Mortgage = new(Guid.NewGuid(), "Ипотека", "BGN", nameof(AccountType.Loan));

    private readonly AppState _state = new();
    private readonly FakeGoalService _goals = new();
    private readonly FakeDialogHost _host = new();
    private readonly GoalEditorViewModel _editor;

    public GoalEditorViewModelTests()
    {
        var lookups = new FakeLookupQueries();
        lookups.Members.Add(Ana);
        lookups.Accounts.AddRange([Savings, Mortgage]);
        _editor = new GoalEditorViewModel(new InlineScoped<IGoalService>(_goals), new InlineScoped<ILookupQueries>(lookups), _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task InitializeForNew_OffersTheFamilyFirst_AndNoLoanAccounts()
    {
        await _editor.InitializeForNewAsync();

        Assert.Equal([null, Ana.Id], _editor.Owners.Select(o => o.MemberId));
        Assert.Null(_editor.Owner?.MemberId);
        Assert.Equal([Savings.Id], _editor.Accounts.Select(a => a.Id));
    }

    [Fact]
    public async Task Save_WithoutATarget_ShowsAnError_AndSavesNothing()
    {
        await _editor.InitializeForNewAsync();
        _editor.Name = "Почивка";

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(_editor.Error);
        Assert.Empty(_goals.Created);
        Assert.False(_host.WasClosed);
    }

    [Fact]
    public async Task Save_NewGoal_IsCreatedWithTheChosenAccounts_AndTheDialogCloses()
    {
        await _editor.InitializeForNewAsync();
        _editor.Name = "Почивка";
        _editor.Target = "1200";
        _editor.Accounts.Single().IsSelected = true;
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        await _editor.SaveCommand.ExecuteAsync(null);

        var created = Assert.Single(_goals.Created);
        Assert.Equal("Почивка", created.Name);
        Assert.Equal(1200m, created.Target);
        Assert.Equal([Savings.Id], created.AccountIds);
        Assert.True(_host.WasClosed);
        Assert.True(dataChanged);
    }

    [Fact]
    public async Task InitializeForEdit_ShowsTheGoal_AndSaveUpdatesIt()
    {
        var goal = Goals.Open("Пенсия", accountIds: [Savings.Id], ownerMemberId: Ana.Id);
        _goals.Goals.Add(goal);

        await _editor.InitializeForEditAsync(goal.Id);
        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.True(_editor.IsEditing);
        Assert.Equal("Пенсия", _editor.Name);
        Assert.Equal(Ana.Id, _editor.Owner?.MemberId);
        Assert.True(_editor.Accounts.Single().IsSelected);
        var (id, input) = Assert.Single(_goals.Updated);
        Assert.Equal(goal.Id, id);
        Assert.Equal(goal.Target, input.Target);
        Assert.Empty(_goals.Created);
    }

    [Fact]
    public async Task SetAside_IsAddedNewestFirst_RemovedOnClick_AndSavedWithTheGoal()
    {
        var goal = Goals.Open("Плочка", setAsides: [new GoalSetAsideView(Guid.NewGuid(), new DateOnly(2026, 11, 1), Savings.Id, "Спестовна", 100m)]);
        _goals.Goals.Add(goal);
        await _editor.InitializeForEditAsync(goal.Id);
        var setAsides = _editor.SetAsides;
        Assert.Equal(Savings.Id, setAsides.Account?.Id);

        setAsides.Amount = "50";
        setAsides.On = new DateTime(2026, 12, 10);
        setAsides.AddCommand.Execute(null);
        setAsides.Amount = "-20";
        setAsides.On = new DateTime(2026, 10, 1);
        setAsides.AddCommand.Execute(null);

        Assert.Equal([50m, 100m, -20m], setAsides.Rows.Select(r => r.Amount));
        Assert.Equal(string.Empty, setAsides.Amount);
        setAsides.Rows[1].RemoveCommand.Execute(null);
        await _editor.SaveCommand.ExecuteAsync(null);

        var saved = Assert.Single(_goals.Updated).Input.SetAsides;
        Assert.NotNull(saved);
        Assert.Equal([(new DateOnly(2026, 12, 10), 50m), (new DateOnly(2026, 10, 1), -20m)], saved.Select(s => (s.On, s.Amount)));
        Assert.All(saved, s => Assert.Equal(Savings.Id, s.AccountId));
    }

    [Fact]
    public async Task SetAside_WithoutAnAmount_OrTakingBackTooMuch_ShowsAnError()
    {
        await _editor.InitializeForNewAsync();
        var setAsides = _editor.SetAsides;

        setAsides.AddCommand.Execute(null);
        Assert.NotNull(setAsides.Error);

        setAsides.Amount = "-10";
        setAsides.AddCommand.Execute(null);
        Assert.NotNull(setAsides.Error);
        Assert.Empty(setAsides.Rows);
    }

    [Fact]
    public async Task Save_RejectedByADomainRule_ShowsTheRule_AndKeepsTheDialogOpen()
    {
        await _editor.InitializeForNewAsync();
        _editor.Name = "Почивка";
        _editor.Target = "1200";
        _goals.RejectChanges = new DomainException("Името е задължително.");

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Името е задължително.", _editor.Error);
        Assert.False(_host.WasClosed);
    }

    [Fact]
    public async Task Delete_FirstTapOnlyAsks_TheSecondDeletes_AndTheDialogCloses()
    {
        var goal = Goals.Open("Пенсия");
        _goals.Goals.Add(goal);
        await _editor.InitializeForEditAsync(goal.Id);

        await _editor.DeleteCommand.ExecuteAsync(null);
        Assert.Empty(_goals.Deleted);
        Assert.Equal("Потвърди изтриването", _editor.DeleteGuard.Label);
        Assert.False(_host.WasClosed);

        await _editor.DeleteCommand.ExecuteAsync(null);

        Assert.Equal([goal.Id], _goals.Deleted);
        Assert.True(_host.WasClosed);
    }
}
