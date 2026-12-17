using FamilyFinance.Application.Goals;
using FamilyFinance.Domain.Goals;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Goals for the tests, with only what a test cares about to fill in.</summary>
internal static class Goals
{
    public static GoalView Open(
        string name, GoalHorizon horizon = GoalHorizon.ShortTerm, IReadOnlyList<Guid>? accountIds = null, Guid? ownerMemberId = null,
        IReadOnlyList<GoalSetAsideView>? setAsides = null) =>
        View(name, horizon, accountIds, ownerMemberId, achievedOn: null) with { SetAsideEntries = setAsides };

    public static GoalView Achieved(string name) =>
        View(name, GoalHorizon.ShortTerm, accountIds: null, ownerMemberId: null, achievedOn: new DateOnly(2026, 1, 15));

    private static GoalView View(string name, GoalHorizon horizon, IReadOnlyList<Guid>? accountIds, Guid? ownerMemberId, DateOnly? achievedOn) => new(
        Id: Guid.NewGuid(),
        Name: name,
        Why: string.Empty,
        Horizon: horizon,
        OwnerMemberId: ownerMemberId,
        Target: 1000m,
        Saved: 250m,
        By: new DateOnly(2027, 12, 1),
        MonthlyPace: 50m,
        ExpectedReturnPercent: null,
        AccountIds: accountIds ?? [],
        AccountNames: [],
        SavedElsewhere: 0m,
        AchievedOn: achievedOn,
        Plan: new GoalPlan(Percent: 25m, Remaining: 750m, MonthsLeft: 12, NeededPerMonth: 62.5m, ReachedAround: null, IsReached: false, OnTrack: true));
}
