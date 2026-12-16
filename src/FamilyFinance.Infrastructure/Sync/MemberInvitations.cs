using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;

namespace FamilyFinance.Infrastructure.Sync;

/// <param name="SafetyCode">The same code must be on the other person's screen.</param>
public sealed record InviteeWaiting(Guid InvitationId, PublicIdentity Invitee, string SafetyCode) : WaitingInvitee(InvitationId, SafetyCode);

/// <summary>An answered invitation on the invited person's device, until the inviter accepts it.</summary>
public sealed record JoinInProgress(Guid InvitationId, Guid FamilyId, PublicIdentity Inviter, MemberKeys Member, MemberKeys Device)
{
    public string SafetyCode => InviteCodes.SafetyCode(Inviter, Member.Public);
}

/// <summary>Kept in memory between answering an invitation and its acceptance; the window stays open meanwhile.</summary>
public sealed class JoinState
{
    public JoinInProgress? Current { get; set; }
}

/// <summary>
/// Inviting another member and joining by invitation. Each side sees a safety code made from both members' keys;
/// the two people compare it in person before the inviter accepts and before the new member trusts the inviter.
/// </summary>
public sealed class MemberInvitations(RelayHttp http, SyncConnection connection, SyncSnapshot snapshot, JoinState join, TimeProvider time) : IMemberInvitations
{
    /// <summary>The code to give the person (valid for a day, once).</summary>
    public async Task<string> InviteAsync(CancellationToken cancellationToken)
    {
        var identity = Connected();
        var (code, token) = InviteCodes.NewInvitation();
        await Relay(identity).CreateInvitationAsync(token, identity.Keys.Member.Public, cancellationToken).ConfigureAwait(false);
        return code;
    }

    public async Task<IReadOnlyList<InviteeWaiting>> WaitingAsync(CancellationToken cancellationToken)
    {
        var identity = Connected();
        var pending = await Relay(identity).PendingInvitationsAsync(cancellationToken).ConfigureAwait(false);
        return [.. pending.Select(p => new InviteeWaiting(p.InvitationId, p.Invitee, InviteCodes.SafetyCode(identity.Keys.Member.Public, p.Invitee)))];
    }

    /// <summary>Only after the safety codes matched: vouches for the new member and gives them the family's keys.</summary>
    public Task AcceptAsync(InviteeWaiting invitee, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invitee);
        var identity = Connected();
        var member = identity.Keys.Member;
        var accept = new AcceptInvitationRequest(
            MemberCertificate.Issue(identity.FamilyId, member, invitee.Invitee),
            InviteAcceptance.Create(identity.FamilyId, invitee.InvitationId, member, invitee.Invitee, identity.Keys.Spaces));
        return Relay(identity).AcceptInvitationAsync(invitee.InvitationId, accept, cancellationToken);
    }

    /// <summary>The invited person's device: answers with new keys and shows the safety code.</summary>
    /// <exception cref="FormatException">Not an invitation code.</exception>
    /// <exception cref="InvalidOperationException">This database already has data.</exception>
    public async Task<JoinInProgress> StartJoinAsync(string code, CancellationToken cancellationToken)
    {
        var token = InviteCodes.ParseInvitation(code);
        if (!await snapshot.IsEmptyAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("This database already has data.");
        }

        var member = MemberKeys.Generate();
        var device = MemberKeys.Generate();
        var answer = await new RelayClient(http.Client, device, Guid.Empty, time).JoinInvitationAsync(token, member.Public, cancellationToken).ConfigureAwait(false);
        join.Current = new JoinInProgress(answer.InvitationId, answer.FamilyId, answer.Inviter, member, device);
        return join.Current;
    }

    /// <summary>Only after the safety codes matched. False while the inviter has not accepted yet.</summary>
    /// <exception cref="InvalidOperationException">The acceptance is not from the inviter whose code was compared.</exception>
    public async Task<bool> FinishJoinAsync(CancellationToken cancellationToken)
    {
        var pending = join.Current ?? throw new InvalidOperationException("No invitation is being answered.");
        var relay = new RelayClient(http.Client, pending.Device, pending.FamilyId, time);
        var status = await relay.InvitationStatusAsync(pending.InvitationId, cancellationToken).ConfigureAwait(false);
        if (status.Acceptance is not { } acceptance)
        {
            return false;
        }

        if (acceptance.FamilyId != pending.FamilyId || acceptance.InvitationId != pending.InvitationId || !acceptance.IsSignedBy(pending.Inviter, pending.Member.Public))
        {
            throw new InvalidOperationException("The acceptance is not signed by the person who invited you.");
        }

        var spaces = acceptance.Shares.Select(pending.Member.Receive).ToList();
        await relay.AddCertificateAsync(MemberCertificate.Issue(pending.FamilyId, pending.Member, pending.Inviter), cancellationToken).ConfigureAwait(false);
        connection.Connect(new SyncIdentity(pending.FamilyId, string.Empty, new KeyRing(pending.Member, spaces), pending.Device, LoginReady: false));
        await snapshot.MarkTakenAsync(cancellationToken).ConfigureAwait(false);
        join.Current = null;
        return true;
    }

    private SyncIdentity Connected() => connection.Identity ?? throw new InvalidOperationException("This device is not connected.");

    private RelayClient Relay(SyncIdentity identity) => new(http.Client, identity.Device, identity.FamilyId, time);

    async Task<IReadOnlyList<WaitingInvitee>> IMemberInvitations.WaitingAsync(CancellationToken cancellationToken) =>
        await WaitingAsync(cancellationToken).ConfigureAwait(false);

    Task IMemberInvitations.AcceptAsync(WaitingInvitee invitee, CancellationToken cancellationToken) =>
        AcceptAsync(invitee as InviteeWaiting ?? throw new ArgumentException("Only an invitee this device was given can be accepted.", nameof(invitee)), cancellationToken);

    async Task<string> IMemberInvitations.StartJoinAsync(string code, CancellationToken cancellationToken) =>
        (await StartJoinAsync(code, cancellationToken).ConfigureAwait(false)).SafetyCode;
}
