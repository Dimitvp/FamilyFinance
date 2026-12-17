using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Application.Household;

/// <summary>How many records (accounts, transactions, payslips, …) a member owns.</summary>
public interface IMemberUsage
{
    Task<int> OwnedRecordsAsync(Guid memberId, CancellationToken cancellationToken);
}

public sealed record MemberInput(string Name, MemberRole Role);

/// <summary>The people in the household: add, rename or change role, and remove one who owns nothing yet.</summary>
public interface IMemberService
{
    Task<Guid> AddAsync(MemberInput input, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, MemberInput input, CancellationToken cancellationToken);

    /// <summary>Removes a member who owns nothing yet.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// The people in the household. Their names come only from here, so every screen (the budget switch, the accounts
/// page, the owner pickers) shows whoever this household has. Exactly one member is "Аз".
/// </summary>
public sealed class MemberService(IMemberRepository members, IMemberUsage usage, IUnitOfWork unitOfWork) : IMemberService
{
    public async Task<Guid> AddAsync(MemberInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var all = await members.ListAsync(cancellationToken).ConfigureAwait(false);
        Validate(all, null, input);
        var member = new Member(Guid.NewGuid(), input.Name.Trim(), input.Role);
        members.Add(member);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return member.Id;
    }

    public async Task UpdateAsync(Guid id, MemberInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var all = await members.ListAsync(cancellationToken).ConfigureAwait(false);
        var member = all.FirstOrDefault(m => m.Id == id) ?? throw new NotFoundException("Member", id);
        Validate(all, member, input);
        member.Rename(input.Name);
        member.ChangeRole(input.Role);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes a member who owns nothing yet; otherwise says what to move to someone else first.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var member = (await members.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(m => m.Id == id)
            ?? throw new NotFoundException("Member", id);
        var owned = await usage.OwnedRecordsAsync(id, cancellationToken).ConfigureAwait(false);
        if (owned > 0)
        {
            throw new DomainException($"{member.Name} има {owned} записа (сметки, транзакции, фишове…). Прехвърли сметките на друг член или на „Общо семейство“ и тогава изтрий.");
        }

        members.Remove(member);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void Validate(IReadOnlyList<Member> all, Member? editing, MemberInput input)
    {
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new DomainException("Въведи име.");
        }

        if (all.Any(m => m != editing && string.Equals(m.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainException($"Вече има член „{name}“ - различи имената.");
        }

        if (input.Role == MemberRole.Self && all.Any(m => m != editing && m.Role == MemberRole.Self))
        {
            throw new DomainException("Вече има член „Аз“ - той е само един (на него се записва вносът от твоите файлове).");
        }

        if (editing?.Role == MemberRole.Self && input.Role != MemberRole.Self)
        {
            throw new DomainException("„Аз“ трябва да остане - за да смениш кой е, първо дай ролята на друг член, като промениш този.");
        }
    }
}
