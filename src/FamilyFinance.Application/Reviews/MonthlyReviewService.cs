using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Reviews;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Reviews;

/// <param name="KeptInRecentMonths">How many of the recent reviews marked it kept, out of <paramref name="MarkedInRecentMonths"/>.</param>
public sealed record PrincipleView(Guid Id, string Text, bool IsRetired, PrincipleOutcome Outcome, int KeptInRecentMonths, int MarkedInRecentMonths);

/// <param name="Principles">Active principles, and retired ones that this month's review marked.</param>
public sealed record MonthlyReviewView(MonthFacts Facts, string WentWell, string ToChange, IReadOnlyList<PrincipleView> Principles, string? LastToChange);

/// <summary>
/// The month-end review („Месечен преглед“, ROADMAP 7.14): the month's numbers against the usual, the household's
/// notes on what worked and what to change, and the personal principles marked kept or broken.
/// </summary>
public sealed class MonthlyReviewService(
    IMonthlyReviewRepository reviews,
    IPrincipleRepository principles,
    ITransactionQueries queries,
    IUnitOfWork unitOfWork,
    TimeProvider time)
{
    /// <summary>How many earlier reviews count for "kept N of M".</summary>
    public const int RecentMonths = 6;

    public async Task<MonthlyReviewView> LoadAsync(DateOnly month, OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        month = FirstDay(month);
        var previous = month.AddMonths(-1);
        var summary = await queries.GetMonthAsync(month.Year, month.Month, filter, cancellationToken).ConfigureAwait(false);
        var past = await queries.GetTrendAsync(previous.Year, previous.Month, MonthFactsBuilder.UsualMonths, filter, cancellationToken).ConfigureAwait(false);
        var now = await queries.GetByCategoryAsync(month.Year, month.Month, TransactionKind.Expense, filter, cancellationToken).ConfigureAwait(false);
        var before = await queries.GetByCategoryAsync(previous.Year, previous.Month, TransactionKind.Expense, filter, cancellationToken).ConfigureAwait(false);
        var facts = MonthFactsBuilder.Build(summary, past, now, before);

        var review = await reviews.GetAsync(month, cancellationToken).ConfigureAwait(false);
        var earlier = await reviews.BeforeAsync(month, RecentMonths, cancellationToken).ConfigureAwait(false);
        var all = await principles.ListAsync(cancellationToken).ConfigureAwait(false);
        var shown = all
            .Where(p => !p.IsRetired || (review?.OutcomeOf(p.Id) ?? PrincipleOutcome.NotMarked) != PrincipleOutcome.NotMarked)
            .Select(p =>
            {
                var marks = earlier.Select(r => r.OutcomeOf(p.Id)).Where(o => o != PrincipleOutcome.NotMarked).ToList();
                return new PrincipleView(p.Id, p.Text, p.IsRetired, review?.OutcomeOf(p.Id) ?? PrincipleOutcome.NotMarked, marks.Count(o => o == PrincipleOutcome.Kept), marks.Count);
            })
            .ToList();
        var lastToChange = earlier.FirstOrDefault(r => r.ToChange.Length > 0)?.ToChange;
        return new MonthlyReviewView(facts, review?.WentWell ?? string.Empty, review?.ToChange ?? string.Empty, shown, lastToChange);
    }

    public async Task SaveNotesAsync(DateOnly month, string? wentWell, string? toChange, CancellationToken cancellationToken)
    {
        var review = await ReviewAsync(month, cancellationToken).ConfigureAwait(false);
        review.Write(wentWell, toChange);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkAsync(DateOnly month, Guid principleId, PrincipleOutcome outcome, CancellationToken cancellationToken)
    {
        _ = await principles.GetAsync(principleId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Principle", principleId);
        var review = await ReviewAsync(month, cancellationToken).ConfigureAwait(false);
        review.Mark(principleId, outcome);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Guid> AddPrincipleAsync(string text, CancellationToken cancellationToken)
    {
        var principle = new Principle(Guid.NewGuid(), text, time.GetUtcNow());
        principles.Add(principle);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return principle.Id;
    }

    public Task RewordPrincipleAsync(Guid id, string text, CancellationToken cancellationToken) =>
        ChangePrincipleAsync(id, p => p.Reword(text), cancellationToken);

    public Task RetirePrincipleAsync(Guid id, CancellationToken cancellationToken) =>
        ChangePrincipleAsync(id, p => p.Retire(), cancellationToken);

    private async Task ChangePrincipleAsync(Guid id, Action<Principle> change, CancellationToken cancellationToken)
    {
        var principle = await principles.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Principle", id);
        change(principle);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The month's review, started when it is first written to.</summary>
    private async Task<MonthlyReview> ReviewAsync(DateOnly month, CancellationToken cancellationToken)
    {
        month = FirstDay(month);
        var review = await reviews.GetAsync(month, cancellationToken).ConfigureAwait(false);
        if (review is null)
        {
            review = new MonthlyReview(Guid.NewGuid(), month);
            reviews.Add(review);
        }

        return review;
    }

    private static DateOnly FirstDay(DateOnly month) => new(month.Year, month.Month, 1);
}
