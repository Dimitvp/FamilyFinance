namespace FamilyFinance.Application.Sync;

/// <summary>A person who answered this member's invitation and waits to be accepted.</summary>
/// <param name="SafetyCode">The same code must be on the other person's screen before they are accepted.</param>
/// <remarks>Only accept what <see cref="IMemberInvitations.WaitingAsync"/> returned: it carries the person's keys too.</remarks>
public abstract record WaitingInvitee(Guid InvitationId, string SafetyCode);

/// <summary>
/// Inviting another member and joining by invitation. Each side sees a safety code made from both members' keys;
/// the two people compare it before the inviter accepts and before the new member trusts the inviter.
/// </summary>
public interface IMemberInvitations
{
    /// <summary>The code to give the person (valid for a day, once).</summary>
    Task<string> InviteAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<WaitingInvitee>> WaitingAsync(CancellationToken cancellationToken);

    /// <summary>Only after the safety codes matched: vouches for the new member and gives them the family's keys.</summary>
    Task AcceptAsync(WaitingInvitee invitee, CancellationToken cancellationToken);

    /// <summary>The invited person's device: answers the invitation and returns the safety code to compare.</summary>
    /// <exception cref="FormatException">Not an invitation code.</exception>
    /// <exception cref="InvalidOperationException">This database already has data.</exception>
    Task<string> StartJoinAsync(string code, CancellationToken cancellationToken);

    /// <summary>Only after the safety codes matched. False while the inviter has not accepted yet.</summary>
    Task<bool> FinishJoinAsync(CancellationToken cancellationToken);
}
