using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Цели“ on its own: the goal service is a fake, so only what the page does with the answers is tested.</summary>
public sealed class GoalsPageViewModelTests
{
    private readonly AppState _state = new();
    private readonly FakeGoalService _goals = new();
    private readonly FakeDialogHost _dialogs = new();
    private readonly GoalsPageViewModel _page;

    public GoalsPageViewModelTests()
    {
        var lookups = new InlineScoped<ILookupQueries>(new FakeLookupQueries());
        _page = new GoalsPageViewModel(
            _state,
            new InlineScoped<Application.Goals.IGoalService>(_goals),
            _dialogs,
            () => new GoalEditorViewModel(new InlineScoped<Application.Goals.IGoalService>(_goals), lookups, _state));
    }

    [Fact]
    public async Task LoadAsync_OpenGoals_AreGroupedByHorizon_WithTheAchievedLast()
    {
        _goals.Goals.AddRange(
        [
            Goals.Achieved("Кола"),
            Goals.Open("Пенсия", GoalHorizon.LongTerm),
            Goals.Open("Почивка", GoalHorizon.ShortTerm),
        ]);

        await _page.LoadAsync();

        Assert.True(_page.HasGoals);
        Assert.Collection(
            _page.Sections,
            s => Assert.Equal(["Почивка"], s.Goals.Select(g => g.Name)),
            s => Assert.Equal(["Пенсия"], s.Goals.Select(g => g.Name)),
            s =>
            {
                Assert.Equal("Постигнати", s.Title);
                Assert.Equal(["Кола"], s.Goals.Select(g => g.Name));
            });
    }

    [Fact]
    public async Task LoadAsync_MoreThanTopThreeShortTermGoals_AdvisesToFocus()
    {
        _goals.Goals.AddRange(Enumerable.Range(1, GoalsPageViewModel.TopGoals + 1).Select(i => Goals.Open($"Цел {i}")));

        await _page.LoadAsync();

        var section = Assert.Single(_page.Sections);
        Assert.True(section.HasHint);
        Assert.Contains($"Топ {GoalsPageViewModel.TopGoals}", section.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadAsync_GoalsAskMoreThanUsuallyStays_IsNotRealistic()
    {
        _goals.Goals.Add(Goals.Open("Къща"));
        _goals.NeededPerMonth = 500m;
        _goals.UsualLeftOver = 200m;

        await _page.LoadAsync();

        Assert.False(_page.IsRealistic);
    }

    [Fact]
    public async Task LoadAsync_NoGoals_ShowsNoSections()
    {
        await _page.LoadAsync();

        Assert.False(_page.HasGoals);
        Assert.Empty(_page.Sections);
    }

    [Fact]
    public async Task ToggleAchieved_OpenGoal_IsMarkedAchieved_AndTheDataChanges()
    {
        var goal = Goals.Open("Почивка");
        _goals.Goals.Add(goal);
        await _page.LoadAsync();
        var dataChanged = false;
        _state.DataChanged += (_, _) => dataChanged = true;

        await _page.Sections.Single().Goals.Single().ToggleAchievedCommand.ExecuteAsync(null);

        Assert.Equal([goal.Id], _goals.MarkedAchieved);
        Assert.Empty(_goals.Reopened);
        Assert.True(dataChanged);
    }

    [Fact]
    public async Task ToggleAchieved_AchievedGoal_IsReopened()
    {
        var goal = Goals.Achieved("Кола");
        _goals.Goals.Add(goal);
        await _page.LoadAsync();

        await _page.Sections.Single().Goals.Single().ToggleAchievedCommand.ExecuteAsync(null);

        Assert.Equal([goal.Id], _goals.Reopened);
        Assert.Empty(_goals.MarkedAchieved);
    }

    [Fact]
    public async Task Add_ShowsAnEditorForANewGoal()
    {
        await _page.AddCommand.ExecuteAsync(null);

        var editor = Assert.IsType<GoalEditorViewModel>(Assert.Single(_dialogs.Shown));
        Assert.False(editor.IsEditing);
    }
}
