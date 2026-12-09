using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Reviews;

namespace FamilyFinance.Domain.Tests;

public sealed class MonthlyReviewTests
{
    [Fact]
    public void Month_IsTheFirstDay()
    {
        var review = new MonthlyReview(Guid.NewGuid(), new DateOnly(2026, 11, 17));

        Assert.Equal(new DateOnly(2026, 11, 1), review.Month);
        Assert.True(review.IsEmpty);
    }

    [Fact]
    public void Mark_ReplacesTheEarlierOutcome_AndCanBeCleared()
    {
        var review = new MonthlyReview(Guid.NewGuid(), new DateOnly(2026, 11, 1));
        var rule = Guid.NewGuid();

        review.Mark(rule, PrincipleOutcome.Kept);
        review.Mark(rule, PrincipleOutcome.Broken);
        Assert.Equal(PrincipleOutcome.Broken, review.OutcomeOf(rule));

        review.Mark(rule, PrincipleOutcome.NotMarked);
        Assert.Equal(PrincipleOutcome.NotMarked, review.OutcomeOf(rule));
        Assert.True(review.IsEmpty);
    }

    [Fact]
    public void Write_TrimsTheNotes()
    {
        var review = new MonthlyReview(Guid.NewGuid(), new DateOnly(2026, 11, 1));

        review.Write("  по-малко ресторанти ", null);

        Assert.Equal("по-малко ресторанти", review.WentWell);
        Assert.Equal(string.Empty, review.ToChange);
    }

    [Fact]
    public void Principle_MustSaySomething() =>
        Assert.Throws<DomainException>(() => new Principle(Guid.NewGuid(), "  ", DateTimeOffset.UnixEpoch));
}
