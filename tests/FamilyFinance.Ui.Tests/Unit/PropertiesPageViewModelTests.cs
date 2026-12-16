using FamilyFinance.Application.Assets;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Имоти“ on its own: the properties come from a fake, new ones start as a property to let.</summary>
public sealed class PropertiesPageViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakePropertyService _properties = new();
    private readonly FakeDialogHost _dialogs = new();
    private readonly PropertiesPageViewModel _page;

    public PropertiesPageViewModelTests()
    {
        _page = new PropertiesPageViewModel(
            _state,
            new InlineScoped<IPropertyService>(_properties),
            _dialogs,
            () => new AssetEditorViewModel(
                new InlineScoped<IBalanceSheetService>(new FakeBalanceSheetService()), new InlineScoped<ILookupQueries>(new FakeLookupQueries()), _state));
    }

    [Fact]
    public async Task LoadAsync_EveryProperty_GetsACard()
    {
        _properties.Properties.Add(Property("Апартамент в Пловдив"));

        await _page.LoadAsync();

        Assert.True(_page.HasProperties);
        Assert.Single(_page.Properties);
    }

    [Fact]
    public async Task LoadAsync_NoProperties_HasNone()
    {
        await _page.LoadAsync();

        Assert.False(_page.HasProperties);
    }

    [Fact]
    public async Task Add_OpensTheEditorForAPropertyToLet()
    {
        await _page.AddCommand.ExecuteAsync(null);

        var editor = Assert.IsType<AssetEditorViewModel>(Assert.Single(_dialogs.Shown));
        Assert.Equal(AssetKind.RealEstate, editor.Kind?.Value);
    }

    private static PropertyView Property(string name) => new(
        Id: Guid.NewGuid(),
        Name: name,
        Kind: AssetKind.RealEstate,
        OwnerMemberId: null,
        Value: 150000m,
        ValuedOn: new DateOnly(2026, 1, 1),
        Details: new PropertyDetails(PurchasePrice: 120000m),
        Gain: 30000m,
        GainPercent: 25m,
        GainPercentPerYear: 5m,
        LoanName: null,
        LoanRemaining: null,
        Equity: 150000m,
        Rent: 7200m,
        Costs: 600m,
        Yield: null,
        RentTax: 648m,
        History: [new ValuationPoint(new DateOnly(2026, 1, 1), 150000m)]);
}
