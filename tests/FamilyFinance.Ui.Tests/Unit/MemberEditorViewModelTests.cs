using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Household;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The household member editor on its own (names are invented).</summary>
public sealed class MemberEditorViewModelTests
{
    private static readonly MemberOption Child = new(Guid.NewGuid(), "Дете 1", MemberRole.Child);

    private readonly AppState _state = new();
    private readonly FakeMemberService _members = new();
    private readonly FakeDialogHost _host = new();
    private readonly MemberEditorViewModel _editor;

    public MemberEditorViewModelTests()
    {
        var lookups = new FakeLookupQueries();
        lookups.Members.Add(Child);
        _editor = new MemberEditorViewModel(new InlineScoped<IMemberService>(_members), new InlineScoped<ILookupQueries>(lookups), _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task InitializeForEdit_AnUnknownMember_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _editor.InitializeForEditAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Save_AfterEdit_UpdatesTheMember_AndTheDataChanges()
    {
        await _editor.InitializeForEditAsync(Child.Id);
        _editor.Name = "Дете 2";
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        await _editor.SaveCommand.ExecuteAsync(null);

        var (id, input) = Assert.Single(_members.Updated);
        Assert.Equal(Child.Id, id);
        Assert.Equal(new MemberInput("Дете 2", MemberRole.Child), input);
        Assert.True(dataChanged);
    }

    [Fact]
    public async Task Delete_RefusedByTheDomain_ShowsWhy_AndKeepsTheDialogOpen()
    {
        await _editor.InitializeForEditAsync(Child.Id);
        _members.Reject = new DomainException("Има сметки на този човек.");

        await _editor.DeleteCommand.ExecuteAsync(null);
        await _editor.DeleteCommand.ExecuteAsync(null);

        Assert.Equal("Има сметки на този човек.", _editor.Error);
        Assert.False(_host.WasClosed);
    }
}
