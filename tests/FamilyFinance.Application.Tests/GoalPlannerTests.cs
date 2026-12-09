using FamilyFinance.Application.Goals;

namespace FamilyFinance.Application.Tests;

public sealed class GoalPlannerTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    [Fact]
    public void WithADate_TheRemainderIsSpreadOverTheMonthsLeft()
    {
        var plan = GoalPlanner.Plan(new GoalFigures(1200m, 300m, new DateOnly(2027, 6, 30), 150m), Today);

        Assert.Equal(7, plan.MonthsLeft); // Dec … Jun
        Assert.Equal(128.57m, plan.NeededPerMonth);
        Assert.Equal(25m, plan.Percent);
    }

    [Fact]
    public void ThePace_TellsWhenItIsReached_AndWhetherThatIsInTime()
    {
        var early = GoalPlanner.Plan(new GoalFigures(1200m, 300m, new DateOnly(2027, 12, 31), 150m), Today);
        var late = GoalPlanner.Plan(new GoalFigures(1200m, 300m, new DateOnly(2027, 3, 31), 150m), Today);

        Assert.Equal(new DateOnly(2027, 6, 3), early.ReachedAround); // 900 ÷ 150 = 6 months
        Assert.True(early.OnTrack);
        Assert.False(late.OnTrack);
    }

    [Fact]
    public void InvestedMoney_GrowsAlongside_SoLessIsNeeded()
    {
        var cash = GoalPlanner.Plan(new GoalFigures(100_000m, 10_000m, Today.AddYears(15), 0m), Today);
        var invested = GoalPlanner.Plan(new GoalFigures(100_000m, 10_000m, Today.AddYears(15), 0m, ReturnPercent: 6m), Today);

        Assert.Equal(500m, cash.NeededPerMonth); // 90 000 over 180 months
        Assert.InRange(invested.NeededPerMonth!.Value, 255m, 265m); // the 10 000 grows to about 24 500 on its own
    }

    [Fact]
    public void NeededPerMonth_IsZeroWhenTheSavedMoneyGrowsThereAlone() =>
        Assert.Equal(0m, GoalPlanner.NeededPerMonth(target: 1_100m, saved: 1_000m, monthlyRate: 0.01m, months: 12));

    [Fact]
    public void ABalanceThatDoesNotGrow_NeverReachesIt()
    {
        var plan = GoalPlanner.Plan(new GoalFigures(1000m, 100m, null, -20m), Today);

        Assert.Null(plan.ReachedAround);
        Assert.Null(plan.NeededPerMonth);
        Assert.False(plan.OnTrack);
    }

    [Fact]
    public void AReachedGoal_NeedsNothingMore()
    {
        var plan = GoalPlanner.Plan(new GoalFigures(1000m, 1250m, new DateOnly(2027, 1, 1), 0m), Today);

        Assert.True(plan.IsReached);
        Assert.Equal(100m, plan.Percent);
        Assert.Equal(0m, plan.Remaining);
        Assert.Null(plan.NeededPerMonth);
    }

    [Theory]
    [InlineData("2026-12-03", "2026-12-31", 1)]
    [InlineData("2026-12-03", "2027-01-03", 1)]
    [InlineData("2026-12-03", "2027-01-04", 2)]
    [InlineData("2026-12-03", "2026-11-01", -1)]
    public void MonthsBetween_CountsAStartedMonth(string from, string to, int expected) =>
        Assert.Equal(expected, GoalPlanner.MonthsBetween(DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture)));
}
