using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The account editor on its own (accounts and amounts are invented).</summary>
public sealed class AccountEditorViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeAccounts _accounts = new();
    private readonly FakeDialogHost _host = new();
    private readonly AccountEditorViewModel _editor;

    public AccountEditorViewModelTests()
    {
        _editor = new AccountEditorViewModel(
            new InlineScoped<IAccountService>(_accounts),
            new InlineScoped<IAccountRepository>(_accounts),
            new InlineScoped<ILookupQueries>(new FakeLookupQueries()),
            _state,
            _host,
            () => throw new InvalidOperationException("Delete is not opened in these tests."))
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task InitializeForEdit_ALoan_ShowsWhatIsOwedAsAPositiveAmount()
    {
        var loan = Account("Ипотека", AccountType.Loan);
        _accounts.Add(loan, balance: -42000m);

        await _editor.InitializeForEditAsync(loan.Id);

        Assert.True(_editor.IsEditing);
        Assert.Equal("Ипотека", _editor.Name);
        Assert.Equal("42000.00", _editor.CurrentBalance);
    }

    [Fact]
    public async Task InitializeForEdit_AnUnknownAccount_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _editor.InitializeForEditAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Save_AfterEdit_UpdatesTheAccount_AndTheDialogCloses()
    {
        var savings = Account("Спестовна", AccountType.Savings);
        _accounts.Add(savings, balance: 1500m);
        await _editor.InitializeForEditAsync(savings.Id);
        _editor.Name = "Спестовна сметка";

        await _editor.SaveCommand.ExecuteAsync(null);

        var (id, input) = Assert.Single(_accounts.Updated);
        Assert.Equal(savings.Id, id);
        Assert.Equal("Спестовна сметка", input.Name);
        Assert.Empty(_accounts.Created);
        Assert.True(_host.WasClosed);
    }

    [Fact]
    public async Task Archive_HidesTheEditedAccount()
    {
        var card = Account("Карта", AccountType.Card);
        _accounts.Add(card, balance: 0m);
        await _editor.InitializeForEditAsync(card.Id);

        await _editor.ArchiveCommand.ExecuteAsync(null);

        Assert.Equal([card.Id], _accounts.Archived);
    }

    private static Account Account(string name, AccountType type) =>
        new(Guid.NewGuid(), name, type, Currency.Eur, Ownership.Shared, new Money(0m, Currency.Eur));
}
