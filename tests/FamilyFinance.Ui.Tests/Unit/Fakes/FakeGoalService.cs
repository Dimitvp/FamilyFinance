using FamilyFinance.Application.Goals;
using FamilyFinance.Application.Queries;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Answers with the goals it was given and remembers what it was asked to change.</summary>
internal sealed class FakeGoalService : IGoalService
{
    public List<GoalView> Goals { get; } = [];

    public decimal NeededPerMonth { get; set; }

    public decimal? UsualLeftOver { get; set; }

    /// <summary>Thrown by every change, as the domain throws when a rule is broken.</summary>
    public Exception? RejectChanges { get; set; }

    public List<GoalInput> Created { get; } = [];

    public List<(Guid Id, GoalInput Input)> Updated { get; } = [];

    public List<Guid> MarkedAchieved { get; } = [];

    public List<Guid> Reopened { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public Task<GoalsOverview> ListAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken) =>
        Task.FromResult(new GoalsOverview([.. Goals], NeededPerMonth, UsualLeftOver));

    public Task<Guid> CreateAsync(GoalInput input, CancellationToken cancellationToken)
    {
        ThrowIfRejected();
        Created.Add(input);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task UpdateAsync(Guid id, GoalInput input, CancellationToken cancellationToken) => Change(() => Updated.Add((id, input)));

    public Task MarkAchievedAsync(Guid id, CancellationToken cancellationToken) => Change(() => MarkedAchieved.Add(id));

    public Task ReopenAsync(Guid id, CancellationToken cancellationToken) => Change(() => Reopened.Add(id));

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken) => Change(() => Deleted.Add(id));

    private Task Change(Action record)
    {
        ThrowIfRejected();
        record();
        return Task.CompletedTask;
    }

    private void ThrowIfRejected()
    {
        if (RejectChanges is { } error)
        {
            throw error;
        }
    }
}
