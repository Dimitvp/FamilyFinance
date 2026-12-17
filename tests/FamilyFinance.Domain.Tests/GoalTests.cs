using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Tests;

public sealed class GoalTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    private static Goal Due(DateOnly? by) => new(Guid.NewGuid(), "Жилище", Money.Eur(40_000m), by, Ownership.Shared, DateTimeOffset.UnixEpoch);

    [Fact]
    public void Horizon_FollowsTheBook_UpToThreeAndOverTenYears()
    {
        Assert.Equal(GoalHorizon.ShortTerm, Due(Today.AddYears(3)).HorizonOn(Today));
        Assert.Equal(GoalHorizon.MediumTerm, Due(Today.AddYears(3).AddDays(1)).HorizonOn(Today));
        Assert.Equal(GoalHorizon.MediumTerm, Due(Today.AddYears(10)).HorizonOn(Today));
        Assert.Equal(GoalHorizon.LongTerm, Due(Today.AddYears(10).AddDays(1)).HorizonOn(Today));
        Assert.Equal(GoalHorizon.NoDate, Due(null).HorizonOn(Today));
    }

    [Fact]
    public void Target_MustBePositive() =>
        Assert.Throws<DomainException>(() => new Goal(Guid.NewGuid(), "Нищо", Money.Eur(0m), null, Ownership.Shared, DateTimeOffset.UnixEpoch));

    [Fact]
    public void SetAsides_AddUp_AndTakingBackCountsOff()
    {
        var goal = Due(null);
        var account = Guid.NewGuid();
        goal.SetAsideFrom([
            new GoalSetAside(Guid.NewGuid(), Today, account, 50m),
            new GoalSetAside(Guid.NewGuid(), Today.AddDays(-30), account, 100m),
            new GoalSetAside(Guid.NewGuid(), Today.AddDays(1), account, -30m),
        ]);

        Assert.Equal(120m, goal.SetAsideTotal);
        Assert.Equal([Today.AddDays(-30), Today, Today.AddDays(1)], goal.SetAsides.Select(s => s.On));
    }

    [Fact]
    public void SetAsides_CannotBeZero_OrTakeBackMoreThanWasPutIn()
    {
        var goal = Due(null);
        var account = Guid.NewGuid();
        Assert.Throws<DomainException>(() => goal.SetAsideFrom([new GoalSetAside(Guid.NewGuid(), Today, account, 0m)]));
        Assert.Throws<DomainException>(() => goal.SetAsideFrom([
            new GoalSetAside(Guid.NewGuid(), Today, account, 50m),
            new GoalSetAside(Guid.NewGuid(), Today, account, -80m),
        ]));
        Assert.Empty(goal.SetAsides);
    }

    [Fact]
    public void FundFrom_KeepsEachAccountOnce()
    {
        var goal = Due(null);
        var account = Guid.NewGuid();

        goal.FundFrom([account, account]);

        Assert.Equal([account], goal.AccountIds);
    }

    [Fact]
    public void ExpectedReturn_IsAPlausiblePercent()
    {
        var goal = Due(null);

        goal.ExpectReturn(7m);
        Assert.Equal(7m, goal.ExpectedReturnPercent);
        Assert.Throws<DomainException>(() => goal.ExpectReturn(80m));
    }

    [Fact]
    public void Achieved_CanBeReopened()
    {
        var goal = Due(null);

        goal.MarkAchieved(Today);
        Assert.True(goal.IsAchieved);
        goal.Reopen();
        Assert.False(goal.IsAchieved);
    }
}
