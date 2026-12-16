using FamilyFinance.Application.Queries;
using FamilyFinance.Application.SinkingFunds;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Купчинки“ on its own: the funds come from a fake, the page only sorts and sums them.</summary>
public sealed class SinkingFundsPageViewModelTests
{
    private static readonly int[] EveryMonth = [.. Enumerable.Range(1, 12)];

    private readonly AppState _state = new() { Month = new DateOnly(2026, 3, 1) };
    private readonly FakeScheduledPaymentService _funds = new();
    private readonly SinkingFundsPageViewModel _page;

    public SinkingFundsPageViewModelTests()
    {
        _page = new SinkingFundsPageViewModel(
            _state,
            new InlineScoped<IScheduledPaymentService>(_funds),
            new FakeDialogHost(),
            () => new SinkingFundEditorViewModel(
                new InlineScoped<IScheduledPaymentService>(_funds), new InlineScoped<ILookupQueries>(new FakeLookupQueries()), _state));
    }

    [Fact]
    public async Task LoadAsync_SplitsMonthlyBillsFromPeriodicFunds_AndShowsAYearOfTotals()
    {
        _funds.Funds.AddRange(
        [
            FakeScheduledPaymentService.Fund("Ток", 100m, EveryMonth),
            FakeScheduledPaymentService.Fund("Застраховка кола", 600m, [3]),
        ]);

        await _page.LoadAsync();

        Assert.Equal(["Ток"], _page.Monthly.Select(f => f.Name));
        Assert.Equal(["Застраховка кола"], _page.Periodic.Select(f => f.Name));
        Assert.Equal(12, _page.Totals.Count);
        Assert.True(_page.Totals[2].IsCurrent);
    }

    [Fact]
    public async Task LoadAsync_PeriodicFundDueThisMonth_IsCountedAsDue()
    {
        _funds.Funds.Add(FakeScheduledPaymentService.Fund("Застраховка кола", 600m, [3]));

        await _page.LoadAsync();

        Assert.Equal(Visuals.Formats.Money(600m), _page.DueThisMonth);
        Assert.Equal(Visuals.Formats.Money(50m), _page.SetAsideThisMonth);
        Assert.True(_page.Periodic.Single().IsDueNow);
    }

    [Fact]
    public async Task LoadAsync_FilteredToOneMember_HidesTheOthersFunds()
    {
        var ana = Guid.NewGuid();
        _funds.Funds.AddRange(
        [
            FakeScheduledPaymentService.Fund("Фитнес на Ана", 60m, EveryMonth, ana),
            FakeScheduledPaymentService.Fund("Фитнес на Иван", 60m, EveryMonth, Guid.NewGuid()),
        ]);
        _state.Filter = OwnerFilter.Of(ana);

        await _page.LoadAsync();

        Assert.Equal(["Фитнес на Ана"], _page.Monthly.Select(f => f.Name));
    }
}
