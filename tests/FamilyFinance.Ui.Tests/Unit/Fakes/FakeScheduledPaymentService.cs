using FamilyFinance.Application.SinkingFunds;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Answers with the funds it was given and remembers what it was asked to change.</summary>
internal sealed class FakeScheduledPaymentService : IScheduledPaymentService
{
    public List<SinkingFundView> Funds { get; } = [];

    public List<ScheduledPaymentInput> Created { get; } = [];

    public List<(Guid Id, ScheduledPaymentInput Input)> Updated { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public Task<SinkingFundOverview> GetOverviewAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new SinkingFundOverview([.. Funds], [], []));

    public Task<Guid> CreateAsync(ScheduledPaymentInput input, CancellationToken cancellationToken)
    {
        Created.Add(input);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task UpdateAsync(Guid id, ScheduledPaymentInput input, CancellationToken cancellationToken)
    {
        Updated.Add((id, input));
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        Deleted.Add(id);
        return Task.CompletedTask;
    }

    /// <summary>A fund paid in the given months, set aside evenly; a monthly one when all twelve are given.</summary>
    public static SinkingFundView Fund(string name, decimal amount, int[] dueMonths, Guid? ownerMemberId = null)
    {
        var isMonthly = dueMonths.Length == 12;
        var annual = amount * dueMonths.Length;
        return new SinkingFundView(
            Guid.NewGuid(),
            name,
            amount,
            dueMonths,
            isMonthly,
            annual,
            SetAsideByMonth: [.. Enumerable.Repeat(isMonthly ? 0m : annual / 12m, 12)],
            PaidByMonth: [.. Enumerable.Range(1, 12).Select(m => dueMonths.Contains(m) ? amount : 0m)],
            ownerMemberId);
    }
}
