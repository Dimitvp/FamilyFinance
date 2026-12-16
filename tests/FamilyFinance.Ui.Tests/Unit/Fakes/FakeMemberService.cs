using FamilyFinance.Application.Household;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Remembers what it was asked to change; can refuse as the domain does.</summary>
internal sealed class FakeMemberService : IMemberService
{
    public DomainException? Reject { get; set; }

    public List<MemberInput> Added { get; } = [];

    public List<(Guid Id, MemberInput Input)> Updated { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public async Task<Guid> AddAsync(MemberInput input, CancellationToken cancellationToken)
    {
        await Change(() => Added.Add(input));
        return Guid.NewGuid();
    }

    public Task UpdateAsync(Guid id, MemberInput input, CancellationToken cancellationToken) => Change(() => Updated.Add((id, input)));

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken) => Change(() => Deleted.Add(id));

    private Task Change(Action record)
    {
        if (Reject is { } error)
        {
            throw error;
        }

        record();
        return Task.CompletedTask;
    }
}
