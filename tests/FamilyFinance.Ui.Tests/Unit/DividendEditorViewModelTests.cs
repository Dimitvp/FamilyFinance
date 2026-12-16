using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The dividend editor on its own: offers the accounts dividends come to, then adds the dividend.</summary>
public sealed class DividendEditorViewModelTests
{
    private static readonly AccountOption Broker = new(Guid.NewGuid(), "IBKR", "USD", nameof(AccountType.Brokerage));
    private static readonly AccountOption Current = new(Guid.NewGuid(), "Разплащателна", "EUR", nameof(AccountType.BankCurrent));
    private static readonly AccountOption Mortgage = new(Guid.NewGuid(), "Ипотека", "EUR", nameof(AccountType.Loan));

    private readonly AppState _state = new();
    private readonly FakeDividendService _dividends = new();
    private readonly FakeDialogHost _host = new();
    private readonly DividendEditorViewModel _editor;

    public DividendEditorViewModelTests()
    {
        var lookups = new FakeLookupQueries();
        lookups.Accounts.AddRange([Current, Mortgage, Broker]);
        _editor = new DividendEditorViewModel(new InlineScoped<IDividendService>(_dividends), new InlineScoped<ILookupQueries>(lookups), _state)
        {
            Host = _host,
        };
    }

    [Fact]
    public async Task Initialize_OffersTheBrokerageFirst_WithItsCurrency_AndNoLoans()
    {
        await _editor.InitializeAsync();

        Assert.Equal([Broker.Id, Current.Id], _editor.Accounts.Select(a => a.Id));
        Assert.Equal("USD", _editor.Currency);
    }

    [Fact]
    public async Task Save_WithoutTheGrossAmount_ShowsAnError_AndAddsNothing()
    {
        await _editor.InitializeAsync();
        _editor.Symbol = "VZ";

        await _editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(_editor.Error);
        Assert.Empty(_dividends.Added);
    }

    [Fact]
    public async Task Save_AddsTheDividend_WithTheTaxKeptAbroad_AndTheDialogCloses()
    {
        await _editor.InitializeAsync();
        _editor.Symbol = "VZ";
        _editor.PaidOn = new DateTime(2026, 11, 3);
        _editor.Gross = "66,50";
        _editor.Withheld = "9,98";
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        await _editor.SaveCommand.ExecuteAsync(null);

        var added = Assert.Single(_dividends.Added);
        Assert.Equal(Broker.Id, added.AccountId);
        Assert.Equal(new DateOnly(2026, 11, 3), added.PaidOn);
        Assert.Equal(66.50m, added.Gross);
        Assert.Equal(9.98m, added.WithheldAbroad);
        Assert.Equal("USD", added.Currency);
        Assert.True(_host.WasClosed);
        Assert.True(dataChanged);
    }
}
